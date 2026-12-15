# MiniDSPSharp

A native C# port of [minidsp-rs](https://github.com/mrene/minidsp-rs) with an Avalonia desktop app. Requires the .NET 10 SDK. No Rust toolchain is needed.

## Run locally

```powershell
dotnet build MiniDSPSharp.slnx -c Release
dotnet test MiniDSPSharp.slnx -c Release --no-build
dotnet run --project src/MiniDSPSharp.Desktop -c Release
```

The desktop app automatically scans USB HID interfaces and monitors the first responsive miniDSP. Startup and monitoring only read device settings. The 2x4 HD, DDRC-24, Flex, Flex HTx and SHD profiles expose master controls. Unknown profiles stay read-only. The 2x4 HD also has two input and four output meters. Master status refreshes roughly twice a second and meters up to ten times a second.

If no usable device is found, **Demo mode** simulates a 2x4 HD with moving meters, preset 1, Toslink, –39.5 dB and unmuted audio. USB discovery retries about every three seconds. Connecting hardware switches to **USB live** automatically. A failed read closes the session and triggers fallback. If the interface stays unavailable, close any competing controller and check USB permissions.

### Master controls

For a simulation that never connects to USB, run `dotnet run --project src/MiniDSPSharp.Desktop -c Release -- --demo`.

- **Volume** — use + or − for an immediate 0.5 dB step. The slider previews a level until you press **Set**. The large number shows the last reported volume.
- **Mute** — toggle mute without changing the volume. In the simulator, mute silences the four output meters while the two inputs stay active.
- **Input** — choose an input to switch immediately. The 2x4 HD offers Analog, Toslink and USB.
- **Preset** — select one of four presets to load it immediately. Demo mode changes the simulated output levels and retains the selected settings for the session.

The highlighted choices reflect device readback. Only one action is sent at a time. If the device acknowledges a change before it takes effect, the monitor polls for confirmation without repeating the write. Unconfirmed changes display a warning. Pending changes are discarded on a connection switch.

### Downloading the active preset

In **Signal processing**, click **Download active preset** to replace the editor fields with a fresh read of the current preset. This operation never writes settings or switches presets. A successful refresh discards unapplied edits. If the active preset changes mid-read the snapshot is discarded.

