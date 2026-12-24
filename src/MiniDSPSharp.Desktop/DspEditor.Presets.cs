using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MiniDSPSharp.Core;

namespace MiniDSPSharp.Desktop;

public sealed partial class DspEditor
{
    public PresetStore LocalPresets { get; set; } = new();
    private readonly Button offline = new() { Content = "Edit offline" };
    private readonly Button export = new() { Content = "Export XML" };
    private readonly Button adopt = new() { Content = "Import into slot", IsVisible = false };
    private const string UploadLabel = "Upload to Device";
    private readonly Button sync = new() { Content = UploadLabel, Background = Brush.Parse("#392154"), Foreground = Brushes.White };
    private DspConfiguration? working;
    private string? offlineDevice;
    private byte offlineSlot;
    private bool fileBusy;
    private uint? pendingBaseline;
    private bool Offline => offlineDevice != null;
    private string? Device => offlineDevice ?? (sample!.IsDemo ? PresetStore.DeviceKey(sample.Device.Profile, "Demo") : sample.Controls.Serial);
    private byte Config => Offline ? offlineSlot : sample!.Status.Preset;
    private bool StampMatches => sample!.IsDemo || (working?.PluginTimestamp is > 0 and < uint.MaxValue &&
        working.PluginTimestamp == sample.Controls.DeviceTimestamp);
    internal bool PersistDemo { get; set; } = Application.Current?.ApplicationLifetime != null;
    private bool Persist => Offline || !sample!.IsDemo || PersistDemo;
    public event Action<bool>? OfflineChanged;

    private readonly Avalonia.Controls.Primitives.ToggleButton liveEdits = new()
    {
        Content = "Live edits", Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center
    };

    private Task LiveEdit() => liveEdits.IsChecked == true && read != null && page == 2 &&
        !Offline && working != null && imported == null && !sending && !downloading
            ? FileAction(() => Commit(read())) : Task.CompletedTask;

    private void EnableLiveEdits(DockPanel footer)
    {
        DockPanel.SetDock(liveEdits, Dock.Right);
        footer.Children.Add(liveEdits);
        ToolTip.SetTip(liveEdits, "Send changes on Enter, PEQ slider release, checkbox and filter selection.");
        liveEdits.IsCheckedChanged += (_, _) =>
        {
            if (liveEdits.IsChecked == true)
                note.Text = "Live edits on · Enter, slider release and switches send this block immediately.";
            else if (working != null) note.Text = "Apply saves locally and sends this block only.";
        };
        form.AddHandler(KeyDownEvent, async (_, args) =>
        {
            if (args.Key == Avalonia.Input.Key.Enter && args.Source is TextBox { AcceptsReturn: false } &&
                liveEdits.IsChecked == true)
            {
                args.Handled = true;
                await LiveEdit();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void SetupPresets(StackPanel actions)
    {
        actions.Children.Add(adopt);
        actions.Children.Add(export);
        actions.Children.Add(offline);
        actions.Children.Add(sync);
        offline.Click += async (_, _) => await FileAction(ChangeMode);
        export.Click += async (_, _) => await FileAction(ExportXml);
        adopt.Click += async (_, _) => await FileAction(AdoptXml);
        sync.Click += async (_, _) => await FileAction(() => Commit(null));
    }

    private async Task FileAction(Func<Task> action)
    {
        if (fileBusy || sample == null || sending || downloading) return;
        fileBusy = true;
        edit.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            ArgumentException or FormatException or OverflowException or System.Xml.XmlException or NotSupportedException)
        {
            Warn(ex.Message);
        }
        finally
        {
            fileBusy = false;
            edit.IsEnabled = Offline || (!sending && !downloading && !sample.Controls.IsBusy);
        }
    }

    private void UpdateActions()
    {
        liveEdits.IsVisible = !Offline && working != null && imported == null;
        if (!liveEdits.IsVisible) liveEdits.IsChecked = false;
        download.IsVisible = !Offline;
        offline.Content = Offline ? "Return online" : "Edit offline";
        adopt.IsVisible = imported != null;
        sync.IsVisible = !Offline && imported == null;
        sync.Content = sample!.IsDemo ? "Sync to demo" : UploadLabel;
        sync.IsEnabled = working?.Count == Profile.Blocks;
        export.IsEnabled = (imported ?? working)?.Count == Profile.Blocks;
        xml.Content = imported != null ? "Close XML preview" : "Open XML";
    }

    private async Task<bool> Confirm(string title, string message, string action, Control? options = null)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return false;
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        var dialog = new Window { Title = title, Width = 460, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false, Content = panel };
        panel.Children.Add(Label(message));
        if (options != null) panel.Children.Add(options);
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var ok = new Button { Content = action };
        cancel.Click += (_, _) => dialog.Close(false);
        ok.Click += (_, _) => dialog.Close(true);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10, Children = { cancel, ok } });
        return await dialog.ShowDialog<bool>(owner);
    }

