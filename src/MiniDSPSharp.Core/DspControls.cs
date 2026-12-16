using System.Buffers.Binary;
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

    public void SetAllocation(byte preset, DspSetting.Fir f) => taps[preset, f.Index] = f.Taps.Length;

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
    private sealed record Transfer(DspSetting Setting, IReadOnlyList<Command> Commands);
    private sealed record DspJob(byte Preset, Transfer[] Blocks, uint? Expected, bool Full);
    public uint? DeviceTimestamp { get; private set; }
    public string? Serial => PreviewDeviceKey == null ? null : Convert.ToUInt16(PreviewDeviceKey, 16).ToString();

    private static async Task<uint> ReadStamp(MiniDspClient client, CancellationToken token)
    {
        var reply = (Response.MemoryData)await client.SendAsync(new Command.ReadMemory(0xFFC8, 4), token);
        return BinaryPrimitives.ReadUInt32BigEndian(reply.Bytes.Span);
    }
    private DspJob? dsp;
    private byte? download;
    private PluginPresetStore? pluginStore;
    public DspConfiguration? PluginConfiguration { get; private set; }
    public DspConfiguration? Configuration { get; private set; }
    public byte? DownloadedPreset { get; private set; }
    public bool Reading => download != null;
    public string? PreviewDeviceKey { get; private set; }

    private async Task ReadPreviewKeyAsync(MiniDspClient client, CancellationToken token)
    {
        if (PreviewDeviceKey != null || client.Simulator != null) return;
        try
        {
            // The 2x4 HD short serial (minidsp-protocol SERIAL_SHORT) is only a local lookup key.
            var reply = (Response.MemoryData)await client.SendAsync(new Command.ReadMemory(0xFFFE, 2), token);
            var key = Convert.ToHexString(reply.Bytes.Span);
            if (key is not ("0000" or "FFFF")) PreviewDeviceKey = key;
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException or NotSupportedException)
        {
            // Optional lookup. Manual XML preview remains available.
        }
    }

    private async Task<DspConfiguration?> MatchPluginAsync(MiniDspClient client, byte preset, CancellationToken token)
    {
        if (pluginStore == null || PreviewDeviceKey == null || client.Simulator != null) return null;
        // minidsp-protocol eeprom::TIMESTAMP is a change token, not a clock time.

        try
        {
            var stamp = await ReadStamp(client, token);
            DeviceTimestamp = stamp;
            var config = await pluginStore.FindAsync(Convert.ToUInt16(PreviewDeviceKey, 16), preset, stamp, token);
            if (config == null || await ReadStamp(client, token) == stamp) return config;
            DeviceTimestamp = null;
            return null;
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    public bool Download(byte preset) => Download(preset, null);

    public bool Download(byte preset, PluginPresetStore? store)
    {
        lock (sync)
        {
            if (closed || !device.Is2x4Hd || IsBusy || preset > 3) return false;
            Error = null;
            Progress = 0;
            pluginStore = store;
            download = preset;
            return true;
        }
    }

    internal void PresetChanged()
    {
        Configuration = null;
        PluginConfiguration = null;
        DownloadedPreset = null;
    }

    private async Task<(MasterStatus, bool)> DownloadAsync(byte preset, MiniDspClient client, CancellationToken token)
    {
        DeviceTimestamp = null;
        var before = await client.ReadMasterStatusAsync(false, token);
        DspConfiguration? config = null, plugin = null;
        if (before.Preset == preset)
        {
            try { config = await DspConfiguration.ReadAsync(client, p => Progress = p, token); }
            catch (Exception ex) when (ex is InvalidDataException or TimeoutException or NotSupportedException)
            {
                await ReadPreviewKeyAsync(client, token);
                plugin = await MatchPluginAsync(client, preset, token);
                if (plugin == null) Error = "DSP settings unavailable over USB.";
            }
            if (config != null && pluginStore != null && client.Simulator == null)
            {
                await ReadPreviewKeyAsync(client, token);
                _ = await MatchPluginAsync(client, preset, token);
            }
        }
        var after = await client.ReadMasterStatusAsync(false, token);
        if (before.Preset != preset || after.Preset != preset)
        {
            Error = "Preset changed. Download discarded.";
            config = plugin = null;
        }
        lock (sync)
        {
            pluginStore = null;
            if (PluginConfiguration != null && plugin == null) DownloadedPreset = null;
            PluginConfiguration = plugin;
            if (config != null || plugin != null)
            {
                Configuration = config;
                DownloadedPreset = preset;
                if (config != null) memory.LoadAllocations(preset, config);
            }
            Progress = 100;
            download = null;
        }
        return (after, config != null || plugin != null);
    }
    private readonly DspMemory memory;
    public string? Error { get; private set; }
    public int Progress { get; private set; }

    public DspSetting? LastSetting(byte preset, Type type, int index, int slot = 0) =>
        memory.Find(preset, type, index, slot);

    public bool SubmitDsp(byte preset, DspSetting setting, uint? expectedTimestamp = null)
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
            dsp = new(preset, [new(setting, commands)], expectedTimestamp, false);
            return true;
        }
    }

    // Single-block bypass leaves the previous parameters intact. A full transfer must
    // also program the stored values without ever enabling a bypassed block.
    private static Transfer FullTransfer(DspSetting setting)
    {
        DspSetting? active = setting switch
        {
            DspSetting.Compressor { Enabled: false } c => c with { Enabled = true },
            DspSetting.Fir { Enabled: false } f => f with { Enabled = true },
            DspSetting.Peq { Enabled: false } p => p with { Enabled = true },
            DspSetting.Crossover { Enabled: false } c => c with { Enabled = true },
            _ => null
        };
        if (active == null) return new(setting, setting.Commands());
        var bypass = setting.Commands().Single();
        return new(setting, [bypass, .. active.Commands().SkipLast(1), bypass]);
    }

    public bool Synchronize(byte preset, DspConfiguration config, uint? expectedTimestamp)
    {
        lock (sync)
        {
            if (closed || !device.Is2x4Hd || IsBusy || preset > 3) return false;
            var copy = config.Copy(config.PluginTimestamp);
            copy.ValidatePreset();
            // Release smaller FIR allocations before requesting larger ones.
            var blocks = copy.Blocks.OrderBy(s => s is DspSetting.Fir f ? f.Taps.Length : 0)
                .Select(FullTransfer).ToArray();
            foreach (var block in blocks)
                foreach (var command in block.Commands) _ = command.Encode();
            Progress = 0;
            Error = null;
            dsp = new(preset, blocks, expectedTimestamp, true);
            return true;
        }
    }

    private async Task<(MasterStatus, bool)> ApplyDspAsync(DspJob job, MiniDspClient client, CancellationToken token)
    {
        bool hardware = client.Simulator == null;
        string? failure = null;
        if (hardware && (job.Full || job.Expected != null))
        {
            if (job.Expected is null or 0 or uint.MaxValue || await ReadStamp(client, token) != job.Expected)
                failure = "Device timestamp changed or unavailable. Refresh before sending.";
        }
        var before = await client.ReadMasterStatusAsync(false, token);
        var after = before;
        int total = job.Blocks.Sum(b => b.Commands.Count), done = 0;
        foreach (var block in job.Blocks)
        {
            if (failure != null) break;
            if (after.Preset != job.Preset)
            {
                failure = done == 0 ? "Preset changed. No DSP writes sent." : "Preset changed during write. Check device settings.";
                break;
            }
            if (hardware && job.Full && !after.Muted)
            {
                failure = "Master mute is required during synchronization. Check for partial changes.";
                break;
            }
            foreach (var command in block.Commands)
            {
                token.ThrowIfCancellationRequested();
                var reply = await client.SendAsync(command, token);
                if (reply is Response.FirLoadSize size && block.Setting is DspSetting.Fir fir && size.Size < fir.Taps.Length)
                {
                    await client.SendAsync(DspCommand.FirEnd(), token);
                    await client.SendAsync(DspCommand.Integer(14 + fir.Index, 3), token);
                    failure = $"Device allowed {size.Size} taps. FIR bypassed. Check mute and tap allocation.";
                    break;
                }
                Progress = 100 * ++done / total;
            }
            after = await client.ReadMasterStatusAsync(false, token);
            if (after.Preset != job.Preset && failure == null)
                failure = "Preset changed during write. Check device settings.";
            if (failure != null) break;
            client.Simulator?.Remember(block.Setting);
            memory.Store(job.Preset, block.Setting);
            if (job.Full && block.Setting is DspSetting.Fir f)
                memory.SetAllocation(job.Preset, f);
            Configuration?.Invalidate(block.Setting);
            PluginConfiguration?.Invalidate(block.Setting);
        }
        if (failure == null && (job.Full || job.Blocks.Any(b => b.Setting is DspSetting.Fir { Enabled: true })) && after.Muted != before.Muted)
        {
            await client.SendAsync(new Command.SetMute(before.Muted), token);
            after = await client.ReadMasterStatusAsync(false, token);
            if (after.Muted != before.Muted) failure = "FIR sent. Check master mute.";
        }
        lock (sync)
        {
            Error = failure;
            dsp = null;
        }
        return (after, failure == null);
    }
}
