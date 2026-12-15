using System.Collections.Concurrent;
using MiniDSPSharp.Protocol;

namespace MiniDSPSharp.Core;

// Session-local actions, not a complete copy of device memory.
internal sealed class DspMemory
{
    private readonly ConcurrentDictionary<(byte, Type, int, int), DspSetting> settings = new();
    private readonly int[,] taps = new int[4, 4];

    public DspSetting? Find(byte preset, Type type, int index, int slot) =>
        settings.GetValueOrDefault((preset, type, index, slot));

    public int Available(byte preset, int output)
    {
        int available = 4096;
        for (int i = 0; i < 4; i++)
            if (i != output) available -= Math.Max(6, taps[preset, i]);
        return Math.Min(2048, available);
    }

    public void LoadAllocations(byte preset, DspConfiguration config)
    {
        for (int i = 0; i < 4; i++)
            if (config.Find(typeof(DspSetting.Fir), i) is DspSetting.Fir f) taps[preset, i] = f.Taps.Length;
    }

    public void Store(byte preset, DspSetting setting)
    {
        if (setting is DspSetting.Fir { Enabled: true } fir)
            taps[preset, fir.Index] = fir.Taps.Length;
        settings[(preset, setting.GetType(), setting.Index, setting.Slot)] = setting;
    }
}

public sealed partial class MasterControls
{
    private sealed record DspJob(byte Preset, DspSetting Setting, IReadOnlyList<Command> Commands);
    private DspJob? dsp;
    private byte? download;
    public DspConfiguration? Configuration { get; private set; }
    public byte? DownloadedPreset { get; private set; }
    public bool Reading => download != null;

    public bool Download(byte preset)
    {
        lock (sync)
        {
            if (closed || !device.Is2x4Hd || IsBusy || preset > 3) return false;
            Error = null;
            Progress = 0;
            download = preset;
            return true;
        }
    }

    internal void PresetChanged()
    {
        Configuration = null;
        DownloadedPreset = null;
    }

    private async Task<(MasterStatus, bool)> DownloadAsync(byte preset, MiniDspClient client, CancellationToken token)
    {
        var before = await client.ReadMasterStatusAsync(false, token);
        DspConfiguration? config = null;
        if (before.Preset == preset)
        {
            try { config = await DspConfiguration.ReadAsync(client, p => Progress = p, token); }
            catch (Exception ex) when (ex is InvalidDataException or TimeoutException or NotSupportedException)
            {
                Error = "DSP readback unavailable. Load a saved 2x4 HD XML preset instead.";
            }
        }
        var after = await client.ReadMasterStatusAsync(false, token);
        if (before.Preset != preset || after.Preset != preset)
        {
            Error = "Preset changed. Download discarded.";
            config = null;
        }
        lock (sync)
        {
            if (config != null)
            {
                Configuration = config;
                DownloadedPreset = preset;
                memory.LoadAllocations(preset, config);
            }
            Progress = 100;
            download = null;
        }
        return (after, config != null);
    }
    private readonly DspMemory memory;
    public string? Error { get; private set; }
    public int Progress { get; private set; }

    public DspSetting? LastSetting(byte preset, Type type, int index, int slot = 0) =>
        memory.Find(preset, type, index, slot);

    public bool SubmitDsp(byte preset, DspSetting setting)
    {
        lock (sync)
        {
            if (closed || !device.Is2x4Hd || pending != null || dsp != null || download != null) return false;
            if (preset > 3) throw new ArgumentOutOfRangeException(nameof(preset));
            var commands = setting.Commands();
            if (setting is DspSetting.Fir { Enabled: true } fir && fir.Taps.Length > memory.Available(preset, fir.Index))
                throw new ArgumentException($"Only {memory.Available(preset, fir.Index)} taps available on this output.");
            Progress = 0;
            Error = null;
            dsp = new(preset, setting, commands);
            return true;
        }
    }

    private async Task<(MasterStatus, bool)> ApplyDspAsync(DspJob job, MiniDspClient client, CancellationToken token)
    {
        var before = await client.ReadMasterStatusAsync(false, token);
        string? failure = null;
        if (before.Preset != job.Preset)
            failure = "Preset changed. No DSP writes sent.";
        else
        {
            for (int i = 0; i < job.Commands.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var reply = await client.SendAsync(job.Commands[i], token);
                if (reply is Response.FirLoadSize size && job.Setting is DspSetting.Fir fir && size.Size < fir.Taps.Length)
                {
                    await client.SendAsync(DspCommand.FirEnd(), token);
                    await client.SendAsync(DspCommand.Integer(14 + fir.Index, 3), token);
                    failure = $"Device allowed {size.Size} taps. FIR bypassed. Check mute and tap allocation.";
                    break;
                }
                Progress = 100 * (i + 1) / job.Commands.Count;
            }
        }
        var after = await client.ReadMasterStatusAsync(false, token);
        if (after.Preset != job.Preset && failure == null)
            failure = "Preset changed during write. Check device settings.";
        // Firmware can mute during upload. Restore only after a successful transfer.
        if (failure == null && job.Setting is DspSetting.Fir { Enabled: true } && after.Muted != before.Muted)
        {
            await client.SendAsync(new Command.SetMute(before.Muted), token);
            after = await client.ReadMasterStatusAsync(false, token);
            if (after.Muted != before.Muted) failure = "FIR sent. Check master mute.";
        }
        lock (sync)
        {
            Error = failure;
            if (failure == null)
            {
                client.Simulator?.Remember(job.Setting);
                memory.Store(job.Preset, job.Setting);
                Configuration?.Invalidate(job.Setting);
            }
            dsp = null;
        }
        return (after, failure == null);
    }
}