    private async Task ChangeMode()
    {
        if (Offline)
        {
            liveEdits.IsChecked = false;
            offlineDevice = null;
            OfflineChanged?.Invoke(false);
            var current = sample!;
            sample = null;
            Update(current);
            // FileAction already owns the busy flag, so Update cannot start its usual local load.
            if (current.IsDemo && Persist) await LoadLocal();
            return;
        }
        int request = revision;
        var devices = (await Task.Run(LocalPresets.Devices))
            .Prepend("Demo").Prepend(PresetStore.DeviceKey(DspProfile.Ten, "Demo"))
            .Prepend(Device ?? "Demo").Distinct().ToArray();
        var device = Select(devices, 0);
        var slots = Select(["Config 1","Config 2","Config 3","Config 4"], Config);
        if (!await Confirm("Edit offline", "Choose a local copy. Empty slots start with muted outputs. Device controls will be disabled.",
            "Edit offline", new StackPanel { Orientation = Orientation.Horizontal, Children = { device, slots } }) || request != revision) return;
        string id = devices[device.SelectedIndex];
        byte slotId = (byte)slots.SelectedIndex;
        var local = await Task.Run(() => LocalPresets.Load(id, slotId));
        if (request != revision) return;
        var profile = PresetStore.ProfileFor(id);
        working = local ?? (id == Device && slotId == Config ? working : null) ?? DspConfiguration.NewPreset(profile);
        liveEdits.IsChecked = false;
        offlineDevice = id;
        offlineSlot = slotId;
        imported = null;
        SelectProfile(profile);
        OfflineChanged?.Invoke(true);
        revision++;
        ShowSource();
        LoadSetting();
    }

    private async Task LoadLocal()
    {
        if (Device is not { } id) return;
        int request = revision;
        var slotId = Config;
        var seed = sample!.Controls.PluginConfiguration ?? sample.Controls.Configuration;
        var config = await Task.Run(() =>
        {
            var saved = LocalPresets.Load(id, slotId);
            if (saved != null) return saved;
            if (seed == null || seed.Profile != PresetStore.ProfileFor(id) || seed.Count != seed.Profile.Blocks) return null;
            var initial = seed.Copy(seed.PluginTimestamp);
            LocalPresets.Save(id, slotId, initial);
            return initial;
        });
        if (request != revision) return;
        working = config;
        ShowSource();
        LoadSetting();
    }

