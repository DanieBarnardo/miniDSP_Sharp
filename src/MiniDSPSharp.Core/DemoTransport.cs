using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;

namespace MiniDSPSharp.Core;

/// <summary>Session-local 2x4 HD simulation using the same wire commands as USB.</summary>
public sealed class DemoTransport(TimeProvider? time = null) : IDeviceTransport
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly long start = (time ?? TimeProvider.System).GetTimestamp();
    private readonly DemoDsp[] banks = [new(), new(), new(), new()];
    public ReadOnlySpan<double> OutputSamples => banks[preset].LastSamples;
    internal DemoDsp ActiveBank => banks[preset];
    private byte preset, source = 1, attenuation = 79, mute;

    public ValueTask<ReadOnlyMemory<byte>> ExchangeAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var payload = Packet.Unframe(packet.Span, true);
        byte[] reply = payload switch
        {
            [0x31] => [0x31, 1, 10, 10],
            [5, 0xFF, 0xA1, 1] => [5, 0xFF, 0xA1, 100],
            [5, 0xFF, 0xD8, 9] => [5, 0xFF, 0xD8, preset, source, attenuation, mute, 0, 0, 0, 0, 0],
            [0x14, 0, 68, 10] => banks[preset].Meters(clock.GetElapsedTime(start).TotalSeconds, source, attenuation, mute == 1),
            [0x14, var high, var low, var count] when count is >= 1 and <= 14 =>
                ActiveBank.ReadRegisters(high * 256 + low, count),
            [0x42, var value] when value < 255 => Set(ref attenuation, value),
            [0x17, var value] when value <= 1 => Set(ref mute, value),
            [0x34, var value] when value < 3 => Set(ref source, value),
            [0x25, var value, 1] when value < 4 => Set(ref preset, value, [0xAB]),
            [0x13 or 0x19 or 0x30 or 0x39 or 0x3A or 0x3B, ..] => banks[preset].Write(payload),
            _ => throw new NotSupportedException("Unsupported demo command.")
        };
        return ValueTask.FromResult<ReadOnlyMemory<byte>>(Packet.Frame(reply));
    }

    private static byte[] Set(ref byte field, byte value, byte[]? response = null)
    {
        field = value;
        return response ?? [];
    }

    public void Dispose() { }
}
