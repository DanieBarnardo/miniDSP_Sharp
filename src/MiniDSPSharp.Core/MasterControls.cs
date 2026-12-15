using MiniDSPSharp.Protocol;

namespace MiniDSPSharp.Core;

/// <summary>One pending user action per connection. Only the monitor performs I/O.</summary>
public sealed partial class MasterControls
{
    private readonly DeviceInfo device;
    private readonly Lock sync = new();
    private Command? pending;
    private bool closed;

    internal MasterControls(DeviceInfo device, DspMemory memory)
    {
        this.device = device;
        this.memory = memory;
    }
    public bool IsBusy { get { lock (sync) return pending != null || dsp != null || download != null; } }

    public bool SetVolume(float db) => Submit(new Command.SetVolume(db));
    public bool SetMute(bool muted) => Submit(new Command.SetMute(muted));

    public bool SelectSource(byte id)
    {
        if (id >= device.Sources.Count) throw new ArgumentOutOfRangeException(nameof(id));
        return Submit(new Command.SetSource(id));
    }

    public bool SelectPreset(byte index)
    {
        if (index > 3) throw new ArgumentOutOfRangeException(nameof(index));
        return Submit(new Command.SetConfig(index, true));
    }

    private bool Submit(Command command)
    {
        lock (sync)
        {
            if (closed || pending != null || dsp != null || download != null || !device.CanControl) return false;
            _ = command.Encode(); // Validate before crossing to the monitor thread.
            Error = null;
            pending = command;
            return true;
        }
    }

    internal void Close()
    {
        lock (sync)
        {
            closed = true;
            download = null;
            dsp = null;
            pending = null;
        }
    }

    internal async Task<(MasterStatus Status, bool Confirmed)> ApplyAsync(
        MiniDspClient client, CancellationToken token)
    {
        if (download is { } preset) return await DownloadAsync(preset, client, token);
        DspJob? job;
        lock (sync) job = dsp;
        if (job != null) return await ApplyDspAsync(job, client, token);

        Command command;
        lock (sync) command = pending ?? throw new InvalidOperationException("No pending action.");

        // Never retry a write. Some devices acknowledge a preset before loading it.
        await client.SendAsync(command, token);
        int retries = command is Command.SetConfig ? 20 : 4;
        while (true)
        {
            var status = await client.ReadMasterStatusAsync(device.SupportsDirac, token);
            bool confirmed = command switch
            {
                Command.SetVolume v => status.VolumeDb == v.Decibels,
                Command.SetMute m => status.Muted == m.Muted,
                Command.SetSource s => status.SourceId == s.SourceId,
                Command.SetConfig p => status.Preset == p.Preset,
                _ => false
            };
            if (confirmed || retries-- == 0)
            {
                lock (sync) pending = null;
                return (status, confirmed);
            }
            await Task.Delay(150, token);
        }
    }
}
