using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;

namespace MiniDSPSharp.Core;

public sealed class MiniDspClient(IPacketTransport transport, bool verifyChecksum = false)
{
    internal IDemoDsp? Simulator => (transport as DemoTransport)?.ActiveBank;

    public async ValueTask<Response> SendAsync(Command command, CancellationToken cancellationToken = default)
    {
        var request = Packet.Frame(command.Encode());
        var reply = await transport.ExchangeAsync(request, cancellationToken);
        var response = Response.Decode(Packet.Unframe(reply.Span, verifyChecksum));
        if (!command.Matches(response))
            throw new InvalidDataException($"Unexpected {response.GetType().Name} reply to {command.GetType().Name}.");
        return response;
    }

    public async ValueTask<MasterStatus> ReadMasterStatusAsync(
        bool supportsDirac, CancellationToken cancellationToken = default)
    {
        var memory = (Response.MemoryData)await SendAsync(
            new Command.ReadMemory(0xFFD8, 9), cancellationToken);
        return DecodeStatus(memory.Bytes.Span, supportsDirac);
    }

    // EEPROM 0xFFD8 through 0xFFE0. Input IDs depend on the device model.
    private static MasterStatus DecodeStatus(ReadOnlySpan<byte> data, bool supportsDirac) =>
        new(data[0], data[1], -0.5f * data[2], data[3] == 1, supportsDirac ? data[8] == 0 : null);
}

public sealed record MasterStatus(byte Preset, byte SourceId, float VolumeDb, bool Muted, bool? DiracEnabled);
