// Packet and EEPROM examples adapted from minidsp-rs protocol/src tests (Apache-2.0).
using MiniDSPSharp.Core;
using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;
using static System.Convert;

namespace MiniDSPSharp.Tests;

public class ProtocolTests
{
    [Fact]
    public void RustFrameExample()
    {
        var request = new Command.ReadMemory(0xFFDA, 2);
        var frame = Packet.Frame(request.Encode());
        Assert.Equal("0505FFDA02E5", ToHexString(frame));
        Assert.Equal("05FFDA02", ToHexString(Packet.Unframe(frame, true)));
    }

    [Fact]
    public void RustPaddedReplyExample()
    {
        byte[] packet = [3, 1, 2, 255, 255, 255];
        Assert.Equal("0102", ToHexString(Packet.Unframe(packet)));
        Assert.Throws<InvalidDataException>(() => Packet.Unframe(packet, true));
        packet[3] = 6;
        Assert.Equal("0102", ToHexString(Packet.Unframe(packet, true)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("00")]
    [InlineData("0301")]
    public void InvalidLength(string hex) =>
        Assert.Throws<InvalidDataException>(() => Packet.Unframe(FromHexString(hex)));

    [Fact]
    public void ChecksumMayBeAbsentOnlyInPermissiveMode()
    {
        Assert.IsType<Response.Ack>(Response.Decode(Packet.Unframe([1])));
        Assert.Throws<InvalidDataException>(() => Packet.Unframe([1], true));
    }

    [Fact]
    public void MaximumLengthDoesNotWrap()
    {
        Assert.Equal(254, Packet.Unframe(Packet.Frame(new byte[254]), true).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => Packet.Frame(new byte[255]));
    }

    [Fact]
    public void ControlBytes()
    {
        Assert.Equal("31", ToHexString(new Command.ReadHardwareId().Encode()));
        Assert.Equal("1401020E", ToHexString(new Command.ReadFloats(258, 14).Encode()));
        Assert.Equal("250301", ToHexString(new Command.SetConfig(3, true).Encode()));
        Assert.Equal("3402", ToHexString(new Command.SetSource(2).Encode()));
        Assert.Equal("1701", ToHexString(new Command.SetMute(true).Encode()));
        Assert.Equal("3F00", ToHexString(new Command.DiracBypass(false).Encode()));
        Assert.Equal("424F", ToHexString(new Command.SetVolume(-39.5f).Encode()));
    }

    [Theory]
    [InlineData(-127.5f)]
    [InlineData(-1.25f)]
    [InlineData(1)]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    public void RejectInvalidVolume(float db) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Command.SetVolume(db).Encode());

    [Fact]
    public void RejectInvalidCounts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Command.ReadFloats(0, 15).Encode());
        Assert.Throws<ArgumentOutOfRangeException>(() => new Command.ReadFloats(0, 0).Encode());
        Assert.Throws<ArgumentOutOfRangeException>(() => new Command.ReadMemory(0, 252).Encode());
        Assert.Throws<ArgumentOutOfRangeException>(() => new Command.ReadMemory(0, 0).Encode());
    }

    [Fact]
    public void FloatAddressIsBigEndianAndValuesAreLittleEndian()
    {
        var data = Assert.IsType<Response.FloatData>(Response.Decode(FromHexString("1412340000803F000020C0")));
        Assert.Equal(new[] { 1f, -2.5f }, data.Values.ToArray());
        Assert.True(new Command.ReadFloats(0x1234, 2).Matches(data));
        Assert.False(new Command.ReadFloats(0x1234, 1).Matches(data));
        Assert.False(new Command.ReadFloats(0x3412, 2).Matches(data));
    }

    [Theory]
    [InlineData("31")]
    [InlineData("31010A")]
    [InlineData("3901")]
    [InlineData("05FF")]
    [InlineData("14")]
    [InlineData("14000001")]
    public void RejectPartialReplies(string hex) =>
        Assert.Throws<InvalidDataException>(() => Response.Decode(FromHexString(hex)));

    [Fact]
    public void DistinguishReplies()
    {
        var id = Response.Decode([0x31, 1, 10, 10]);
        Assert.Equal(new Response.HardwareId(1, 10, 10), id);
        Assert.True(new Command.ReadHardwareId().Matches(id));
        Assert.Equal(new Response.FirLoadSize(1024), Response.Decode([0x39, 4, 0]));
        var config = new Command.SetConfig(1, false);
        Assert.True(config.Matches(Response.Decode([0xAB])));
        Assert.False(config.Matches(new Response.Ack()));
        Assert.True(new Command.SetMute(false).Matches(Response.Decode([])));
        var unknown = Assert.IsType<Response.Unknown>(Response.Decode([0xFE, 1, 2]));
        Assert.Equal(0xFE, unknown.Opcode);
        Assert.Equal("0102", ToHexString(unknown.Payload.Span));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, true)]
    public async Task RustMasterStatusExample(bool supportsDirac, bool? enabled)
    {
        var client = new MiniDspClient(new Stub("0D05FFD800014F00000000000039"), true);
        var status = await client.ReadMasterStatusAsync(supportsDirac);
        Assert.Equal(new MasterStatus(0, 1, -39.5f, false, enabled), status);
    }

    [Theory]
    [InlineData("0101")]
    [InlineData("0505FFD801")]
    [InlineData("0D05FFD900014F000000000000")]
    public async Task RejectUnrelatedStatusReply(string reply)
    {
        var client = new MiniDspClient(new Stub(reply));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.ReadMasterStatusAsync(false).AsTask());
    }

    private sealed class Stub(string reply) : IPacketTransport
    {
        public ValueTask<ReadOnlyMemory<byte>> ExchangeAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            Assert.Equal("0505FFD809EA", ToHexString(packet.Span));
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(FromHexString(reply));
        }
    }
}
