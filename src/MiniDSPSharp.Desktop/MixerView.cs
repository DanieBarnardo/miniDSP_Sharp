using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using MiniDSPSharp.Core;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Desktop;

internal sealed class MixerView : Grid
{
    private static readonly IBrush Purple = Brush.Parse("#341651");
    private static readonly IBrush Dark = Brush.Parse("#606064");
    private static readonly IBrush Gray = Brush.Parse("#BCBBC0");
    private static readonly IBrush Surface = Brush.Parse("#EAEAEC");
    private readonly Button[,] routes;
    private readonly Strip[] strips;
    private readonly UniformGrid channels;
    private readonly Grid? matrix;
    private readonly TextBlock? routingTitle;
    private readonly DspProfile profile;
    public Border? RoutingPage { get; }

    internal static string ChannelLabel(DspProfile profile, bool output, int index)
    {
        string name = output ? "Output" : "Input";
        return profile.IsTen ? $"{name} {index + 1} ({(index < 8 ? "Analogue" : "Digital")})" : $"{name} {index + 1}";
    }

    public MixerView(DspProfile profile, bool outputs, Action<Type, int, int, float?> open)
    {
        this.profile = profile;
        routes = outputs ? new Button[0, 0] : new Button[profile.Inputs, profile.Outputs];
        ColumnDefinitions = new(outputs || profile.IsTen ? "*" : "1*,2*");
        ColumnSpacing = 10;
        channels = new UniformGrid
        {
            Columns = outputs ? profile.Outputs : profile.Inputs, Rows = 1,
            MaxWidth = profile.IsTen ? 1350 : outputs ? 900 : 268
        };
        strips = Enumerable.Range(outputs ? profile.Inputs : 0, channels.Columns)
            .Select(i => new Strip(profile, i, open)).ToArray();
        foreach (var strip in strips) channels.Children.Add(strip);
        var title = outputs ? "Outputs" : "Inputs";
        if (profile.IsTen) title += "   ·   Meters unavailable";
        Children.Add(Panel(title, channels));
        if (outputs) return;

        matrix = new Grid
        {
            ColumnDefinitions = new("Auto" + string.Concat(Enumerable.Repeat(",*", profile.Outputs))),
            RowDefinitions = new("Auto" + string.Concat(Enumerable.Repeat(",Auto", profile.Inputs))),
            ColumnSpacing = profile.IsTen ? 4 : 8, RowSpacing = profile.IsTen ? 3 : 14,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = profile.IsTen ? 1200 : 600, Margin = new Thickness(12, 0, 12, 14)
        };
        for (int i = 0; i < profile.Inputs; i++)
        {
            AddCell(matrix, Caption(ChannelLabel(profile, false, i)), i + 1, 0);
            for (int j = 0; j < profile.Outputs; j++)
            {
                int input = i, output = j;
                if (i == 0) AddCell(matrix, Caption(profile.IsTen ? $"Out {j + 1}" : $"Output {j + 1}"), 0, j + 1);
                var cell = Key("—", () => open(typeof(Route), input, output, null));
                cell.Height = profile.IsTen ? 32 : 39;
                cell.FontSize = profile.IsTen ? 15 : 17;
                AutomationProperties.SetName(cell, $"Input {i + 1} to output {j + 1}");
                routes[i, j] = cell;
                AddCell(matrix, cell, i + 1, j + 1);
            }
        }
        if (profile.IsTen)
        {
            routingTitle = Caption("Routing", 19);
            RoutingPage = Panel(routingTitle, matrix);
            return;
        }
        var routing = Panel("Routing", matrix);
        routing.Child!.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(routing, 1);
        Children.Add(routing);
    }

    private static void AddCell(Grid grid, Control child, int row, int col)
    {
        SetColumn(child, col);
        SetRow(child, row);
        grid.Children.Add(child);
    }

