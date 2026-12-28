// Device IDs and meter indices adapted from minidsp-rs protocol/src/device (Apache-2.0).
using System.Runtime.CompilerServices;
using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;

namespace MiniDSPSharp.Core;

public sealed record DeviceInfo(Response.HardwareId Hardware, byte DspVersion)
{
    public bool Is2x4Hd => Hardware.Id == 10 && DspVersion == 100;
    public bool Is10x10Hd => Hardware.Id == 1 && DspVersion == 51;
    public DspProfile Profile => Is10x10Hd ? DspProfile.Ten : DspProfile.Two;
    internal bool Simulated { get; init; }
    public bool CanEditDsp => Is2x4Hd || (Is10x10Hd && Simulated);
    public bool SupportsDirac => DspVersion is 61 or 94 or 95 or 101 or 105;
    // Source IDs follow the order in minidsp-rs protocol/src/source.rs.
    public IReadOnlyList<string> Sources { get; } = (Hardware.Id, DspVersion) switch
    {
        (1, 51) => ["S/PDIF", "Toslink", "AES/EBU"],
        (10, 100 or 101) => ["Analog", "Toslink", "USB"],
        (27, 100) => ["Analog", "Toslink", "S/PDIF", "USB", "Bluetooth"],
        (32, 115) => ["Analog", "Toslink", "S/PDIF", "USB", "HDMI"],
        (14, _) => ["Toslink", "S/PDIF", "AES/EBU", "RCA", "XLR", "USB", "LAN"],
        _ => []
    };
    // Identifying a source list must never authorize writes to an unverified processor.
    public bool CanControl => CanEditDsp ||
        (Hardware.Id, DspVersion) is (10, 101) or (27, 100) or (32, 115) or (14, _);
    public string Model => (Hardware.Id, DspVersion) switch
    {
        (1, 51) => "miniDSP 10x10 HD",
        (10, 100) => "miniDSP 2x4 HD",
        (10, 101) => "DDRC-24",
        (27, 100) => "miniDSP Flex",
        (32, 115) => "miniDSP Flex HTx",
        (14, _) => "miniDSP SHD",
        _ => $"miniDSP HDW {Hardware.Id}"
    };
}

public sealed record DeviceSnapshot(DeviceInfo Device, MasterStatus Status, float[] Levels,
    bool IsDemo, string Message, MasterControls Controls)
{
    public float[] Compression { get; init; } = [];
}

public sealed class DeviceMonitor(Func<IEnumerable<Func<IDeviceTransport>>>? discover = null,
    bool demoOnly = false, bool demo10x10 = false)
{
    private readonly Func<IEnumerable<Func<IDeviceTransport>>> scan = discover ?? UsbDiscovery.Scan;

    private sealed class Session(IDeviceTransport transport, bool demo) : IDisposable
    {
        private readonly MiniDspClient client = new(transport, verifyChecksum: demo);
        private DeviceInfo? info;
        private MasterStatus? status;
        private int ticks;
        private readonly DspMemory memory = new();
        private MasterControls? controls;
        private string? warning;

        public bool Writing => controls?.IsBusy == true && !controls.Reading;

        public void Invalidate()
        {
            controls?.Close();
            controls = null;
            warning = null;
        }

        public async Task<DeviceSnapshot> SampleAsync(string message, CancellationToken token)
        {
            if (info is null)
            {
                var id = (Response.HardwareId)await client.SendAsync(new Command.ReadHardwareId(), token);
                var version = (Response.MemoryData)await client.SendAsync(new Command.ReadMemory(0xFFA1, 1), token);
                info = new(id, version.Bytes.Span[0]) { Simulated = demo };
            }

            controls ??= new MasterControls(info, memory);
            if (controls.IsBusy)
            {
                var result = await controls.ApplyAsync(client, token);
                status = result.Status;
                warning = result.Confirmed ? null : controls.Error ?? "Change not confirmed · Showing reported settings";
            }
            else if (status == null || ticks % 5 == 0)
                status = await client.ReadMasterStatusAsync(info.SupportsDirac, token);

            if (controls.DownloadedPreset != status.Preset)
            {
                controls.PresetChanged();
                if (demo && controls.Download(status.Preset))
                    status = (await controls.ApplyAsync(client, token)).Status;
            }

            float[] levels = [], compression = [];
            if (info.Is2x4Hd)
            {
                // Inputs 68–69, compressor meters 70–73, outputs 74–77.
                var meters = (Response.FloatData)await client.SendAsync(new Command.ReadFloats(68, 10), token);
                var values = meters.Values;
                levels = [.. values.Span[..2], .. values.Span[6..]];
                compression = values.Span[2..6].ToArray();
            }
            ticks++;
            return new(info, status, levels, demo, warning ?? message, controls) { Compression = compression };
        }

        public void Dispose()
        {
            Invalidate();
            transport.Dispose();
        }
    }

    private static bool IsDeviceError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException
            or InvalidOperationException or NotSupportedException or DllNotFoundException or TypeInitializationException;

    public async IAsyncEnumerable<DeviceSnapshot> WatchAsync(
        [EnumeratorCancellation] CancellationToken token = default)
    {
        using var demo = new Session(new DemoTransport(demo10x10: demo10x10), true);
        if (demoOnly || demo10x10)
        {
            while (!token.IsCancellationRequested)
            {
                yield return await demo.SampleAsync("Simulation only · USB discovery disabled", token);
                await Task.Delay(100, token);
            }
            yield break;
        }

        while (!token.IsCancellationRequested)
        {
            string reason = "No miniDSP detected";
            Func<IDeviceTransport>[] candidates;
            try { candidates = scan().ToArray(); }
            catch (Exception e) when (IsDeviceError(e))
            {
                candidates = [];
                reason = "USB discovery unavailable";
            }

            foreach (var open in candidates)
            {
                token.ThrowIfCancellationRequested();
                Session session;
                try { session = new Session(open(), false); }
                catch (Exception e) when (IsDeviceError(e))
                {
                    reason = "USB interface unavailable";
                    continue;
                }

                using (session)
                {
                    while (!token.IsCancellationRequested)
                    {
                        DeviceSnapshot sample;
                        try { sample = await session.SampleAsync("Monitoring over USB", token); }
                        catch (Exception e) when (IsDeviceError(e))
                        {
                            reason = session.Writing ? "USB write interrupted · Check device settings" : "USB connection lost or unresponsive";
                            break;
                        }
                        demo.Invalidate();
                        yield return sample;
                        await Task.Delay(100, token);
                    }
                }
            }

            // Continue animating the simulator between discovery attempts.
            for (int i = 0; i < 30; i++)
            {
                token.ThrowIfCancellationRequested();
                yield return await demo.SampleAsync(reason + " · Retrying automatically", token);
                await Task.Delay(100, token);
            }
        }
    }
}
