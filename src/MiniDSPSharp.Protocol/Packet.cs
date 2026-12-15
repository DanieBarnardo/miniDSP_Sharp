// Adapted from minidsp-rs protocol/src/packet.rs (Apache-2.0).
namespace MiniDSPSharp.Protocol;

public static class Packet
{
    public static byte Checksum(ReadOnlySpan<byte> bytes)
    {
        int sum = 0;
        foreach (byte value in bytes)
            sum = unchecked(sum + value);
        return unchecked((byte)sum);
    }

    public static byte[] Frame(ReadOnlySpan<byte> payload)
    {
        // The length includes itself and excludes the checksum.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payload.Length, byte.MaxValue - 1);
        var result = new byte[payload.Length + 2];
        result[0] = (byte)(payload.Length + 1);
        payload.CopyTo(result.AsSpan(1));
        result[^1] = Checksum(result.AsSpan(0, result.Length - 1));
        return result;
    }

    /// <summary>Accepts trailing HID padding. Like minidsp-rs, defaults to length-only parsing.</summary>
    public static ReadOnlySpan<byte> Unframe(ReadOnlySpan<byte> packet, bool verifyChecksum = false)
    {
        if (packet.IsEmpty || packet[0] == 0)
            throw new InvalidDataException("Missing or zero packet length.");

        int length = packet[0];
        if (packet.Length < length)
            throw new InvalidDataException("Truncated packet.");
        if (verifyChecksum && (packet.Length == length || Checksum(packet[..length]) != packet[length]))
            throw new InvalidDataException("Missing or incorrect packet checksum.");

        return packet[1..length];
    }
}