    public void SetAnalogueOnly(bool hideDigital)
    {
        if (!profile.IsTen) return;
        int count = hideDigital ? 8 : 10;
        channels.Columns = count;
        // Keep the original global channel numbers and any fader drafts.
        for (int i = 8; i < 10; i++)
        {
            if (hideDigital) channels.Children.Remove(strips[i]);
            else if (!channels.Children.Contains(strips[i])) channels.Children.Add(strips[i]);
        }
        if (matrix == null) return;
        routingTitle!.Text = hideDigital ? "Analogue routing   ·   8 × 8" : "Routing   ·   Outputs 1–8 Analogue, 9–10 Digital";
        foreach (var cell in matrix.Children)
            cell.IsVisible = GetColumn(cell) <= count && GetRow(cell) <= count;
        for (int col = 9; col <= 10; col++)
            matrix.ColumnDefinitions[col].Width = hideDigital ? new GridLength(0) : GridLength.Star;
    }

    private static Border Panel(string title, Control child) => Panel(Caption(title, 19), child);

    private static Border Panel(TextBlock title, Control child)
    {
        var panel = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 18 };
        panel.Children.Add(title);
        AddCell(panel, child, 1, 0);
        return new Border
        {
            Child = panel, Background = Surface, Padding = new Thickness(12, 16),
            BorderBrush = Gray, BorderThickness = new Thickness(1)
        };
    }

    private static TextBlock Caption(string text, int size = 16) => new()
    {
        Text = text, FontSize = size, Foreground = Purple,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private static Button Key(string label, Action click)
    {
        var button = new Button
        {
            Content = label, HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 3), MinHeight = 28, FontSize = 15, Background = Gray
        };
        button.Click += (_, _) => click();
        return button;
    }

    public void UpdateLevels(float[] values)
    {
        foreach (var strip in strips)
            if (strip.Meter != null)
                strip.Meter.Level = values.Length == profile.Inputs + profile.Outputs ? values[strip.Index] : float.NaN;
    }

    public void Refresh(Func<Type, int, int, DspSetting?> find)
    {
        foreach (var strip in strips) strip.Refresh(find);
        for (int i = 0; i < routes.GetLength(0); i++)
        for (int j = 0; j < routes.GetLength(1); j++)
        {
            var cell = routes[i, j];
            var route = find(typeof(Route), i, j) as Route;
            cell.Content = route == null ? "-" : !route.Enabled ? "Off" : profile.IsTen ? "On" : $"{route.Db:0.##} dB";
            cell.Background = route?.Enabled == true ? profile.IsTen ? Purple : Brush.Parse("#66656C") : Dark;
            cell.Foreground = route?.Enabled == true ? Brush.Parse("#FFFF84") : Brushes.White;
        }
    }

    private sealed class Strip : Grid
    {
        public int Index { get; }
        public LevelBar? Meter { get; }
        private readonly Slider fader = new()
        {
            Classes = { "fader" }, Margin = new Thickness(0, 2, 0, 10), Orientation = Orientation.Vertical, Minimum = -72, Maximum = 12,
            SmallChange = 0.1, LargeChange = 1, TickFrequency = 0.1, IsSnapToTickEnabled = true
        };
        private readonly Button gain, mute;
        private float? draft;
        private bool loading;

        public Strip(DspProfile profile, int index, Action<Type, int, int, float?> open)
        {
            Index = index;
            bool output = index >= profile.Inputs;
            int local = output ? index - profile.Inputs : index;
            string label = ChannelLabel(profile, output, local);
            RowDefinitions = new("Auto,*,Auto");
            RowSpacing = 5;
            MaxWidth = output ? 196 : 108;
            if (profile.IsTen) Margin = new Thickness(2, 0);
            var caption = Caption(label.Replace(" (", "\n").TrimEnd(')'), profile.IsTen ? 14 : 17);
            caption.TextAlignment = TextAlignment.Center;
            Children.Add(caption);
            var levels = new Grid { ColumnDefinitions = new(profile.IsTen ? "38" : "64,38"),
                MinHeight = 164, HorizontalAlignment = HorizontalAlignment.Center };
            if (!profile.IsTen) levels.Children.Add(Meter = new LevelBar());
            AutomationProperties.SetName(fader, $"{label} gain draft");
            AddCell(levels, fader, 0, profile.IsTen ? 0 : 1);
            AddCell(this, levels, 1, 0);
            var keys = new StackPanel { Spacing = 2 };
            gain = Key("—", () => open(typeof(Gain), index, 0, draft));
            gain.Background = Dark;
            gain.Foreground = Brushes.White;
            AutomationProperties.SetName(gain, $"{label} gain");
            ToolTip.SetTip(gain, "Review gain and apply. Moving the fader only previews a change.");
            fader.ValueChanged += (_, _) =>
            {
                if (loading) return;
                draft = (float)fader.Value;
                gain.Content = $"{draft:F1} dB *";
            };
            keys.Children.Add(gain);
            keys.Children.Add(Key("PEQ", () => open(typeof(Peq), index, 0, null)));
            if (output)
            {
                var extra = new UniformGrid { Columns = profile.IsTen ? 1 : 2, Rows = profile.IsTen ? 4 : 3 };
                void Add(string name, Type type, int slot = 0) =>
                    extra.Children.Add(new Border { Padding = new Thickness(1), Child = Key(name, () => open(type, local, slot, null)) });
                Add("HPF", typeof(Crossover));
                Add("LPF", typeof(Crossover), 1);
                Add("Delay", typeof(Delay));
                Add("Polarity", typeof(Polarity));
                if (!profile.IsTen)
                {
                    Add("Comp", typeof(Compressor));
                    Add("FIR", typeof(Fir));
                }
                keys.Children.Add(extra);
            }
            mute = Key("Mute", () => open(typeof(Mute), index, 0, null));
            mute.Foreground = Brushes.White;
            AutomationProperties.SetName(mute, $"{label} mute");
            keys.Children.Add(mute);
            AddCell(this, keys, 2, 0);
        }

        public void Refresh(Func<Type, int, int, DspSetting?> find)
        {
            loading = true;
            draft = null;
            var value = find(typeof(Gain), Index, 0) as Gain;
            fader.Value = value?.Db ?? 0;
            fader.IsEnabled = value != null;
            gain.Content = value == null ? "— dB" : $"{value.Db:F1} dB";
            var state = find(typeof(Mute), Index, 0) as Mute;
            mute.Content = state == null ? "Mute —" : state.Muted ? "Muted" : "Mute";
            mute.Background = state?.Muted == true ? Brush.Parse("#AD263E") : Purple;
            loading = false;
        }
    }
}

