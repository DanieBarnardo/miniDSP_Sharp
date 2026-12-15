// Adapted from minidsp-rs protocol/src/commands.rs (Apache-2.0).
namespace MiniDSPSharp.Protocol;

public abstract record Command
{
    public abstract byte[] Encode();
    public virtual bool Matches(Response response) => response is Response.Ack;

    public sealed record ReadHardwareId : Command
    {
        public override byte[] Encode() => [0x31];
        public override bool Matches(Response response) => response is Response.HardwareId;
    }

    public sealed record ReadMemory(ushort Address, byte Size) : Command
    {
        public override byte[] Encode()
        {
            // Reserve the response opcode and two address bytes.
            if (Size is 0 or > 251)
                throw new ArgumentOutOfRangeException(nameof(Size));
            return [0x05, (byte)(Address >> 8), unchecked((byte)Address), Size];
        }

        public override bool Matches(Response response) =>
            response is Response.MemoryData data && data.Address == Address && data.Bytes.Length == Size;
    }

    public sealed record ReadFloats(ushort Address, byte Count) : Command
    {
        public const int MaxCount = 14;

        public override byte[] Encode()
        {
            if (Count is 0 or > MaxCount)
                throw new ArgumentOutOfRangeException(nameof(Count));
            return [0x14, (byte)(Address >> 8), unchecked((byte)Address), Count];
        }

        public override bool Matches(Response response) =>
            response is Response.FloatData data && data.Address == Address && data.Values.Length == Count;
    }

    public sealed record SetConfig(byte Preset, bool Reset) : Command
    {
        public override byte[] Encode() => [0x25, Preset, Convert.ToByte(Reset)];
        public override bool Matches(Response response) => response is Response.ConfigChanged;
    }

    public sealed record SetSource(byte SourceId) : Command
    {
        public override byte[] Encode() => [0x34, SourceId];
    }

    public sealed record SetMute(bool Muted) : Command
    {
        public override byte[] Encode() => [0x17, Convert.ToByte(Muted)];
    }

    public sealed record SetVolume(float Decibels) : Command
    {
        public override byte[] Encode()
        {
            if (!float.IsFinite(Decibels) || Decibels is < -127 or > 0 || !float.IsInteger(Decibels * 2))
                throw new ArgumentOutOfRangeException(nameof(Decibels), "Use -127 to 0 dB in 0.5 dB steps.");
            return [0x42, (byte)(-2 * Decibels)];
        }
    }

    public sealed record DiracBypass(bool Bypassed) : Command
    {
        public override byte[] Encode() => [0x3F, Convert.ToByte(Bypassed)];
    }
}
