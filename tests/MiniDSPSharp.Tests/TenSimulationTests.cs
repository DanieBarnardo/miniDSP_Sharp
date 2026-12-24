using MiniDSPSharp.Core;
using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Tests;

public class TenSimulationTests
{
    private static IAsyncEnumerator<DeviceSnapshot> Demo() =>
        new DeviceMonitor(() => throw new Exception("Unexpected USB discovery"), demo10x10: true)
            .WatchAsync().GetAsyncEnumerator();

    private static async Task<DeviceSnapshot> Next(IAsyncEnumerator<DeviceSnapshot> samples)
    {
        Assert.True(await samples.MoveNextAsync());
        return samples.Current;
    }

    [Fact]
    public async Task DemoIdentifiesTenAndKeepsAllFourSlotsIndependent()
    {
        await using var samples = Demo();
        var first = await Next(samples);
        Assert.True(first.IsDemo);
        Assert.True(first.Device.Is10x10Hd);
        Assert.True(first.Device.CanControl);
        Assert.True(first.Device.CanEditDsp);
        Assert.Equal(new[] { "S/PDIF", "Toslink", "AES/EBU" }, first.Device.Sources);
        Assert.Empty(first.Levels);
        Assert.Empty(first.Compression);
        var controls = first.Controls;
        Assert.True(controls.SelectSource(2));
        Assert.Equal(2, (await Next(samples)).Status.SourceId);
        Assert.False(controls.Synchronize(0, DspConfiguration.NewPreset(), null));
        Assert.Throws<ArgumentException>(() => controls.SubmitDsp(0, new Fir(0, [1,0,0,0,0,0], true)));

        for (byte slot = 0; slot < 4; slot++)
        {
            Assert.True(controls.SelectPreset(slot));
            Assert.Equal(slot, (await Next(samples)).Status.Preset);
            var bank = Assert.IsType<DspConfiguration>(controls.Configuration);
            Assert.Same(DspProfile.Ten, bank.Profile);
            Assert.Equal(300, bank.Count);
            Assert.Equal(new Mute(19, true), bank.Find(typeof(Mute), 19));
            Assert.True(controls.SubmitDsp(slot, new Gain(19, -3 - slot)));
            await Next(samples);
            Assert.Null(controls.Error);
        }

        for (byte slot = 0; slot < 4; slot++)
        {
            Assert.True(controls.SelectPreset(slot));
            await Next(samples);
            var gain = Assert.IsType<Gain>(controls.Configuration!.Find(typeof(Gain), 19));
            Assert.Equal(-3f - slot, gain.Db, 3);
        }
    }

    [Fact]
    public async Task FullTransferReadsBackDigitalRoutingFiltersAndDelayAtDevicePrecision()
    {
        await using var samples = Demo();
        var controls = (await Next(samples)).Controls;
        var eq = new Peq(19, 5, EqShape.Peak, 23, -5, 2, true);
        var high = new Crossover(9, true, 18, Slope.Butterworth24, true);
        var low = new Crossover(9, false, 90, Slope.LinkwitzRiley48, false);
        var config = DspConfiguration.NewPreset(DspProfile.Ten)
            .Copy(null, new Mute(19, false)).Copy(null, new Route(8, 9, 0, true))
            .Copy(null, new Route(9, 9, 0, false)).Copy(null, new Delay(9, 1.01))
            .Copy(null, new Polarity(9, true)).Copy(null, eq).Copy(null, high).Copy(null, low);
        Assert.True(controls.Synchronize(0, config, null));
        await Next(samples);
        Assert.Null(controls.Error);
        Assert.True(controls.Download(0));
        await Next(samples);
        var bank = controls.Configuration!;
        bank.ValidatePreset();
        Assert.Equal(new Mute(19, false), bank.Find(typeof(Mute), 19));
        Assert.Equal(new Route(8, 9, 0, true), bank.Find(typeof(Route), 8, 9));
        Assert.Equal(new Route(9, 9, 0, false), bank.Find(typeof(Route), 9, 9));
        Assert.Equal(new Delay(9, 1), bank.Find(typeof(Delay), 9));
        Assert.Equal(new Polarity(9, true), bank.Find(typeof(Polarity), 9));
        Assert.Equal(eq, bank.Find(typeof(Peq), 19, 5));
        Assert.Equal(high, bank.Find(typeof(Crossover), 9, 0));
        Assert.Equal(low, bank.Find(typeof(Crossover), 9, 1));

        // A single bypass doesn't replace coefficients with the current editor draft.
        Assert.True(controls.SubmitDsp(0, eq with { Enabled = false, Hz = 100 }));
        await Next(samples);
        Assert.True(controls.Download(0));
        await Next(samples);
        Assert.Equal(eq with { Enabled = false }, controls.Configuration!.Find(typeof(Peq), 19, 5));
    }

