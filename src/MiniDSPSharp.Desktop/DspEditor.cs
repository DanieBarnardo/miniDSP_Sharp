using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MiniDSPSharp.Core;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Desktop;

public sealed class DspEditor : UserControl
{
    private static readonly IBrush Mint = Brush.Parse("#78E7C8");
    private static readonly IBrush Soft = Brush.Parse("#ACBED4");
    private static readonly string[] Outputs = ["Output 1", "Output 2", "Output 3", "Output 4"];
    private static readonly string[] Inputs = ["Input 1", "Input 2"];
    private static readonly Type[] Types = [typeof(Gain), typeof(Mute), typeof(Route), typeof(Delay),
        typeof(Polarity), typeof(Peq), typeof(Crossover), typeof(Compressor), typeof(Fir)];

    private readonly ComboBox block = Select(["Channel gain", "Channel mute", "Routing", "Delay", "Polarity",
        "Parametric EQ", "Crossover", "Compressor", "FIR filter"], 0);
    private readonly ComboBox channel = Select([], -1), slot = Select([], -1);
    private readonly TextBlock heading = Label("Searching for miniDSP…", 21);
    private readonly TextBlock note = Label("");
    private readonly TextBlock result = Label("");
    private readonly TextBlock levels = Label("");
    private readonly StackPanel form = new() { Spacing = 14 };
    private readonly StackPanel edit = new() { Spacing = 14 };
    private readonly Button apply = new() { Content = "Apply settings", Background = Mint, Foreground = Brushes.Black,
        FontWeight = FontWeight.SemiBold, Padding = new Thickness(20, 10) };
    private readonly ResponsePlot plot = new();
    private readonly DispatcherTimer progress = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private DeviceSnapshot? sample;
    private Func<DspSetting>? read;
    private bool changing, sending, downloading;
    private readonly TextBlock source = Label("");
    private readonly Button download = new() { Content = "Download active preset" };
    private readonly Button xml = new() { Content = "Open preset XML…" };
    private DspConfiguration? imported;
    private int Index => channel.SelectedIndex;
    private int Slot => Math.Max(0, slot.SelectedIndex);
    private Type Kind => Types[block.SelectedIndex];

    public DspEditor()
    {
        var selectors = new WrapPanel();
        selectors.Children.Add(block);
        selectors.Children.Add(channel);
        selectors.Children.Add(slot);
        var panel = new StackPanel { Margin = new Thickness(26, 16), Spacing = 15 };
        panel.Children.Add(heading);
        panel.Children.Add(levels);
        var actions = new WrapPanel();
        download.Margin = new Thickness(0, 0, 10, 0);
        actions.Children.Add(download);
        actions.Children.Add(xml);
        edit.Children.Add(actions);
        edit.Children.Add(source);
        edit.Children.Add(selectors);
        edit.Children.Add(note);
        edit.Children.Add(new Border
        {
            Background = Brush.Parse("#1D2635"), Padding = new Thickness(18), CornerRadius = new CornerRadius(12),
            Child = form
        });
        edit.Children.Add(plot);
        edit.Children.Add(apply);
        panel.Children.Add(edit);
        panel.Children.Add(result);
        Content = new ScrollViewer { Content = panel };
        edit.IsVisible = false;
        levels.Foreground = Mint;
        levels.FontSize = 14;
        block.SelectionChanged += (_, _) => Configure();
        channel.SelectionChanged += (_, _) => LoadSetting();
        slot.SelectionChanged += (_, _) => LoadSetting();
        apply.Click += (_, _) => Send();
        download.Click += (_, _) =>
        {
            if (sample == null || !sample.Controls.Download(sample.Status.Preset)) return;
            downloading = true;
            edit.IsEnabled = false;
            source.Text = "Reading current DSP settings…";
            progress.Start();
        };
        xml.Click += async (_, _) => await OpenXml();
        progress.Tick += (_, _) =>
        {
            if (downloading && sample != null) source.Text = $"Reading preset {sample.Status.Preset + 1}…  {sample.Controls.Progress}%";
            else if (sample != null) result.Text = $"Sending to {sample.Device.Model}…  {sample.Controls.Progress}%";
        };
    }

