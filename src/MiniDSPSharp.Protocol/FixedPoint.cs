// Adapted from minidsp-rs protocol/src/fixed_point.rs (Apache-2.0).
namespace MiniDSPSharp.Protocol;

/// <summary>Signed 5.23 gain and coefficient words. Integer control words use a separate encoding.</summary>
public static class FixedPoint
{
    private const int Scale = 1 << 23;

    public static uint Encode(float value)
    {
        // For representable coefficients the upstream biased truncation is a floor,
        // including for negative values. Never wrap an out-of-range coefficient.
        if (!float.IsFinite(value) || value is < -16 or >= 16)
            throw new ArgumentOutOfRangeException(nameof(value), "Coefficient exceeds 5.23 precision.");
        return unchecked((uint)(int)Math.Floor((double)value * Scale)) & 0x0FFF_FFFF;
    }

    public static float Decode(uint word)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(word, 0x0FFF_FFFFu);
        return ((int)(word << 4) >> 4) / (float)Scale;
    }
}