    private async Task ExportXml()
    {
        if (TopLevel.GetTopLevel(this) is not { } host || (imported ?? working) is not { } config) return;
        using var buffer = new MemoryStream();
        await Task.Run(() => config.WriteXml(buffer));
        var file = await host.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = config.Profile.IsTen ? "Export miniDSPSharp 10x10 HD XML (app only)" : "Export miniDSP 2x4 HD XML",
            SuggestedFileName = config.Profile.IsTen ? $"10x10HD-Config{Config+1}.xml" : $"Config{Config+1}.xml",
            DefaultExtension = "xml", FileTypeChoices = [new("miniDSP XML") { Patterns = ["*.xml"] }]
        });
        if (file == null) return;
        await using var stream = await file.OpenWriteAsync();
        if (stream.CanSeek) stream.SetLength(0);
        buffer.Position = 0;
        await buffer.CopyToAsync(stream);
        result.Foreground = Success;
        result.Text = $"Exported {file.Name}";
    }

    private async Task AdoptXml()
    {
        if (imported == null || Device is not { } id) return;
        if (imported.Profile != Profile) throw new InvalidDataException("Select a matching device profile first.");
        imported.ValidatePreset();
        int request = revision;
        byte slotId = Config;
        if (!await Confirm("Import preset", $"Replace the local copy for {id}, Config {slotId+1} with {previewName}? The previous file is backed up. No device settings will change.", "Import") ||
            request != revision || imported == null) return;
        var copy = imported.Copy(null);
        await Task.Run(() => LocalPresets.Save(id, slotId, copy));
        if (request != revision) return;
        working = copy;
        imported = null;
        ShowSource();
        LoadSetting();
    }

    private async Task SaveBaseline(uint stamp)
    {
        if (Device is not { } id || working == null) return;
        int request = revision;
        byte slotId = Config;
        var saved = working.Copy(stamp);
        await Task.Run(() => LocalPresets.Save(id, slotId, saved));
        if (request != revision) return;
        working = saved;
        ShowSource();
    }

    private async Task Commit(DspSetting? block)
    {
        var target = sample!;
        var slotId = Config;
        int request = revision;
        if (Device is not { } id || working == null)
            throw new ArgumentException("Choose a local preset with Edit offline or import a complete XML first.");
        if (working.Profile != Profile || (!Offline && (!target.Device.CanEditDsp || target.Device.Profile != Profile)))
            throw new InvalidDataException("This preset cannot be sent to the selected device.");
        var copy = working.Copy(working.PluginTimestamp, block);
        copy.ValidatePreset();
        uint? stamp = target.Controls.DeviceTimestamp;
        if (!Offline)
        {
            if (!target.IsDemo && stamp is null or 0 or uint.MaxValue)
                throw new ArgumentException("Device timestamp unavailable. Refresh or edit offline.");
            if (!target.IsDemo && block == null && !target.Status.Muted)
                throw new ArgumentException("Mute the master before uploading. Leave it muted until you check the settings.");
            if (block == null || !StampMatches)
            {
                var warning = StampMatches ? "" : "Timestamp mismatch or unknown origin. The device may contain different settings.\n\n";
                var scope = block == null ? $"all {Profile.Blocks} supported blocks" : "the selected block";
                if (!await Confirm("Confirm write", $"{warning}Send {scope} to {id}, Config {slotId+1}? " +
                    "This overwrites device settings. Local backups cannot recover unknown hardware values.",
                    block == null ? (target.IsDemo ? "Synchronize" : UploadLabel) : "Apply block") || request != revision) return;
            }
        }
        if (Persist) await Task.Run(() => LocalPresets.Save(id, slotId, copy));
        if (request != revision) return;
        working = copy;
        ShowSource();
        if (Offline)
        {
            result.Foreground = Success;
            result.Text = $"Saved locally to {id}, Config {slotId+1}.";
            return;
        }
        if (block == null && !target.IsDemo) pendingBaseline = stamp;
        bool queued = block == null ? target.Controls.Synchronize(slotId, copy, stamp) :
            target.Controls.SubmitDsp(slotId, block, stamp);
        if (!queued)
        {
            pendingBaseline = null;
            throw new ArgumentException("Saved locally. Device busy or disconnected. No commands queued.");
        }
        revision++;
        sending = true;
        result.Foreground = Soft;
        result.Text = "Sending…";
        progress.Start();
    }
}