    public void Update(DeviceSnapshot next)
    {
        bool changed = sample?.Controls != next.Controls || sample.Status.Preset != next.Status.Preset;
        sample = next;
        heading.Text = $"{next.Device.Model}   ·   Preset {next.Status.Preset + 1}   ·   {(next.IsDemo ? "Demo mode" : "USB live")}";
        edit.IsVisible = next.Device.Is2x4Hd;
        if (changed)
        {
            bool interrupted = sending;
            imported = null;
            xml.Content = "Open preset XML…";
            downloading = false;
            ShowSource();
            progress.Stop();
            sending = false;
            if (edit.IsVisible) Configure();
            else result.Text = "Signal processing requires a miniDSP 2x4 HD.";
            if (interrupted) Warn("Device or preset changed. Check the previous device before retrying.");
        }
        else if (downloading && !next.Controls.IsBusy)
        {
            downloading = false;
            progress.Stop();
            if (next.Controls.Error != null)
            {
                source.Foreground = Brush.Parse("#FFB686");
                source.Text = next.Controls.Error + " Current fields unchanged.";
            }
            else
            {
                imported = null;
                xml.Content = "Open preset XML…";
                ShowSource();
                LoadSetting();
            }
        }
        else if (sending && !next.Controls.IsBusy)
        {
            progress.Stop();
            sending = false;
            if (next.Controls.Error != null) Warn(next.Controls.Error);
            else
            {
                result.Foreground = Mint;
                result.Text = next.IsDemo ? "Applied to the simulated preset." : "Device acknowledged the commands.";
                note.Text = imported != null ? "XML preview · Selected block sent." : StoredNote();
            }
        }
        edit.IsEnabled = !sending && !downloading && !next.Controls.IsBusy;
        levels.Text = next.Levels.Length == 6
            ? $"IN   {next.Levels[0]:F1}   {next.Levels[1]:F1}      OUT   {string.Join("   ", next.Levels.Skip(2).Select(v => $"{v:F1}"))}   dBFS"
            : "";
        if (Kind == typeof(Compressor) && Index >= 0 && Index < next.Compression.Length)
            levels.Text += $"\nCompressor meter   {next.Compression[Index]:F1} dB";
    }

    private void ShowSource()
    {
        source.Foreground = Soft;
        var config = imported ?? sample?.Controls.Configuration;
        source.Text = imported != null ? $"XML preview · {imported.Count} blocks · Apply sends only the selected block" :
            config == null ? "Download checks readable registers only. Full preset recovery may require XML." :
            $"{(sample!.IsDemo ? "Demo" : "USB")} download · {config.Count} editable blocks" +
            (config.RawCount == 0 ? "" : $" · {config.RawCount} coefficient sets") +
            (config.Count < 104 ? " · Partial" : "");
    }