internal sealed class LevelBar : Control
{
    private readonly LinearGradientBrush gradient = new()
    {
        StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        GradientStops = [new(Colors.ForestGreen, 0), new(Colors.LimeGreen, 0.55),
            new(Colors.Gold, 0.82), new(Colors.OrangeRed, 0.93), new(Colors.Red, 1)]
    };
    private float level = float.NaN;
    public float Level
    {
        set { if (!level.Equals(value)) { level = value; InvalidateVisual(); } }
    }

    public override void Render(DrawingContext context)
    {
        double height = Bounds.Height - 32;
        if (height <= 0) return;
        var track = new Rect(2, 12, 27, height);
        context.FillRectangle(Brush.Parse("#171A20"), track);
        using (context.PushOpacity(0.38)) context.FillRectangle(gradient, track);
        double Y(double db) => 12 + height * (12 - db) / 84;
        void Text(string text, double x, double y) => context.DrawText(new FormattedText(text,
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 12, Brush.Parse("#382650")), new Point(x, y));
        if (float.IsFinite(level))
        {
            double top = Y(Math.Clamp(level, -72, 12));
            using (context.PushClip(new Rect(2, top, 27, Math.Max(0, track.Bottom - top))))
                context.FillRectangle(gradient, track);
        }
        var tick = new Pen(Brush.Parse("#A2A2AA"));
        for (int db = 12; db >= -72; db -= 12)
        {
            double y = Y(db);
            Text(db.ToString(), 36, y - 8);
            context.DrawLine(tick, new(58, y), new(64, y));
        }
        Text(float.IsFinite(level) ? $"{level:F1}" : "—", 0, track.Bottom + 1);
    }
}
