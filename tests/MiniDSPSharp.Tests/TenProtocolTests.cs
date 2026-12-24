using System.Buffers.Binary;
using MiniDSPSharp.Core;
using MiniDSPSharp.Protocol;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Tests;

public class TenProtocolTests
{
    // Vectors from minidsp-rs protocol/src/fixed_point.rs.
    [Theory]
    [InlineData(1f, 0x00800000u)]
    [InlineData(-1f, 0x0F800000u)]
    [InlineData(0.05f, 0x00066666u)]
    [InlineData(-0.05f, 0x0FF99999u)]
    [InlineData(-0.125f, 0x0FF00000u)]
    public void EncodesSignedCoefficients(float value, uint word)
    {
        Assert.Equal(word, FixedPoint.Encode(value));
        Assert.InRange(Math.Abs(FixedPoint.Decode(word) - value), 0, 1f / (1 << 23));
    }

    [Fact]
    public void RejectsOverflowAndUnstableQuantizedFilters()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FixedPoint.Encode(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => FixedPoint.Encode(16));
        Assert.Throws<ArgumentOutOfRangeException>(() => FixedPoint.Encode(-17));
        Assert.Throws<ArgumentOutOfRangeException>(() => DspCommand.Word(0x8000, 42));
        // A2 rounds down to -1 in signed 5.23 even though the float is stable.
        var marginal = new Biquad(1, 0, 0, 0, MathF.BitIncrement(-1));
        Assert.Throws<ArgumentException>(() => marginal.Quantize());
        Assert.Equal(Biquad.Identity, Biquad.Equalizer(EqShape.Peak, 18, 0, 1, 48000).Quantize());
    }

    private static string Hex(DspSetting setting) =>
        Convert.ToHexString(TenMap.Commands(setting).Single().Encode());

    [Fact]
    public void UsesTwoByteAddressesAndBigEndianWords()
    {
        Assert.Equal("13800B004026E7", Hex(new Gain(0, -6)));
        Assert.Equal("13803600FF64C1", Hex(new Gain(8, 6)));
        Assert.Equal("1384D000800000", Hex(new Gain(19, 0)));
        Assert.Equal("13803B00000000", Hex(new Mute(0, true)));
        Assert.Equal("1384C600800000", Hex(new Mute(19, false)));
        Assert.Equal("1381D100800000", Hex(new Route(0, 0, 0, true)));
        Assert.Equal("1381DF00000000", Hex(new Route(9, 9, 0, false)));
        Assert.Equal("1384AA000002D0", Hex(new Delay(0, 15)));
        Assert.Equal("1384B200000180", Hex(new Delay(9, 8)));
        Assert.Equal("1384B4FF800000", Hex(new Polarity(0, true)));
        Assert.Equal("1384B500800000", Hex(new Polarity(9, false)));
        Assert.Equal("30806A0000008000000F800000000666660FF9999900000000",
            Convert.ToHexString(DspCommand.FixedBiquad(106, [1, -1, 0.05f, -0.05f, 0]).Encode()));
    }

    [Fact]
    public void BypassAndFullTransferRespectBandOrder()
    {
        var p = new Peq(0, 0, EqShape.Peak, 25, -4, 1, false);
        Assert.Equal("19806A", Hex(p));
        Assert.Equal("198487", Hex(new Peq(10, 0, EqShape.Peak, 25, -4, 1, false)));
        Assert.Equal("198450", Hex(new Peq(19, 5, EqShape.Peak, 25, -4, 1, false)));
        var full = TenMap.Commands(p, full: true);
        Assert.Equal("19806A", Convert.ToHexString(full[0].Encode()));
        Assert.StartsWith("30806A0000", Convert.ToHexString(full[1].Encode()));
        var enabled = TenMap.Commands(p with { Enabled = true });
        Assert.Equal(full[1].Encode(), enabled[0].Encode());
        Assert.Equal("19006A", Convert.ToHexString(enabled[1].Encode()));
    }

    [Fact]
    public void RegistersDoNotOverlap()
    {
        var words = new HashSet<int>();
        void Claim(int address, int length = 1)
        {
            for (int i = 0; i < length; i++) Assert.True(words.Add(address + i));
        }
        for (int i = 0; i < 20; i++)
        {
            Claim(TenMap.Gain(i));
            Claim(TenMap.Mute(i));
            for (int band = 0; band < 6; band++) Claim(TenMap.Peq(i, band), 5);
        }
        for (int i = 0; i < 10; i++)
        {
            Claim(TenMap.Delay(i));
            Claim(TenMap.Polarity(i));
            Claim(TenMap.Crossover(i, true), 20);
            Claim(TenMap.Crossover(i, false), 20);
            for (int input = 0; input < 10; input++) Claim(TenMap.Route(input, i));
        }
        Assert.Equal(1160, words.Count);
    }

    [Fact]
    public void EnforcesTenChannelCapabilities()
    {
        Assert.Throws<ArgumentException>(() => TenMap.Commands(new Delay(8, 8.01)));
        Assert.Throws<ArgumentException>(() => TenMap.Commands(new Delay(7, 15.01)));
        Assert.Throws<ArgumentException>(() => TenMap.Commands(new Route(1, 0, -1, true)));
        Assert.Throws<ArgumentException>(() => TenMap.Commands(new Fir(0, [], false)));
        Assert.Throws<ArgumentException>(() => TenMap.Commands(new Compressor(0, -6, 2, 1, 100, true)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TenMap.Peq(19, 6));
        Assert.Throws<ArgumentOutOfRangeException>(() => TenMap.Mute(20));
        Assert.Throws<ArgumentOutOfRangeException>(() => TenMap.Route(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TenMap.Crossover(10, true));
    }

    [Fact]
    public void QuantizedButterworthHighPassResponseMatchesWireAt48kHz()
    {
        var commands = TenMap.Commands(new Crossover(0, true, 18, Slope.Butterworth24, true));
        Assert.Equal(5, commands.Count);
        var filters = new List<Biquad>();
        for (int i = 0; i < 4; i++)
        {
            var data = commands[i].Encode();
            Assert.Equal(25, data.Length);
            Assert.Equal(0x30, data[0]);
            Assert.Equal(0x8000 + 514 + 5 * i, BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(1)));
            float Word(int j) => FixedPoint.Decode(BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(5 + j * 4)));
            filters.Add(new Biquad(Word(0), Word(1), Word(2), Word(3), Word(4)));
        }
        Assert.Equal(Biquad.Identity, filters[2]);
        Assert.Equal(Biquad.Identity, filters[3]);
        Assert.Equal("190202", Convert.ToHexString(commands[4].Encode()));
        double Db(double hz) => filters.Sum(f => 20 * Math.Log10(f.Response(Biquad.UnitDelay(hz, 48000)).Magnitude));
        Assert.InRange(Db(9), -22.8, -22.6);
        Assert.InRange(Db(18), -2.7, -2.6);
        Assert.InRange(Db(80), -0.05, 0.05);
    }
}