    [Fact]
    public async Task RejectsWrongFormatAndReturnsActualFixedPointWords()
    {
        using var demo = new DemoTransport(demo10x10: true);
        var client = new MiniDspClient(demo, true);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SendAsync(DspCommand.Float(26, 1)).AsTask());
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SendAsync(DspCommand.Word(0, 1)).AsTask());
        var setting = new Peq(19, 5, EqShape.Peak, 25, -6, 1, true);
        var command = TenMap.Commands(setting)[0];
        await client.SendAsync(command);
        var reply = Assert.IsType<Response.FloatData>(
            await client.SendAsync(new Command.ReadFloats((ushort)TenMap.Peq(19, 5), 5)));
        var expected = Biquad.Equalizer(EqShape.Peak, 25, -6, 1, 48000).Coefficients.Select(FixedPoint.Encode);
        Assert.Equal(expected, reply.Values.ToArray().Select(BitConverter.SingleToUInt32Bits));
    }

    [Fact]
    public async Task WrongSlotCannotChangeActiveDemo()
    {
        await using var samples = Demo();
        var controls = (await Next(samples)).Controls;
        Assert.True(controls.SubmitDsp(1, new Mute(19, false)));
        await Next(samples);
        Assert.Contains("Preset changed", controls.Error);
        Assert.True(controls.Download(0));
        await Next(samples);
        Assert.Equal(new Mute(19, true), controls.Configuration!.Find(typeof(Mute), 19));
    }

    [Theory]
    [InlineData(51)]
    [InlineData(52)]
    public async Task HardwareDiscoveryAndReconnectStayReadOnly(byte version)
    {
        var first = new Probe(version);
        var second = new Probe(version);
        await using var samples = new DeviceMonitor(() => [() => first, () => second])
            .WatchAsync().GetAsyncEnumerator();
        foreach (var device in new[] { first, second })
        {
            var snapshot = await Next(samples);
            Assert.False(snapshot.IsDemo);
            Assert.Equal(version == 51, snapshot.Device.Is10x10Hd);
            Assert.False(snapshot.Device.CanControl);
            Assert.False(snapshot.Device.CanEditDsp);
            Assert.Empty(snapshot.Levels);
            var controls = snapshot.Controls;
            Assert.False(controls.SetVolume(-10));
            Assert.False(controls.SetMute(true));
            Assert.False(controls.SelectPreset(1));
            if (version == 51) Assert.False(controls.SelectSource(2));
            Assert.False(controls.SubmitDsp(0, new Mute(0, true)));
            Assert.False(controls.Synchronize(0, DspConfiguration.NewPreset(DspProfile.Ten), null));
            Assert.False(controls.Download(0));
            Assert.False(controls.IsBusy);
            Assert.Equal(new[] { "31", "05FFA101", "05FFD809" }, device.Requests);
            if (device == first)
                for (int i = 0; i < 4; i++) await Next(samples);
        }
    }

    private sealed class Probe(byte version) : IDeviceTransport
    {
        public List<string> Requests { get; } = [];

        public ValueTask<ReadOnlyMemory<byte>> ExchangeAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            string request = Convert.ToHexString(Packet.Unframe(packet.Span, true));
            Requests.Add(request);
            byte[] reply = request switch
            {
                "31" => [0x31, 1, 0, 1],
                "05FFA101" => [5, 255, 161, version],
                "05FFD809" when Requests.Count == 3 => [5, 255, 216, 0, 0, 60, 0, 0, 0, 0, 0, 0],
                "05FFD809" => throw new IOException("Disconnected"),
                _ => throw new Exception($"Unexpected hardware operation {request}")
            };
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(Packet.Frame(reply));
        }

        public void Dispose() { }
    }
}