    private async Task OpenXml()
    {
        if (imported != null)
        {
            imported = null;
            xml.Content = "Open preset XML…";
            ShowSource();
            LoadSetting();
            return;
        }
        var host = TopLevel.GetTopLevel(this);
        var original = sample;
        if (host == null || original == null) return;
        try
        {
            var files = await host.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Open a 2x4 HD preset", FileTypeFilter = [new("miniDSP XML") { Patterns = ["*.xml"] }]
            });
            if (files.Count == 0) return;
            await using var stream = await files[0].OpenReadAsync();
            var config = await Task.Run(() => DspConfiguration.FromXml(stream));
            if (sample?.Controls != original.Controls || sample.Status.Preset != original.Status.Preset) return;
            imported = config;
            xml.Content = "Close XML preview";
            ShowSource();
            LoadSetting();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or FormatException or
            OverflowException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            source.Foreground = Brush.Parse("#FFB686");
            source.Text = "Could not open this 2x4 HD preset. Check the XML format.";
        }
    }

    private void Configure()
    {
        if (sample == null || block.SelectedIndex < 0) return;
        changing = true;
        int prior = channel.SelectedItem is string name ? Array.IndexOf(Outputs, name) : -1;
        string[] names = Kind == typeof(Route) ? Inputs :
            Kind == typeof(Gain) || Kind == typeof(Mute) || Kind == typeof(Peq) ? [.. Inputs, .. Outputs] : Outputs;
        channel.ItemsSource = names;
        channel.SelectedIndex = prior >= 0 && names.Length >= 4 ? prior + names.Length - 4 : 0;
        string[] slots = Kind == typeof(Route) ? Outputs :
            Kind == typeof(Peq) ? Enumerable.Range(1, 10).Select(i => $"Band {i}").ToArray() :
            Kind == typeof(Crossover) ? ["High-pass", "Low-pass"] : [];
        slot.ItemsSource = slots;
        slot.IsVisible = slots.Length > 0;
        slot.SelectedIndex = slots.Length > 0 ? 0 : -1;
        changing = false;
        LoadSetting();
    }

    private string StoredNote() => sample!.IsDemo ? "Stored in this demo preset." :
        "96 kHz profile · Last edit in this session, unverified.";

    private void LoadSetting(bool replacement = false)
    {
        if (changing || sample == null || Index < 0 || block.SelectedIndex < 0) return;
        form.Children.Clear();
        result.Text = "";
        var config = imported ?? sample.Controls.Configuration;
        var loaded = config?.Find(Kind, Index, Slot);
        var saved = loaded ?? sample.Controls.LastSetting(sample.Status.Preset, Kind, Index, Slot);
        apply.IsVisible = true;
        if (!replacement && config?.Raw(Kind, Index, Slot) is { } raw)
        {
            note.Text = "Raw USB coefficients · Original design and bypass state unavailable.";
            form.Children.Add(Label("Biquad coefficients (b0, b1, b2, a1, a2)"));
            form.Children.Add(new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 104,
                Text = string.Join("  ", raw.Select(v => v.ToString("G8", CultureInfo.InvariantCulture))) });
            var replace = new Button { Content = "Edit a replacement…" };
            replace.Click += (_, _) => LoadSetting(true);
            form.Children.Add(replace);
            read = null;
            apply.IsVisible = false;
            plot.IsVisible = true;
            plot.ShowCoefficients(raw);
            return;
        }
        note.Text = loaded != null ? imported != null ? "XML values · Apply writes this block only." :
            sample.IsDemo ? "Read from the simulated device." : "Read from USB registers · 96 kHz profile." :
            saved != null ? StoredNote() : sample.IsDemo ? "Demo preset defaults" :
            "Not downloaded · Starting values only. Apply writes this block to USB.";
        apply.Content = sample.IsDemo ? "Apply to demo" : "Apply to USB device";
        plot.IsVisible = Kind == typeof(Peq) || Kind == typeof(Crossover) || Kind == typeof(Fir);
        read = null;
        if (Kind == typeof(Gain))
        {
            var gain = Number("Channel gain (dB)   −72 to +12", (saved as Gain)?.Db ?? 0);
            read = () => new Gain(Index, gain());
        }
        else if (Kind == typeof(Mute))
        {
            var muted = Toggle("Mute channel", (saved as Mute)?.Muted ?? false);
            read = () => new Mute(Index, muted());
        }
        else if (Kind == typeof(Route))
        {
            var s = saved as Route;
            var enabled = Toggle("Route input to output", s?.Enabled ?? (Index == Slot % 2));
            var gain = Number("Mix gain (dB)   −72 to +12", s?.Db ?? 0);
            read = () => new Route(Index, Slot, gain(), enabled());
        }
        else if (Kind == typeof(Delay))
        {
            var delay = Number("Output delay (ms)   0 to 80", (float)((saved as Delay)?.Ms ?? 0));
            form.Children.Add(Label("Rounded to the nearest sample at 96 kHz."));
            read = () => new Delay(Index, delay());
        }
        else if (Kind == typeof(Polarity))
        {
            var invert = Toggle("Invert polarity", (saved as Polarity)?.Inverted ?? false);
            form.Children.Add(Label("Inversion changes the sign of the signal without changing its level."));
            read = () => new Polarity(Index, invert());
        }
        else if (Kind == typeof(Peq))
        {
            var s = saved as Peq;
            var enabled = Toggle("Enable band", s?.Enabled ?? false);
            var shape = Select(["Peak", "Low shelf", "High shelf", "Notch"], (int)(s?.Shape ?? EqShape.Peak));
            form.Children.Add(shape);
            var hz = Number("Frequency (Hz)", s?.Hz ?? 1000);
            var db = Number("Gain (dB)   ·   ignored for notch", s?.Db ?? 0);
            var q = Number("Q", s?.Q ?? 0.7071f);
            read = () => new Peq(Index, Slot, (EqShape)shape.SelectedIndex, hz(), db(), q(), enabled());
            shape.SelectionChanged += (_, _) => Preview();
        }
        else if (Kind == typeof(Crossover))
        {
            var s = saved as Crossover;
            var enabled = Toggle("Enable crossover", s?.Enabled ?? false);
            var slope = Select(["Butterworth 12 dB/oct", "Butterworth 24 dB/oct", "Linkwitz-Riley 24 dB/oct",
                "Linkwitz-Riley 48 dB/oct"], (int)(s?.Slope ?? Slope.LinkwitzRiley24));
            form.Children.Add(slope);
            var hz = Number("Cutoff (Hz)", s?.Hz ?? 80);
            read = () => new Crossover(Index, Slot == 0, hz(), (Slope)slope.SelectedIndex, enabled());
            slope.SelectionChanged += (_, _) => Preview();
        }
        else if (Kind == typeof(Compressor))
        {
            var s = saved as Compressor;
            var enabled = Toggle("Enable compressor", s?.Enabled ?? false);
            var threshold = Number("Threshold (dBFS)", s?.Threshold ?? -20);
            var ratio = Number("Ratio (x:1)", s?.Ratio ?? 2);
            var attack = Number("Attack (ms)", s?.Attack ?? 10);
            var release = Number("Release (ms)", s?.Release ?? 100);
            read = () => new Compressor(Index, threshold(), ratio(), attack(), release(), enabled());
        }
        else
        {
            var s = saved as Fir;
            var enabled = Toggle("Enable FIR", s?.Enabled ?? false);
            var box = new TextBox
            {
                Height = 110, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                Text = s == null ? "1 0 0 0 0 0" : string.Join(" ", s.Taps.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))
            };
            form.Children.Add(Label("96 kHz coefficients · 6–2,048 taps per output · 4,096 total\nPaste decimal values separated by whitespace or commas."));
            form.Children.Add(box);
            var load = new Button { Content = "Load coefficient file…" };
            form.Children.Add(load);
            load.Click += async (_, _) => await Import(box);
            read = () => new Fir(Index, Fir.Parse(box.Text ?? ""), enabled());
            box.TextChanged += (_, _) => Preview();
        }
        Preview();
    }

    private async Task Import(TextBox box)
    {
        var host = TopLevel.GetTopLevel(this);
        if (host == null) return;
        try
        {
            var files = await host.StorageProvider.OpenFilePickerAsync(new() { Title = "Load FIR text coefficients" });
            if (files.Count == 0) return;
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream);
            var buffer = new char[131073];
            int count = await reader.ReadBlockAsync(buffer);
            if (count == buffer.Length) throw new ArgumentException("Coefficient file exceeds 128 KiB of text.");
            var text = new string(buffer, 0, count);
            _ = Fir.Parse(text);
            box.Text = text;
            result.Text = "";
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Warn(e.Message);
        }
    }

    private void Preview()
    {
        if (read == null || !plot.IsVisible) return;
        try
        {
            var setting = read();
            _ = setting.Commands();
            plot.Show(setting);
        }
        catch (ArgumentException) { plot.Show(null); }
    }

    private void Send()
    {
        if (sample == null || read == null || sending) return;
        try
        {
            if (!sample.Controls.SubmitDsp(sample.Status.Preset, read()))
            {
                Warn("Device busy or no longer connected.");
                return;
            }
            sending = true;
            edit.IsEnabled = false;
            result.Foreground = Soft;
            result.Text = "Sending…";
            progress.Start();
        }
        catch (ArgumentException e) { Warn(e.Message); }
    }

    private void Warn(string text)
    {
        result.Text = text;
        result.Foreground = Brush.Parse("#FFB686");
    }

    private Func<float> Number(string label, float initial)
    {
        var field = new TextBox { Text = initial.ToString(CultureInfo.InvariantCulture), Width = 118 };
        var row = new DockPanel();
        DockPanel.SetDock(field, Dock.Right);
        row.Children.Add(field);
        row.Children.Add(Label(label));
        form.Children.Add(row);
        field.TextChanged += (_, _) => Preview();
        return () => float.TryParse(field.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
            out var value) && float.IsFinite(value) ? value : throw new ArgumentException($"Enter a number for {label}.");
    }

    private Func<bool> Toggle(string label, bool initial)
    {
        var check = new CheckBox { Content = label, IsChecked = initial };
        form.Children.Add(check);
        check.IsCheckedChanged += (_, _) => Preview();
        return () => check.IsChecked == true;
    }

    private static ComboBox Select(string[] choices, int index) => new()
    {
        ItemsSource = choices, SelectedIndex = index, MinWidth = 130, Margin = new Thickness(0, 0, 10, 6)
    };

    private static TextBlock Label(string text, int size = 14) => new()
    {
        Text = text, FontSize = size, Foreground = size > 16 ? Brushes.White : Soft,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
    };
}
