using System.Numerics;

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
    public static Complex UnitDelay(double hz) => Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / SampleRate);

    private static Biquad Normalize(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        var f = new Biquad((float)(b0/a0), (float)(b1/a0), (float)(b2/a0), (float)(-a1/a0), (float)(-a2/a0));
        if (Math.Abs(f.A2) >= 1 || 1.0 - f.A2 <= Math.Abs(f.A1))
            throw new ArgumentException("This filter is unstable at device precision.");
        return f;
    }

    public static Biquad Equalizer(EqShape shape, double hz, double gain, double q)
    {
        var (s, c) = Math.SinCos(2 * Math.PI * hz / SampleRate);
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

    public static Biquad[] Crossover(bool highPass, double hz, Slope slope)
    {
        double[] qs = slope switch
        {
            Slope.Butterworth12 => [Math.Sqrt(0.5)],
            Slope.Butterworth24 => [0.5411961, 1.306563],
            Slope.LinkwitzRiley24 => [Math.Sqrt(0.5), Math.Sqrt(0.5)],
            Slope.LinkwitzRiley48 => [0.5411961, 1.306563, 0.5411961, 1.306563],
            _ => throw new ArgumentOutOfRangeException(nameof(slope))
        };
        var (s, c) = Math.SinCos(2 * Math.PI * hz / SampleRate);
        return qs.Select(q =>
        {
            double b = (1 + (highPass ? c : -c)) / 2, alpha = s / (2*q);
            return Normalize(b, highPass ? -2*b : 2*b, b, 1+alpha, -2*c, 1-alpha);
        }).ToArray();
    }
}
