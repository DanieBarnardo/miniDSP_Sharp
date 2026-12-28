using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MiniDSPSharp.Core;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Desktop;

public sealed partial class DspEditor
{
    private TextBlock? coefficients;

    private void InitializeBands()
    {
        string[] colors = ["#347BA6", "#237F82", "#31833D", "#797C24", "#B55909",
            "#C43717", "#C71C35", "#B11971", "#783178", "#393480"];
        bands.Children.Clear();
        bands.ColumnDefinitions.Clear();
        for (int i = 0; i < Profile.Bands; i++)
        {
            int band = i;
            bands.ColumnDefinitions.Add(new ColumnDefinition());
            var key = new Button
            {
                Content = $"EQ{i + 1}", Background = Brush.Parse(colors[i]), Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Stretch, Height = 36, Padding = new Thickness(0),
                BorderBrush = Brush.Parse("#261A38")
            };
            key.Click += (_, _) => slot.SelectedIndex = band;
            Grid.SetColumn(key, band);
            bands.Children.Add(key);
        }
    }

    private void SelectBand()
    {
        for (int i = 0; i < bands.Children.Count; i++)
        {
            var key = (Button)bands.Children[i];
            key.FontWeight = i == Slot ? FontWeight.Bold : FontWeight.Normal;
            key.BorderThickness = new Thickness(0, 0, 0, i == Slot ? 5 : 0);
        }
    }

    private void BuildEqualizer(Peq? saved)
    {
        var row = new Grid { ColumnDefinitions = new("165,*,*,*,155"), ColumnSpacing = 16 };
        var controls = new StackPanel { Spacing = 5 };
        controls.Children.Add(Label($"PARAMETRIC EQ\nBAND {Slot + 1}", 14));
        var advanced = new Button { Content = "Advanced", HorizontalAlignment = HorizontalAlignment.Stretch };
        controls.Children.Add(advanced);
        row.Children.Add(controls);
        var hz = Parameter(1, "Frequency (Hz)", saved?.Hz ?? 1000, 10, 20000, true);
        var db = Parameter(2, "Gain (dB)", saved?.Db ?? 0, -16, 16, false);
        var q = Parameter(3, "Q", saved?.Q ?? 0.7071f, 0.1, 50, true);
        var filter = new StackPanel { Spacing = 2 };
        var shape = Select(["Peak", "Low shelf", "High shelf", "Notch"], (int)(saved?.Shape ?? EqShape.Peak));
        var bypass = new CheckBox { Content = "Bypass", IsChecked = saved?.Enabled != true };
        filter.Children.Add(shape);
        filter.Children.Add(bypass);
        Grid.SetColumn(filter, 4);
        row.Children.Add(filter);
        form.Children.Add(row);
        var values = Label("");
        coefficients = values;
        values.IsVisible = false;
        form.Children.Add(values);
        advanced.Click += (_, _) =>
        {
            values.IsVisible = !values.IsVisible;
            advanced.Content = values.IsVisible ? "Basic" : "Advanced";
        };
        read = () => new Peq(Index, Slot, (EqShape)shape.SelectedIndex, hz(), db(), q(), bypass.IsChecked == false);
        bypass.IsCheckedChanged += (_, _) => Preview();
        bypass.Click += async (_, _) => await LiveEdit();
        shape.SelectionChanged += async (_, _) =>
        {
            row.Children[2].IsEnabled = shape.SelectedIndex != (int)EqShape.Notch;
            Preview();
            await LiveEdit();
        };
        row.Children[2].IsEnabled = shape.SelectedIndex != (int)EqShape.Notch;

        Func<float> Parameter(int column, string label, float initial, double min, double max, bool logarithmic)
        {
            double Position(double value) => logarithmic ? Math.Log(value / min) / Math.Log(max / min) : (value - min) / (max - min);
            var field = new TextBox { Text = initial.ToString(CultureInfo.InvariantCulture), Width = 74, MinWidth = 0 };
            var slider = new Slider { Minimum = 0, Maximum = 1, Value = Position(initial), SmallChange = 0.001, LargeChange = 0.05 };
            slider.AddHandler(PointerReleasedEvent, async (_, _) => await LiveEdit(),
                Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
            AutomationProperties.SetName(slider, label);
            AutomationProperties.SetName(field, label);
            var entry = new DockPanel();
            DockPanel.SetDock(field, Dock.Right);
            entry.Children.Add(field);
            entry.Children.Add(Label(label, 13));
            var columnPanel = new StackPanel { Spacing = 2, Children = { slider, entry } };
            Grid.SetColumn(columnPanel, column);
            row.Children.Add(columnPanel);
            bool syncing = false;
            bool Parse(out float value) => float.TryParse(field.Text?.Replace(',', '.'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
            slider.ValueChanged += (_, _) =>
            {
                if (syncing) return;
                double value = logarithmic ? min * Math.Pow(max / min, slider.Value) : min + (max - min) * slider.Value;
                field.Text = value.ToString("0.##", CultureInfo.InvariantCulture);
            };
            field.TextChanged += (_, _) =>
            {
                if (Parse(out var value) && value >= min && value <= max)
                {
                    syncing = true;
                    slider.Value = Position(value);
                    syncing = false;
                }
                Preview();
            };
            return () => Parse(out var value) ? value : throw new ArgumentException($"Enter a number for {label}.");
        }
    }

    private void PreviewEqualizer(Peq selected)
    {
        var active = new List<Biquad>();
        int known = 0;
        for (int i = 0; i < Profile.Bands; i++)
        {
            var eq = i == Slot ? selected : FindSetting(typeof(Peq), Index, i) as Peq;
            if (eq == null) continue;
            known++;
            if (eq.Enabled) active.Add(plot.Design(eq));
        }
        var design = plot.Design(selected);
        if (coefficients != null)
            coefficients.Text = "Biquad preview    " + string.Join("     ", new[] { "b0", "b1", "b2", "a1", "a2" }
                .Zip(design.Coefficients, (key, value) => $"{key} = {value:G8}"));
        plot.ShowEqualizer(active.ToArray(), known, selected.Enabled);
    }
}
