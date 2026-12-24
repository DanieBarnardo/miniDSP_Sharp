using System.Numerics;
using MiniDSPSharp.Protocol;

namespace MiniDSPSharp.Core;

public enum EqShape { Peak, LowShelf, HighShelf, Notch }
public enum Slope { Butterworth12, Butterworth24, LinkwitzRiley24, LinkwitzRiley48 }

// Feedback coefficients use the miniDSP additive convention.
public readonly record struct Biquad(float B0, float B1, float B2, float A1, float A2)
{
    public const int SampleRate = 96000;
    public static Biquad Identity => new(1, 0, 0, 0, 0);
    public float[] Coefficients => [B0, B1, B2, A1, A2];
    public Complex Response(Complex z) => (B0 + z * (B1 + z * B2)) / (1 - z * (A1 + z * A2));
    private static double Angle(double hz, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        return 2 * Math.PI * hz / sampleRate;
    }
    public static Complex UnitDelay(double hz, int sampleRate = SampleRate) =>
        Complex.FromPolarCoordinates(1, -Angle(hz, sampleRate));

    private Biquad CheckStability()
    {
        if (Math.Abs(A2) >= 1 || 1.0 - A2 <= Math.Abs(A1))
            throw new ArgumentException("This filter is unstable at device precision.");
        return this;
    }

    public Biquad Quantize()
    {
        static float Fixed(float value) => FixedPoint.Decode(FixedPoint.Encode(value));
        // Flat filters must remain flat despite the asymmetric truncation of signed 5.23 words.
        CheckStability();
        if (B0 == 1 && B1 == -A1 && B2 == -A2) return Identity;
        return new Biquad(Fixed(B0), Fixed(B1), Fixed(B2), Fixed(A1), Fixed(A2)).CheckStability();
    }

    private static Biquad Normalize(double b0, double b1, double b2, double a0, double a1, double a2) =>
        new Biquad((float)(b0/a0), (float)(b1/a0), (float)(b2/a0), (float)(-a1/a0), (float)(-a2/a0)).CheckStability();

    public static Biquad Equalizer(EqShape shape, double hz, double gain, double q, int sampleRate = SampleRate)
    {
        var (s, c) = Math.SinCos(Angle(hz, sampleRate));
        double a = Math.Pow(10, gain / 40), alpha = s / (2 * q);
        double p = a + 1, m = a - 1, k = 2 * Math.Sqrt(a) * alpha;
        return shape switch
        {
            EqShape.Peak => Normalize(1+alpha*a, -2*c, 1-alpha*a, 1+alpha/a, -2*c, 1-alpha/a),
            EqShape.Notch => Normalize(1, -2*c, 1, 1+alpha, -2*c, 1-alpha),
            EqShape.LowShelf => Normalize(a*(p-m*c+k), 2*a*(m-p*c), a*(p-m*c-k),
                p+m*c+k, -2*(m+p*c), p+m*c-k),
            EqShape.HighShelf => Normalize(a*(p+m*c+k), -2*a*(m+p*c), a*(p+m*c-k),
                p-m*c+k, 2*(m-p*c), p-m*c-k),
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };
    }

    public static Biquad[] Crossover(bool highPass, double hz, Slope slope, int sampleRate = SampleRate)
    {
        double[] qs = slope switch
        {
            Slope.Butterworth12 => [Math.Sqrt(0.5)],
            Slope.Butterworth24 => [0.5411961, 1.306563],
            Slope.LinkwitzRiley24 => [Math.Sqrt(0.5), Math.Sqrt(0.5)],
            Slope.LinkwitzRiley48 => [0.5411961, 1.306563, 0.5411961, 1.306563],
            _ => throw new ArgumentOutOfRangeException(nameof(slope))
        };
        var (s, c) = Math.SinCos(Angle(hz, sampleRate));
        return qs.Select(q =>
        {
            double b = (1 + (highPass ? c : -c)) / 2, alpha = s / (2*q);
            return Normalize(b, highPass ? -2*b : 2*b, b, 1+alpha, -2*c, 1-alpha);
        }).ToArray();
    }
}
