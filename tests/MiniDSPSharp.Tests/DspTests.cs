using System.Collections.Immutable;
using System.Numerics;
using MiniDSPSharp.Core;
using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Tests;

public class DspTests
{
    private sealed class FixedClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }

    [Fact]
    public async Task DemoDelayAndInversionAffectPhaseWithoutChangingLevel()
    {
        using var simulator = new DemoTransport(new FixedClock());
        var client = new MiniDspClient(simulator, true);
        async Task<(double Signal, float Level)> Sample()
        {
            var reply = (Response.FloatData)await client.SendAsync(new Command.ReadFloats(68, 10));
            return (simulator.OutputSamples[0], reply.Values.Span[6]);
        }
        var initial = await Sample();
        Assert.True(initial.Signal > 0);
        await client.SendAsync(new Polarity(0, true).Commands().Single());
        var inverted = await Sample();
        Assert.Equal(-initial.Signal, inverted.Signal, 9);
        Assert.Equal(initial.Level, inverted.Level);
        await client.SendAsync(new Delay(0, 3).Commands().Single());
        var delayed = await Sample();
        Assert.NotEqual(inverted.Signal, delayed.Signal);
        Assert.Equal(initial.Level, delayed.Level, 4);
    }

    private static string Hex(DspSetting setting, int index = 0) =>
        Convert.ToHexString(setting.Commands()[index].Encode());

    [Fact]
    public void RegisterMapAndLittleEndianValues()
    {
        Assert.Equal("1380001A0000C0C0", Hex(new Gain(0, -6)));
        Assert.Equal("1380000501000000", Hex(new Mute(5, true)));
        Assert.Equal("13800027000000C0", Hex(new Route(1, 3, -2, true)));
        Assert.Equal("1380000D02000000", Hex(new Route(1, 3, -2, true), 1));
        Assert.Equal("1380004300030000", Hex(new Delay(3, 8)));
        Assert.Equal("1380005201000000", Hex(new Polarity(2, true)));
        Assert.Equal("19802085", Hex(new Peq(0, 0, EqShape.Peak, 80, 0, 1, false)));
        Assert.StartsWith("308021520000", Hex(new Peq(5, 9, EqShape.Peak, 80, 0, 1, true)));
        Assert.Equal("198021FC", Hex(new Crossover(3, false, 80, Slope.LinkwitzRiley24, false)));
        var comp = new Compressor(3, -20, 4, 10, 100, true);
        Assert.Equal(new[] { 58, 60, 62, 63, 25 }, comp.Commands().Select(c => (int)c.Encode()[3]));
        Assert.Equal("1380001902000000", Hex(comp, 4));
    }

    [Theory]
    [InlineData(EqShape.Peak, 1000, 6)]
    [InlineData(EqShape.LowShelf, 10, 6)]
    [InlineData(EqShape.HighShelf, 20000, 6)]
    [InlineData(EqShape.Notch, 1000, -80)]
    public void ResponseHasExpectedGain(EqShape shape, double hz, double expected)
    {
        var filter = Biquad.Equalizer(shape, 1000, 6, 0.7071);
        double db = 20 * Math.Log10(filter.Response(Biquad.UnitDelay(hz)).Magnitude);
        if (shape == EqShape.Notch) Assert.True(db < expected);
        else Assert.InRange(db, expected - 0.02, expected + 0.02);
    }

    [Theory]
    [InlineData(Slope.Butterworth12, -3.01)]
    [InlineData(Slope.Butterworth24, -3.01)]
    [InlineData(Slope.LinkwitzRiley24, -6.02)]
    [InlineData(Slope.LinkwitzRiley48, -6.02)]
    public void BothCrossoverGroupsHaveExpectedCutoff(Slope slope, double expected)
    {
        foreach (bool high in new[] { true, false })
        {
            var filters = Biquad.Crossover(high, 80, slope);
            double Db(double hz) => 20 * Math.Log10(filters.Aggregate(Complex.One,
                (h, f) => h * f.Response(Biquad.UnitDelay(hz))).Magnitude);
            Assert.InRange(Db(80), expected - 0.08, expected + 0.08);
            Assert.True(Db(high ? 20 : 320) < -20);
            var setting = new Crossover(0, high, 80, slope, true);
            Assert.Equal(5, setting.Commands().Count);
            Assert.Equal(high ? "19002198" : "19002184", Hex(setting, 4));
        }
    }

    [Fact]
    public void FirParsingChunksAndInvalidInputs()
    {
        var fir = new Fir(1, Fir.Parse("1,0 0 0 0 0\n0 0 0 0 0 0 0 0 -2e-3"), true);
        Assert.Equal("138008550F000000", Hex(fir));
        Assert.Equal("3901", Hex(fir, 1));
        Assert.Equal(58, fir.Commands()[2].Encode().Length);
        Assert.Equal(6, fir.Commands()[3].Encode().Length);
        Assert.Equal("3B", Hex(fir, 4));
        Assert.Equal("1380000F02000000", Hex(fir, 5));
        Assert.Throws<ArgumentException>(() => Fir.Parse("1 0 0 0 0 NaN"));
        Assert.Throws<ArgumentException>(() => Fir.Parse("1 2"));
        Assert.Throws<ArgumentException>(() => new Delay(0, 81).Commands());
        Assert.Throws<ArgumentException>(() => new Gain(6, 0).Commands());
        Assert.Throws<ArgumentException>(() => new Peq(0, 10, EqShape.Peak, 80, 3, 1, true).Commands());
        Assert.Throws<ArgumentException>(() => new Compressor(0, -6, 0, 5, 100, true).Commands());
    }

    [Fact]
    public async Task DemoAppliesEveryBlockThroughFramedCommands()
    {
        await using var monitor = new DeviceMonitor(demoOnly: true).WatchAsync().GetAsyncEnumerator();
        Assert.True(await monitor.MoveNextAsync());
        var controls = monitor.Current.Controls;
        async Task<DeviceSnapshot> Send(DspSetting setting)
        {
            Assert.True(controls.SubmitDsp(0, setting));
            Assert.True(await monitor.MoveNextAsync());
            Assert.Null(controls.Error);
            Assert.Equal(setting, controls.LastSetting(0, setting.GetType(), setting.Index, setting.Slot));
            return monitor.Current;
        }
        var gain = await Send(new Gain(2, -5));
        Assert.Equal(-44.5, gain.Levels[2] - gain.Levels[0], 3);
        Assert.Equal(-120, (await Send(new Route(0, 0, 0, false))).Levels[2]);
        var route = await Send(new Route(1, 0, -3, true));
        Assert.Equal(-47.5, route.Levels[2] - route.Levels[1], 3);
        await Send(new Delay(0, 2.5));
        await Send(new Polarity(0, true));
        var eq = await Send(new Peq(2, 0, EqShape.Peak, 80, 10, 1, true));
        Assert.True(eq.Levels[2] - eq.Levels[1] > -46);
        var cross = await Send(new Crossover(0, true, 12000, Slope.LinkwitzRiley48, true));
        Assert.True(cross.Levels[2] - cross.Levels[1] < -54);
        var comp = await Send(new Compressor(0, -60, 10, 1, 200, true));
        Assert.True(comp.Compression[0] < -1);
        Assert.Equal(-120, (await Send(new Fir(0, [0,0,0,0,0,0], true))).Levels[2]);
        Assert.True((await Send(new Fir(0, [0,0,0,0,0,0], false))).Levels[2] > -120);
        Assert.Equal(-120, (await Send(new Mute(2, true))).Levels[2]);
        Assert.True(controls.SelectPreset(1));
        Assert.True(await monitor.MoveNextAsync());
        Assert.True(monitor.Current.Levels[2] > -120);
        Assert.Null(controls.LastSetting(1, typeof(Mute), 2));
        Assert.True(controls.SubmitDsp(0, new Gain(0, 10)));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Contains("Preset changed", controls.Error);
        Assert.True(controls.SelectPreset(0));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Equal(-120, monitor.Current.Levels[2]);
    }

    [Fact]
    public async Task SharedFirBudgetIncludesBypassedAllocations()
    {
        await using var monitor = new DeviceMonitor(demoOnly: true).WatchAsync().GetAsyncEnumerator();
        Assert.True(await monitor.MoveNextAsync());
        var controls = monitor.Current.Controls;
        var taps = Enumerable.Repeat(0f, 2048).ToImmutableArray();
        Assert.True(controls.SubmitDsp(0, new Fir(0, taps, true)));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Equal(100, controls.Progress);
        Assert.True(controls.SubmitDsp(0, new Fir(0, taps, false)));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Throws<ArgumentException>(() => controls.SubmitDsp(0, new Fir(1, taps, true)));
        Assert.True(controls.SubmitDsp(0, new Fir(1, taps[..2036], true)));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Null(controls.Error);
    }
}
