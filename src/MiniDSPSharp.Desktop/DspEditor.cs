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

public sealed partial class DspEditor : UserControl
{
    private static readonly IBrush Success = Brush.Parse("#16684F");
    private static readonly IBrush Soft = Brush.Parse("#413651");
    private DspProfile Profile { get; set; } = DspProfile.Two;
    private string[] Outputs = [], Inputs = [];
    private static readonly Type[] Types = [typeof(Gain), typeof(Mute), typeof(Route), typeof(Delay),
        typeof(Polarity), typeof(Peq), typeof(Crossover), typeof(Compressor), typeof(Fir)];

    private static readonly string[] Blocks = ["Channel gain", "Channel mute", "Routing", "Delay", "Polarity",
        "Parametric EQ", "Crossover", "Compressor", "FIR filter"];
    private readonly ComboBox block = Select([], -1);
    private readonly ComboBox channel = Select([], -1), slot = Select([], -1);
    private readonly TextBlock heading = Label("", 16);
    private readonly TextBlock note = Label("");
    private readonly TextBlock result = Label("");
    private readonly TextBlock levels = Label("");
    private readonly StackPanel form = new() { Spacing = 8 };
    private readonly Grid edit = new() { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 7 };
    private readonly Button apply = new() { Content = "Apply settings", Background = Brush.Parse("#341651"), Foreground = Brushes.White,
        FontWeight = FontWeight.SemiBold, Padding = new Thickness(20, 10) };
    private readonly ResponsePlot plot = new();
    private readonly DispatcherTimer progress = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private DeviceSnapshot? sample;
    internal bool CanSwitchDemo => !Offline && !fileBusy && !sending && !downloading;
    private Func<DspSetting>? read;
    private bool changing, sending, downloading;
    private readonly TextBlock source = Label("");
    private readonly Button download = new() { Content = "Refresh" };
    private readonly Button xml = new() { Content = "Open preset XML…" };
    private readonly Button savedPreview = new() { Name = "SavedPreview", IsVisible = false };
    private string? previewLink, previewName;
    private int revision;
    private bool unavailable;
    private readonly PluginPresetStore pluginStore = new();
    private DspConfiguration? imported;
    private readonly CheckBox hideDigital = new() { Content = "Hide digital channels", IsChecked = true };
    internal event Action<bool>? DigitalVisibilityChanged;
    private bool AnalogueOnly => Profile.IsTen && hideDigital.IsChecked == true;
    private bool Combined => Kind == typeof(Gain) || Kind == typeof(Mute) || Kind == typeof(Peq);
    // Combined lists omit inputs 9 and 10 in the analogue view. DSP outputs still start at index 10.
    private int Index => channel.SelectedIndex >= Inputs.Length && Combined
        ? channel.SelectedIndex + Profile.Inputs - Inputs.Length : channel.SelectedIndex;
    private int Slot => Math.Max(0, slot.SelectedIndex);
    private Type Kind => Types[block.SelectedIndex];

    private MixerView inputs = null!, outputs = null!;
    private readonly Grid surface = new() { Background = Brush.Parse("#EAEAEC") };
    private readonly StackPanel detail = new() { Spacing = 8, Margin = new Thickness(16, 10) };
    private readonly Button[] pages = [new() { Content = "Inputs & Routing" }, new() { Content = "Outputs" },
        new() { Content = "Signal processing" }, new() { Content = "Routing" }];
    private readonly Grid bands = new();
    private float? proposedGain;
    private int page;

