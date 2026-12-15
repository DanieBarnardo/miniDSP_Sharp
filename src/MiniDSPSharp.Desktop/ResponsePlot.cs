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
    private static readonly Pen GridLine = new(Brush.Parse("#314056"));
    private static readonly Pen Curve = new(Brush.Parse("#78E7C8"), 2);
    private static readonly IBrush Text = Brush.Parse("#B0C4DE");

    public ResponsePlot() => Height = 160;

    public void ShowCoefficients(float[] raw)
    {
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
        db = null;
        InvalidateVisual();
        if (setting == null) return;
        Biquad[] stages = setting switch
        {
            DspSetting.Peq p => [Biquad.Equalizer(p.Shape, p.Hz, p.Db, p.Q)],
            DspSetting.Crossover x => Biquad.Crossover(x.HighPass, x.Hz, x.Slope),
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
            var z = Biquad.UnitDelay(10 * Math.Pow(2000, i / 320d));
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
            db[i] = Math.Clamp(20 * Math.Log10(response.Magnitude), -48, 18);
        }
    }

    public override void Render(DrawingContext context)
    {
        void Label(string text, double x, double y) => context.DrawText(
            new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Text), new(x, y));
        Label(db == null ? "Check filter parameters" : title, 36, 0);
        Label("dB", 0, 0);
        Label("Hz", Bounds.Width - 18, 139);
        if (db == null) return;
        double width = Math.Max(1, Bounds.Width - 78);
        double Y(double value) => 24 + (18 - value) * 110 / 66;
        foreach (int gain in new[] { 12, 0, -12, -24, -36, -48 })
        {
            Label(gain.ToString(), 0, Y(gain) - 7);
            context.DrawLine(GridLine, new(36, Y(gain)), new(36 + width, Y(gain)));
        }
        foreach (int hz in new[] { 10, 100, 1000, 10000, 20000 })
        {
            double x = 36 + width * Math.Log(hz / 10.0, 2000);
            context.DrawLine(GridLine, new(x, 24), new(x, 134));
            Label(hz < 1000 ? hz.ToString() : $"{hz / 1000}k", x - 8, 139);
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
