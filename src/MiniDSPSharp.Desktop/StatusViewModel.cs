using System.ComponentModel;
using MiniDSPSharp.Core;

namespace MiniDSPSharp.Desktop;

public sealed class StatusViewModel : INotifyPropertyChanged
{
    private DeviceSnapshot? current;
    public event Action<DeviceSnapshot>? Sampled;
    public DeviceSnapshot? Snapshot => current;
    public event PropertyChangedEventHandler? PropertyChanged;
    public Meter[] Meters { get; } = [new("Input 1"), new("Input 2"), new("Output 1"),
        new("Output 2"), new("Output 3"), new("Output 4")];

    public string Model => current?.Device.Model ?? "Searching for miniDSP…";
    public string Mode => current == null ? "Scanning" : current.IsDemo ? "Demo mode" : "USB live";
    public string Firmware => current is { Device: var d }
        ? $"Firmware {d.Hardware.FirmwareMajor}.{d.Hardware.FirmwareMinor}   ·   DSP {d.DspVersion}" : "";
    private double draft = -39.5;
    private bool waiting;
    public bool CanEdit => current?.Device.CanControl == true && !waiting;
    public bool Supported => current?.Device.CanControl == true;
    public string Message => waiting ? "Waiting for device confirmation…" :
        current?.Message ?? "Checking USB interfaces…";
    public string Volume => current == null ? "—" : $"{current.Status.VolumeDb:F1} dB";
    public string Mute => current?.Status.Muted == true ? "Unmute" : "Mute";
    public bool Muted => current?.Status.Muted == true;
    public string Summary => current == null ? "" :
        $"Preset {current.Status.Preset + 1}   ·   Source {current.Status.SourceId}   ·   {(Muted ? "Muted" : "Unmuted")}   ·   Read only";

    public double Draft
    {
        get => draft;
        set
        {
            if (!double.IsFinite(value)) return;
            double next = Math.Clamp(Math.Round(value * 2) / 2, -127, 0);
            if (draft == next) return;
            draft = next;
            PropertyChanged?.Invoke(this, new(nameof(Draft)));
            PropertyChanged?.Invoke(this, new(nameof(ApplyLabel)));
            PropertyChanged?.Invoke(this, new(nameof(CanApply)));
        }
    }
    public bool CanApply => CanEdit && current!.Status.VolumeDb != Draft;
    public string ApplyLabel => CanApply ? $"Set {Draft:F1} dB" : "Set volume";
    public bool CanRaise => CanEdit && current!.Status.VolumeDb < 0;
    public bool CanLower => CanEdit && current!.Status.VolumeDb > -127;

    public Choice[] Sources { get; private set; } = [];
    public Choice[] Presets { get; private set; } = [];

    public void ApplyVolume()
    {
        if (CanApply) Submit(c => c.SetVolume((float)Draft));
    }

    public void Lower()
    {
        if (CanLower) Submit(c => c.SetVolume(current!.Status.VolumeDb - 0.5f));
    }

    public void Raise()
    {
        if (CanRaise) Submit(c => c.SetVolume(current!.Status.VolumeDb + 0.5f));
    }

    public void ToggleMute() => Submit(c => c.SetMute(!Muted));

    private void Submit(Func<MasterControls, bool> action)
    {
        if (!CanEdit || !action(current!.Controls)) return;
        waiting = true;
        PropertyChanged?.Invoke(this, new(null));
    }

    private void RefreshChoices(DeviceSnapshot sample)
    {
        Sources = sample.Device.Sources.Select((name, index) =>
            new Choice(name, index == sample.Status.SourceId, () =>
            {
                if (current?.Controls == sample.Controls)
                    Submit(c => c.SelectSource((byte)index));
            })).ToArray();
        Presets = Enumerable.Range(0, 4).Select(index =>
            new Choice($"Preset {index + 1}", index == sample.Status.Preset, () =>
            {
                if (current?.Controls == sample.Controls)
                    Submit(c => c.SelectPreset((byte)index));
            })).ToArray();
    }

    public bool HasMeters => current?.Levels.Length == 6;
    public string MeterTitle => HasMeters ? "Channel levels" : current == null ? "" : "Meters unavailable for this model";

    public void Update(DeviceSnapshot next)
    {
        bool switched = current?.Controls != next.Controls;
        bool changed = switched || current?.Status != next.Status || current.Message != next.Message;
        if (switched || current?.Status.VolumeDb != next.Status.VolumeDb)
            draft = next.Status.VolumeDb;
        if (switched || current?.Status.SourceId != next.Status.SourceId || current.Status.Preset != next.Status.Preset)
            RefreshChoices(next);
        current = next;
        if (waiting && (switched || !next.Controls.IsBusy))
        {
            waiting = false;
            draft = next.Status.VolumeDb;
            changed = true;
        }
        if (changed) PropertyChanged?.Invoke(this, new(null));
        Sampled?.Invoke(next);
        if (HasMeters)
            for (int i = 0; i < Meters.Length; i++) Meters[i].Update(next.Levels[i]);
    }
}

public sealed class Choice(string label, bool selected, Action select)
{
    public string Label => label;
    public bool Selected => selected;
    public void Choose()
    {
        if (!selected) select();
    }
}

public sealed class Meter(string name) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name => name;
    public double Position { get; private set; }
    public string Reading { get; private set; } = "—";

    public void Update(float db)
    {
        Position = float.IsFinite(db) ? Math.Clamp(db + 90, 0, 90) : 0;
        Reading = float.IsFinite(db) ? $"{db:F1}" : "—";
        PropertyChanged?.Invoke(this, new(null));
    }
}
