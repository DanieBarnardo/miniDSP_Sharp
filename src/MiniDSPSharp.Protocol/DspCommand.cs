// 2x4 HD wire format adapted from minidsp-rs protocol/src/commands.rs (Apache-2.0).
using System.Buffers.Binary;

namespace MiniDSPSharp.Protocol;

public sealed record DspCommand : Command
{
    private readonly byte[] payload;
    private DspCommand(byte[] bytes) => payload = bytes;
    public override byte[] Encode() => (byte[])payload.Clone();
    public override bool Matches(Response response) =>
        payload[0] == 0x39 ? response is Response.FirLoadSize : response is Response.Ack;

    private static byte[] Register(byte opcode, int address, int size, bool flag = true)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)address, 65535u);
        var data = new byte[size];
        data[0] = opcode;
        data[1] = flag ? (byte)0x80 : (byte)0;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), (ushort)address);
        return data;
    }

    public static DspCommand Integer(int address, int value)
    {
        var data = Register(0x13, address, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), checked((ushort)value));
        return new(data);
    }

    private static DspCommand Floats(byte[] data, int offset, ReadOnlySpan<float> values)
    {
        foreach (var value in values)
        {
            if (!float.IsFinite(value)) throw new ArgumentException("Coefficients must be finite.");
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset), value);
            offset += 4;
        }
        return new(data);
    }

    public static DspCommand Float(int address, float value) => Floats(Register(0x13, address, 8), 4, [value]);
    public static DspCommand Bypass(int address, bool bypass) => new(Register(0x19, address, 4, bypass));

    public static DspCommand Biquad(int address, ReadOnlySpan<float> values)
    {
        if (values.Length != 5) throw new ArgumentException("Expected five coefficients.");
        return Floats(Register(0x30, address, 26), 6, values);
    }

    public static DspCommand FirStart(byte output) => new([0x39, output]);
    public static DspCommand FirData(byte output, ReadOnlySpan<float> values)
    {
        if (values.Length is < 1 or > 14) throw new ArgumentOutOfRangeException(nameof(values));
        var data = new byte[2 + 4 * values.Length];
        data[0] = 0x3A;
        data[1] = output;
        return Floats(data, 2, values);
    }
    public static DspCommand FirEnd() => new([0x3B]);
}