    public DspEditor()
    {
        var tools = new WrapPanel();
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        foreach (int i in new[] { 0, 3, 1, 2 })
        {
            int p = i;
            pages[i].Click += (_, _) => Navigate(p);
            pages[i].FontWeight = FontWeight.SemiBold;
            pages[i].MinWidth = 130;
            tabs.Children.Add(pages[i]);
        }
        tools.Children.Add(tabs);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        download.Background = xml.Background = Brush.Parse("#F2F2F4");
        actions.Children.Add(download);
        actions.Children.Add(xml);
        SetupPresets(actions);
        tools.Children.Add(actions);
        edit.Children.Add(tools);

        var selectors = new DockPanel();
        selectors.Children.Add(block);
        selectors.Children.Add(channel);
        selectors.Children.Add(slot);
        heading.HorizontalAlignment = HorizontalAlignment.Right;
        selectors.Children.Add(heading);
        detail.Children.Add(selectors);
        detail.Children.Add(plot);
        detail.Children.Add(bands);
        detail.Children.Add(form);
        var footer = new DockPanel();
        DockPanel.SetDock(apply, Dock.Right);
        footer.Children.Add(apply);
        EnableLiveEdits(footer);
        footer.Children.Add(note);
        detail.Children.Add(footer);
        Grid.SetRow(surface, 2);
        edit.Children.Add(surface);
        source.Name = "SettingsSource";
        var status = new DockPanel { Margin = new Thickness(4, 0) };
        DockPanel.SetDock(hideDigital, Dock.Right);
        status.Children.Add(hideDigital);
        ToolTip.SetTip(hideDigital, "Show only analogue channels 1–8. Digital routes and settings remain active.");
        hideDigital.IsCheckedChanged += (_, _) =>
        {
            int index = Index, band = Slot;
            UpdateVisibility();
            // Leave visible drafts intact. Exit a hidden channel instead of redirecting its edit.
            bool hidden = AnalogueOnly && (index % 10 >= 8 || (Kind == typeof(Route) && band >= 8));
            if (hidden)
            {
                proposedGain = null;
                Navigate(Kind == typeof(Route) ? 3 : Combined && index < Profile.Inputs ? 0 : 1);
            }
            Configure(hidden ? 0 : index, hidden ? 0 : band, keepDraft: !hidden);
        };
        DockPanel.SetDock(savedPreview, Dock.Right);
        status.Children.Add(savedPreview);
        status.Children.Add(source);
        Grid.SetRow(status, 1);
        edit.Children.Add(status);
        var panel = new Grid { RowDefinitions = new("*,Auto") };
        panel.Children.Add(edit);
        Grid.SetRow(result, 1);
        panel.Children.Add(result);
        result.IsVisible = false;
        result.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBlock.TextProperty) result.IsVisible = !string.IsNullOrEmpty(result.Text);
        };
        Content = panel;
        edit.IsVisible = false;
        SelectProfile(DspProfile.Two);
        block.SelectionChanged += (_, _) => Configure();
        channel.SelectionChanged += (_, _) => LoadSetting();
        slot.SelectionChanged += (_, _) => LoadSetting();
        apply.Click += async (_, _) =>
        {
            if (read != null && page == 2) await FileAction(() => Commit(read()));
        };
        download.Click += (_, _) => Download();
        xml.Click += async (_, _) => await OpenXml();
        savedPreview.Click += async (_, _) => await OpenXml(previewLink);
        progress.Tick += (_, _) =>
        {
            if (downloading && sample != null) source.Text = $"Reading preset {sample.Status.Preset + 1}…  {sample.Controls.Progress}%";
            else if (sample != null) result.Text = $"Sending to {sample.Device.Model}…  {sample.Controls.Progress}%";
        };
    }

    private void SelectProfile(DspProfile profile)
    {
        if (Profile == profile && inputs != null) return;
        Profile = profile;
        plot.Profile = profile;
        changing = true;
        hideDigital.IsVisible = profile.IsTen;
        block.ItemsSource = profile.IsTen ? Blocks[..7] : Blocks;
        block.SelectedIndex = 0;
        channel.SelectedIndex = -1;
        proposedGain = null;
        read = null;
        pages[0].Content = profile.IsTen ? "Inputs" : "Inputs & Routing";
        pages[3].IsVisible = profile.IsTen;
        surface.Children.Clear();
        inputs = new(profile, false, OpenBlock);
        outputs = new(profile, true, OpenBlock);
        UpdateVisibility();
        surface.Children.Add(inputs);
        if (inputs.RoutingPage != null) surface.Children.Add(inputs.RoutingPage);
        surface.Children.Add(outputs);
        surface.Children.Add(detail);
        InitializeBands();
        Navigate(0);
        changing = false;
        Configure();
    }

    private void UpdateVisibility()
    {
        Inputs = Enumerable.Range(0, AnalogueOnly ? 8 : Profile.Inputs)
            .Select(i => MixerView.ChannelLabel(Profile, false, i)).ToArray();
        Outputs = Enumerable.Range(0, AnalogueOnly ? 8 : Profile.Outputs)
            .Select(i => MixerView.ChannelLabel(Profile, true, i)).ToArray();
        inputs.SetAnalogueOnly(AnalogueOnly);
        outputs.SetAnalogueOnly(AnalogueOnly);
        DigitalVisibilityChanged?.Invoke(AnalogueOnly);
    }

    private void Download()
    {
        if (sample == null || !sample.Controls.Download(sample.Status.Preset, pluginStore)) return;
        liveEdits.IsChecked = false;
        revision++;
        downloading = true;
        edit.IsEnabled = false;
        source.Foreground = Soft;
        source.Text = $"Reading Config {sample.Status.Preset + 1}…";
        progress.Start();
    }

    private void Navigate(int index)
    {
        page = index;
        inputs.IsVisible = page == 0;
        outputs.IsVisible = page == 1;
        detail.IsVisible = page == 2;
        if (inputs.RoutingPage != null) inputs.RoutingPage.IsVisible = page == 3;
        for (int i = 0; i < pages.Length; i++)
            pages[i].Background = Brush.Parse(page == i ? "#FAFAFB" : "#BDBDC2");
        if (sample != null && page != 2)
        {
            RefreshMixer();
            LoadSetting();
        }
    }

    private void OpenBlock(Type type, int index, int band, float? draft)
    {
        if (sample == null || sample.Controls.IsBusy) return;
        changing = true;
        block.SelectedIndex = Array.IndexOf(Types, type);
        changing = false;
        proposedGain = draft;
        Configure(index, band);
        Navigate(2);
    }

    private DspSetting? FindSetting(Type type, int channelIndex, int band)
    {
        if (imported != null) return imported.Find(type, channelIndex, band);
        if (working != null) return working.Find(type, channelIndex, band);
        if (sample == null) return null;
        return sample.Controls.Configuration?.Find(type, channelIndex, band)
            ?? sample.Controls.LastSetting(sample.Status.Preset, type, channelIndex, band)
            ?? sample.Controls.PluginConfiguration?.Find(type, channelIndex, band);
    }

    private void RefreshMixer()
    {
        inputs.Refresh(FindSetting);
        outputs.Refresh(FindSetting);
    }

    public void Update(DeviceSnapshot next)
    {
        bool changed = sample?.Controls != next.Controls || sample.Status.Preset != next.Status.Preset;
        sample = next;
        if (Offline) return;
        edit.IsVisible = next.Device.CanEditDsp;
        if (changed)
        {
            result.Text = "";
            revision++;
            unavailable = false;
            previewLink = null;
            pendingBaseline = null;
            liveEdits.IsChecked = false;
            working = next.IsDemo ? next.Controls.Configuration?.Copy(null) : null;
            bool interrupted = sending;
            imported = null;
            xml.Content = "Open preset XML…";
            downloading = false;
            if (edit.IsVisible) SelectProfile(next.Device.Profile);
            ShowSource();
            progress.Stop();
            sending = false;
            if (edit.IsVisible) Configure();
            else result.Text = next.Device.Is10x10Hd
                ? "10x10 HD detected. USB is read-only pending hardware verification. Use the 10x10 HD demo to edit offline."
                : "Signal processing is unavailable for this device.";
            if (!next.IsDemo && next.Device.Is2x4Hd) Download();
            else if (next.IsDemo && Persist) _ = FileAction(LoadLocal);
            if (interrupted) Warn("Device or preset changed. Check the previous device before retrying.");
        }
        else if (downloading && !next.Controls.IsBusy)
        {
            downloading = false;
            progress.Stop();
            if (next.Controls.Error != null)
            {
                unavailable = true;
                if (next.Controls.PreviewDeviceKey is { } key)
                {
                    var link = Path.Combine(AppContext.BaseDirectory, "Previews", $"2x4HD-{key}-Config{next.Status.Preset + 1}.txt");
                    previewLink = File.Exists(link) ? link : null;
                }
                ShowSource();
                if (imported == null && next.Controls.Configuration == null) LoadSetting();
                if (imported != null || next.Controls.Configuration != null)
                    Warn("Could not refresh from USB. The previous view is still displayed.");
            }
            else
            {
                unavailable = false;
                previewLink = null;
                imported = null;
                xml.Content = "Open preset XML…";
                ShowSource();
                LoadSetting();
            }
            if (!next.IsDemo && next.Controls.Serial != null) _ = FileAction(LoadLocal);
            else if (next.IsDemo && next.Controls.Configuration != null)
            {
                working = next.Controls.Configuration.Copy(null);
                ShowSource();
                LoadSetting();
            }
        }
        else if (sending && !next.Controls.IsBusy)
        {
            progress.Stop();
            sending = false;
            var baseline = pendingBaseline;
            pendingBaseline = null;
            if (next.Controls.Error != null)
            {
                liveEdits.IsChecked = false;
                Warn(next.Controls.Error + " Local copy retained. Check device settings.");
            }
            else
            {
                ShowSource();
                result.Foreground = Success;
                result.Text = next.IsDemo ? "Applied to the simulated preset." : "Device acknowledged the commands.";
                note.Text = StoredNote();
                if (baseline.HasValue && working?.PluginTimestamp != baseline) _ = FileAction(() => SaveBaseline(baseline.Value));
            }
        }
        edit.IsEnabled = !fileBusy && !sending && !downloading && !next.Controls.IsBusy;
        inputs.UpdateLevels(next.Levels);
        outputs.UpdateLevels(next.Levels);
        if (Kind == typeof(Compressor) && Index >= 0 && Index < next.Compression.Length)
            levels.Text = $"Compressor meter   {next.Compression[Index]:F1} dB";
    }

    private void ShowSource()
    {
        UpdateActions();
        RefreshMixer();
        source.Foreground = Soft;
        var config = sample?.Controls.Configuration;
        savedPreview.IsVisible = !Offline && previewLink != null && imported == null && config == null;
        savedPreview.Content = $"Preview Config {sample!.Status.Preset + 1} XML";
        if (imported != null)
        {
            source.Foreground = Brush.Parse("#734409");
            source.Text = $"XML preview only   ·   {previewName}   ·   {imported.Count} blocks   ·   Unverified against device";
        }
        else if (working != null)
        {
            string mode = Offline ? $"Offline   ·   {Profile.Name} at {Profile.SampleRate / 1000} kHz"
                : sample.IsDemo ? "Demo" : "Local preset";
            string state = Offline ? "Device controls disabled" : sample.IsDemo ? "Simulated device" :
                StampMatches ? "Timestamp matched at load · USB values unverified" : "Timestamp mismatch or unknown · Check before sending";
            source.Foreground = !Offline && !StampMatches ? Brush.Parse("#924315") : Soft;
            source.Text = $"{mode}   ·   {Device}   ·   Config {Config+1}   ·   {working.Count} blocks   ·   {state}";
        }
        else if (sample.IsDemo)
            source.Text = "Demo mode   ·   Simulated preset and session edits";
        else if (sample.Controls.PluginConfiguration is { } local)
        {
            source.Foreground = Success;
            source.Text = $"Local miniDSP plug-in   ·   Config {sample.Status.Preset + 1}   ·   Serial and timestamp matched at load" +
                $"   ·   {local.Count} saved blocks   ·   Session edits unverified";
        }
        else if (config == null)
        {
            source.Text = unavailable
                ? "Master controls and meters live   ·   DSP settings unavailable via USB   ·   No matching local preset   ·   Dashes mean unknown"
                : "Checking USB preset…";
            if (unavailable) source.Foreground = Brush.Parse("#82431D");
        }
        else
            source.Text = $"USB snapshot   ·   {config.Count} editable blocks   ·   {config.RawCount} coefficient sets" +
                (config.Count < Profile.Blocks ? "   ·   Partial" : "") + "   ·   Session edits unverified";
    }

    private async Task OpenXml(string? link = null)
    {
        if (imported != null)
        {
            imported = null;
            previewName = null;
            xml.Content = "Open preset XML…";
            ShowSource();
            LoadSetting();
            return;
        }
        var host = TopLevel.GetTopLevel(this);
        if (host == null || sample == null) return;
        int request = ++revision;
        try
        {
            DspConfiguration config;
            string name;
            if (link == null)
            {
                var files = await host.StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = Profile.IsTen ? "Open a Dan's miniDSP 10x10 HD preset" : "Open a 2x4 HD preset",
                    FileTypeFilter = [new("miniDSP XML") { Patterns = ["*.xml"] }]
                });
                if (files.Count == 0 || request != revision) return;
                name = files[0].Name;
                await using var stream = await files[0].OpenReadAsync();
                config = await Task.Run(() => DspConfiguration.FromXml(stream));
            }
            else
            {
                var path = (await File.ReadAllTextAsync(link)).Trim();
                if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//") ||
                    !string.Equals(Path.GetExtension(path), ".xml", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
                name = Path.GetFileName(path);
                config = await Task.Run(() =>
                {
                    using var stream = File.OpenRead(path);
                    return DspConfiguration.FromXml(stream);
                });
            }
            if (request != revision) return;
            if (config.Profile != Profile)
            {
                Warn("This preset belongs to a different device profile.");
                return;
            }
            imported = config;
            previewName = name;
            xml.Content = "Close XML preview";
            ShowSource();
            LoadSetting();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or FormatException or
            OverflowException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            if (request == revision) Warn(Profile.IsTen
                ? "Open a 10x10 HD XML exported by Dan's miniDSP. Official plug-in files are not supported yet."
                : "Could not open the saved 2x4 HD preset. Check the path and XML format.");
        }
    }

    private void Configure(int? target = null, int band = 0, bool keepDraft = false)
    {
        if (changing || sample == null || block.SelectedIndex < 0) return;
        changing = true;
        string? prior = channel.SelectedItem as string;
        string[] names = Kind == typeof(Route) ? Inputs :
            Combined ? [.. Inputs, .. Outputs] : Outputs;
        if (Combined && target >= Profile.Inputs) target -= Profile.Inputs - Inputs.Length;
        channel.ItemsSource = names;
        channel.SelectedIndex = target ?? Math.Max(0, Array.IndexOf(names, prior));
        string[] slots = Kind == typeof(Route) ? Outputs :
            Kind == typeof(Peq) ? Enumerable.Range(1, Profile.Bands).Select(i => $"Band {i}").ToArray() :
            Kind == typeof(Crossover) ? ["High-pass", "Low-pass"] : [];
        slot.ItemsSource = slots;
        slot.IsVisible = slots.Length > 0 && Kind != typeof(Peq);
        slot.SelectedIndex = slots.Length > 0 ? band : -1;
        changing = false;
        if (!keepDraft) LoadSetting();
    }

    private string StoredNote() => sample!.IsDemo ? "Stored in this demo preset." :
        $"{Profile.SampleRate / 1000} kHz profile · Last edit in this session, unverified.";

    private void LoadSetting(bool replacement = false)
    {
        if (changing || sample == null || Index < 0 || block.SelectedIndex < 0) return;
        form.Children.Clear();
        result.Text = "";
        var config = imported ?? working ?? sample.Controls.Configuration;
        var loaded = config?.Find(Kind, Index, Slot);
        var saved = FindSetting(Kind, Index, Slot);
        heading.Text = Kind == typeof(Peq) ? $"PARAMETRIC EQUALIZER   /   {channel.SelectedItem}".ToUpperInvariant()
            : $"{block.SelectedItem}   /   {channel.SelectedItem}";
        bands.IsVisible = Kind == typeof(Peq);
        if (bands.IsVisible) SelectBand();
        coefficients = null;
        apply.IsVisible = imported == null && working != null;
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
            saved != null && ReferenceEquals(saved, sample.Controls.PluginConfiguration?.Find(Kind, Index, Slot))
                ? "Local plug-in setting. Apply sends this block to USB." :
            saved != null ? StoredNote() : imported != null ? "Missing from XML. Starting values only." : sample.IsDemo ? "Demo preset defaults" :
            "Not downloaded · Starting values only. Apply writes this block to USB.";
        if (imported != null) note.Text = "Preview only. Import into the local slot to edit.";
        else if (Offline) note.Text = "Offline · Save updates only this local slot.";
        else if (working != null) note.Text = "Apply saves locally and sends this block only.";
        else note.Text = "Import a complete XML or choose Edit offline to create a preset.";
        if (liveEdits.IsChecked == true) note.Text = "Live edits on · Enter, slider release and switches send this block immediately.";
        apply.Content = Offline ? "Save locally" : sample.IsDemo ? "Apply to demo" : "Apply to USB device";
        plot.IsVisible = Kind == typeof(Peq) || Kind == typeof(Crossover) || Kind == typeof(Fir);
        read = null;
        if (Kind == typeof(Gain))
        {
            var gain = Number("Channel gain (dB)   −72 to +12", proposedGain ?? (saved as Gain)?.Db ?? 0);
            if (proposedGain != null && !Offline && working != null && imported == null) note.Text = "Gain preview · Apply to send this value.";
            proposedGain = null;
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
            var enabled = Toggle("Route input to output", s?.Enabled ?? (Profile.IsTen ? Index == Slot : Index == Slot % 2));
            Func<float> gain = Profile.IsTen ? () => 0 : Number("Mix gain (dB)   -72 to +12", s?.Db ?? 0);
            if (Profile.IsTen) form.Children.Add(Label("Routes switch on or off. Adjust gain on the input or output channel."));
            read = () => new Route(Index, Slot, gain(), enabled());
        }
        else if (Kind == typeof(Delay))
        {
            var limit = Profile.IsTen ? (Index < 8 ? 15 : 8) : 80;
            var delay = Number($"Output delay (ms)   0 to {limit}", (float)((saved as Delay)?.Ms ?? 0));
            form.Children.Add(Label($"Rounded to the nearest sample at {Profile.SampleRate / 1000} kHz."));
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
            BuildEqualizer(saved as Peq);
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
            slope.SelectionChanged += async (_, _) => { Preview(); await LiveEdit(); };
        }
        else if (Kind == typeof(Compressor))
        {
            var s = saved as Compressor;
            var enabled = Toggle("Enable compressor", s?.Enabled ?? false);
            form.Children.Add(levels);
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
            _ = Profile.Commands(setting);
            if (setting is Peq eq) PreviewEqualizer(eq);
            else plot.Show(setting);
        }
        catch (ArgumentException) { plot.Show(null); if (coefficients != null) coefficients.Text = ""; }
    }

    private void Warn(string text)
    {
        result.Text = text;
        result.Foreground = Brush.Parse("#9E2D17");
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
        check.Click += async (_, _) => await LiveEdit();
        return () => check.IsChecked == true;
    }

    private static ComboBox Select(string[] choices, int index) => new()
    {
        ItemsSource = choices, SelectedIndex = index, MinWidth = 130, Margin = new Thickness(0, 0, 10, 6)
    };

    private static TextBlock Label(string text, int size = 14) => new()
    {
        Text = text, FontSize = size, Foreground = Soft,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
    };
}
