using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MiniDSPSharp.Core;

namespace MiniDSPSharp.Desktop;

public sealed class ResponsePlot : Control
{
    private double[]? db;
    private string title = "";
    private readonly Pen GridLine = new(Brush.Parse("#B3B3BA"));
    private readonly Pen Curve = new(Brush.Parse("#DE7900"), 2);
    private readonly IBrush Text = Brush.Parse("#393441");

    private bool equalizer;
    internal DspProfile Profile { get; set; } = DspProfile.Two;
    public ResponsePlot() => Height = 233;

    internal Biquad Design(DspSetting.Peq eq)
    {
        var design = Biquad.Equalizer(eq.Shape, eq.Hz, eq.Db, eq.Q, Profile.SampleRate);
        return Profile.IsTen ? design.Quantize() : design;
    }

    public void ShowEqualizer(Biquad[] stages, int known, bool enabled)
    {
        equalizer = true;
        title = $"PEQ preview   ·   {stages.Length} enabled" +
            (known < Profile.Bands ? $"   ·   {Profile.Bands - known} unavailable bands omitted" : "") +
            (enabled ? "" : "   ·   Selected band bypassed");
        Calculate(stages, null);
        InvalidateVisual();
    }

    public void ShowCoefficients(float[] raw)
    {
        equalizer = raw.Length == 5;
        var stages = new Biquad[raw.Length / 5];
        for (int i = 0; i < stages.Length; i++)
        {
            int j = i * 5;
            stages[i] = new(raw[j], raw[j+1], raw[j+2], raw[j+3], raw[j+4]);
        }
        title = "USB coefficients · Bypass unknown";
        Calculate(stages, null);
        InvalidateVisual();
    }

    public void Show(DspSetting? setting)
    {
        equalizer = false;
        db = null;
        InvalidateVisual();
        if (setting == null) return;
        Biquad[] stages = setting switch
        {
            DspSetting.Peq p => [Design(p)],
            DspSetting.Crossover x => Biquad.Crossover(x.HighPass, x.Hz, x.Slope, Profile.SampleRate)
                .Select(b => Profile.IsTen ? b.Quantize() : b).ToArray(),
            _ => []
        };
        bool active = setting is DspSetting.Peq { Enabled: true } or DspSetting.Crossover { Enabled: true }
            or DspSetting.Fir { Enabled: true };
        title = (setting is DspSetting.Fir f ? $"FIR · {f.Taps.Length} taps" : "Filter response")
            + (active ? "   ·   Preview" : "   ·   Preview only, bypassed");
        Calculate(stages, setting);
    }

    private void Calculate(Biquad[] stages, DspSetting? setting)
    {
        db = new double[321];
        for (int i = 0; i < db.Length; i++)
        {
            var z = Biquad.UnitDelay(10 * Math.Pow(2000, i / 320d), Profile.SampleRate);
            Complex response = 1;
            foreach (var stage in stages) response *= stage.Response(z);
            if (setting is DspSetting.Fir fir)
            {
                response = 0;
                for (int j = fir.Taps.Length - 1; j >= 0; j--) response = response * z + fir.Taps[j];
            }
            if (!double.IsFinite(response.Magnitude))
            {
                db = null;
                return;
            }
            db[i] = Math.Clamp(20 * Math.Log10(response.Magnitude), equalizer ? -20 : -48, equalizer ? 20 : 18);
        }
    }

    public override void Render(DrawingContext context)
    {
        void Label(string text, double x, double y) => context.DrawText(
            new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Text), new(x, y));
        Label(db == null ? "Check filter parameters" : title, 36, 0);
        Label("dB", 0, 0);
        Label("Hz", Bounds.Width - 18, Height - 19);
        if (db == null) return;
        double width = Math.Max(1, Bounds.Width - 78);
        double bottom = Height - 25;
        double Y(double value) => 24 + ((equalizer ? 20 : 18) - value) * (bottom - 24) / (equalizer ? 40 : 66);
        var major = new Pen(Brush.Parse("#858592"));
        context.FillRectangle(Brush.Parse("#F6F6F7"), new Rect(36, 24, width, bottom - 24));
        foreach (int gain in equalizer ? new[] { 20, 15, 10, 5, 0, -5, -10, -15, -20 } : new[] { 12, 0, -12, -24, -36, -48 })
        {
            Label(gain.ToString(), 0, Y(gain) - 7);
            context.DrawLine(gain == 0 ? major : GridLine, new(36, Y(gain)), new(36 + width, Y(gain)));
        }
        for (int decade = 10; decade <= 10000; decade *= 10)
        for (int step = 1; step < 10 && step * decade <= 20000; step++)
        {
            int hz = step * decade;
            double x = 36 + width * Math.Log(hz / 10.0, 2000);
            context.DrawLine(step == 1 ? major : GridLine, new(x, 24), new(x, bottom));
            if (step is 1 or 2 or 5) Label(hz.ToString(), x - 11, bottom + 4);
        }
        var line = new StreamGeometry();
        using (var path = line.Open())
        {
            path.BeginFigure(new(36, Y(db[0])), false);
            for (int i = 1; i < db.Length; i++) path.LineTo(new(36 + width * i / 320, Y(db[i])));
            path.EndFigure(false);
        }
        context.DrawGeometry(null, Curve, line);
    }
}
