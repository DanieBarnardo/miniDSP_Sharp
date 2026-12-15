// Adapted from minidsp-rs protocol/src/commands.rs (Apache-2.0).
using System.Buffers.Binary;

namespace MiniDSPSharp.Protocol;

public abstract record Response
{
    public sealed record Ack : Response;
    public sealed record ConfigChanged : Response;
    public sealed record HardwareId(byte FirmwareMajor, byte FirmwareMinor, byte Id) : Response;
    public sealed record MemoryData(ushort Address, ReadOnlyMemory<byte> Bytes) : Response;
    public sealed record FloatData(ushort Address, ReadOnlyMemory<float> Values) : Response;
    public sealed record FirLoadSize(ushort Size) : Response;
    public sealed record Unknown(byte Opcode, ReadOnlyMemory<byte> Payload) : Response;

    public static Response Decode(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
            return new Ack();

        var body = payload[1..];
        switch (payload[0])
        {
            case 0x31 when body.Length >= 3:
                return new HardwareId(body[0], body[1], body[2]);
            case 0x05 when body.Length >= 2:
                return new MemoryData(BinaryPrimitives.ReadUInt16BigEndian(body), body[2..].ToArray());
            case 0x14 when body.Length >= 2 && (body.Length - 2) % 4 == 0:
                var values = new float[(body.Length - 2) / 4];
                for (int i = 0; i < values.Length; i++)
                    values[i] = BinaryPrimitives.ReadSingleLittleEndian(body[(2 + 4 * i)..]);
                return new FloatData(BinaryPrimitives.ReadUInt16BigEndian(body), values);
            case 0x39 when body.Length >= 2:
                return new FirLoadSize(BinaryPrimitives.ReadUInt16BigEndian(body));
            case 0xAB:
                return new ConfigChanged();
            case 0x31 or 0x05 or 0x14 or 0x39:
                throw new InvalidDataException($"Malformed response for opcode 0x{payload[0]:X2}.");
            default:
                return new Unknown(payload[0], body.ToArray());
        }
    }
}