- **Demo** reads its bank on connection, on preset changes and on request. All 104 supported blocks are available. The simulator retains filter design metadata alongside its register values.
- **USB** uses the upstream float-dump command to check whether the 96 kHz 2x4 HD exposes usable DSP registers. This experimental probe has only been verified with simulated responses. The [miniDSP manual](https://docs.minidsp.com/product-manuals/2x4-hd/device-console.html) and [upstream CLI notes](https://github.com/mrene/minidsp-rs/blob/8e987f9d16c580482eda1b52692b3238c18d7ab8/docs/src/cli/index.md) describe limits on reading back existing settings. A device may expose only master status and meters. The app reports unavailable or partial downloads. Raw PEQ and crossover coefficients are displayed with their calculated response. They do not establish bypass state or the original filter design.
- **Open preset XML** previews a saved legacy 2x4 HD XML file (setting format, DSP version 100). This is a separate source and may differ from the active device. Supported fields populate the editor. Close the preview to return to the session. Opening a file sends nothing to the device. Apply sends only the selected block.

The editor labels downloaded values, local edits, XML values and starting values separately. A download is a snapshot and does not track subsequent edits made in other applications. Keep the original preset file as your backup.

### Signal processing

Open **Signal processing** and select a block, channel and (where shown) route, band or crossover group. Edit the fields and choose **Apply to demo** or **Apply to USB device**. Switching blocks or presets discards unapplied edits. A filter's preview shows that block alone, including when bypassed. Unchecking Enable and applying bypasses the block without reprogramming its coefficients.

| Block | Controls |
| --- | --- |
| Channel gain and mute | Independent gain and mute edits on two inputs and four outputs |
| Routing | Eight input-to-output pairs, each with enable and mixing gain |
| Delay and polarity | Output delay from 0 to 80 ms in sample increments and polarity inversion |
| Parametric EQ | Ten bands per channel, peak, low shelf, high shelf or notch, frequency, Q, gain and bypass |
| Crossover | Independent output high-pass and low-pass, Butterworth 12/24 or Linkwitz-Riley 24/48 dB per octave |
| Compressor | Threshold, ratio, attack, release, bypass and live compressor meter per output |
| FIR | Import or paste text coefficients, preview, upload and bypass per output |

The editor targets the **96 kHz miniDSP 2x4 HD** profile (hardware ID 10, DSP version 100). Check the sample rate before writing to USB. The 48 kHz variant is unsupported. For FIR, use plain decimal numbers with a decimal point, separated by whitespace, commas or semicolons. A six-tap identity filter is `1 0 0 0 0 0`. The [2x4 HD FIR manual](https://docs.minidsp.com/product-manuals/2x4-hd/dsp-reference/fir-filtering.html) specifies 6–2,048 taps per output and 4,096 shared. Bypassing a filter retains its allocation.

Demo mode evaluates a synthetic multitone signal through the programmed blocks. It models level and phase, including compressor envelope timing. Delay and polarity can change phase without changing the level meters. It does not process PC audio. The four demo presets retain independent DSP settings until the app closes.

**USB limitations** — Until a register download succeeds, the editor uses starting values and session edits. Settings unavailable from USB still require an independent source such as a saved XML preset. The monitor checks the preset before writing and validates acknowledgements. An interrupted transfer may leave partial changes. FIR loading writes a tap count before the device reports capacity. If capacity is insufficient the app ends the transfer and requests FIR bypass. Check the mute state and tap allocation after any failed upload. Use a backup of your hardware configuration for initial verification.

The desktop smoke test probes local USB and exits after three samples. The xUnit suite uses simulated USB reports and needs no hardware.

Run `dotnet run --project src/MiniDSPSharp.Api` for the API host. The only route is [GET /health](http://localhost:5203/health). Append `-- --smoke-test` to either run command for a self-terminating startup check.

## Port progress

| Project | Current scope |
| --- | --- |
| Protocol | Framing, checksums, hardware ID, EEPROM and float reads, volume, mute, source, preset and Dirac bypass, DSP register writes, biquads, FIR transfers, typed replies and matching |
| Transport | HidSharp USB discovery, serialized 65-byte report exchanges and reply filtering. TCP is pending. |
| Core | Device probing, master status, meter polling, reconnect and 2x4 HD simulator |
| Desktop | Avalonia Fluent dashboard with master and DSP controls, filter previews and FIR import |
| Api | ASP.NET Core health endpoint |
| Tests | xUnit protocol and simulated HID checks plus headless Avalonia interaction tests |

Commands encode payloads. `Packet.Frame` adds length and checksum. The transport owns report IDs, padding and transport-specific size limits. The default reader accepts replies without checksums like upstream. Pass `verifyChecksum: true` to MiniDspClient for complete checksummed replies.

The C# port rejects incomplete float values and invalid read sizes. Volume writes require half-decibel steps from –127 to 0 dB to avoid silently changing the requested level. Individual firmware versions may impose narrower limits.

Physical USB communication still needs verification with a miniDSP. Compare the reported firmware, source, preset, mute, volume and channel levels against the device, then unplug and reconnect it to check both mode changes.

## Attribution

Adapted from Mathieu Rene's [minidsp-rs at 8e987f9](https://github.com/mrene/minidsp-rs/tree/8e987f9d16c580482eda1b52692b3238c18d7ab8), particularly protocol/src/packet.rs, commands.rs, eeprom.rs, source.rs, device/probe.rs, device/m2x4hd.rs, minidsp/src/transport/hid and minidsp/src/lib.rs. The port rewrites the selected Rust functionality in C# and adds typed validation, a desktop demo and .NET tests. See the [Apache 2.0 licence](LICENSE).
