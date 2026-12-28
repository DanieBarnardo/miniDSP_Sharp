# Dan's miniDSP

![Dan's miniDSP logo](src/MiniDSPSharp.Desktop/Assets/DansMiniDSP-Logo.png)

Control a miniDSP over USB or edit presets offline with the 2x4 HD and 10x10 HD simulators. This independent C# desktop app builds on **[Mathieu Rene](https://github.com/mrene)'s original [minidsp-rs](https://github.com/mrene/minidsp-rs) project**. See [Credits and licence](#credits-and-licence) for the original source and the work adapted here.

[Start here](#start-here) · [Routing](#route-an-input) · [EQ](#try-a-parametric-eq-cut) · [Outputs](#adjust-an-output) · [Presets](#manage-presets) · [Troubleshooting](#troubleshooting)

## Install on macOS or Linux

Choose the package for your processor. These preview builds include .NET 10 and both simulators. The 10x10 HD stays read-only over USB. Native launch and hardware checks are tracked in [the checklist](Documents/ToDo.md).

| Platform | Package suffix |
| --- | --- |
| Apple Silicon Mac | `osx-arm64.zip` |
| Intel Mac | `osx-x64.zip` |
| Debian or Ubuntu x86-64 desktop | `amd64.deb` |
| Debian or Ubuntu ARM64 desktop | `arm64.deb` |

**macOS** — Extract the ZIP in Finder and drag **Dan's miniDSP.app** into Applications. The preview has no Developer ID signature or notarization. macOS may block it. To start with USB discovery disabled, run the following in Terminal.

```sh
open -n "/Applications/Dan's miniDSP.app" --args --demo-10x10
```

**Linux** — From the download directory, install the matching file with APT. Substitute `arm64` for `amd64` on a 64-bit ARM desktop. Use a graphical session with X11 or XWayland.

```sh
sudo apt install ./dans-minidsp_1.0.0_amd64.deb
dans-minidsp --demo-10x10
```

Launch **Dan's miniDSP** normally for USB discovery. The package installs a udev rule for the active local user for miniDSP vendor ID 2752. Reconnect the USB cable after installation. The shared Microchip ID 04d8:003f is deliberately excluded from automatic permission grants. Avoid launching the app as root. To uninstall, run `sudo apt remove dans-minidsp`. Local presets remain in the user profile.

**Build installers** — With Python 3.10+ and the .NET 10 SDK, run `python3 Installer/package.py linux-x64` from the repository root. Other targets are `linux-arm64`, `osx-arm64` and `osx-x64`. Find the package and SHA-256 file under `bin/installers`. The [desktop workflow](.github/workflows/desktop.yml) builds on each target OS and checks both Demo modes before uploading build artifacts.

## Try the 10x10 HD simulator

The 10x10 HD preview is available from source and in the macOS and Linux packages. The original Windows 1.0.0 MSI predates it. With .NET 10 installed, run this command from the repository root.

```powershell
dotnet run --project src/MiniDSPSharp.Desktop -c Release -- --demo-10x10
```

Both `--demo-10x10` and `--demo` disable USB discovery. Use **Try 10x10 HD** or **Try 2x4 HD** to switch simulators. Switching resets the simulated processor and drops unapplied drafts. Saved working files persist. **Sync to demo** sends the current local slot to the simulator.

1. The 10x10 HD opens with **Hide digital channels** checked. For RCA connections, use analogue inputs and outputs 1–8 and the 8 × 8 **Routing** matrix. Clear the checkbox to reveal digital channels 9–10, all 100 routes and the digital source selector. Hiding channels leaves their settings and active routes intact. Use the channel gain controls for level adjustments.
2. Choose **Outputs**, then select **HPF** on the desired channel. For a low-frequency test, try a Butterworth 24 dB/oct high-pass at 18 Hz. The graph models 48 kHz processing with fixed-point rounding. Verify the actual response independently before relying on a filter for driver protection.
3. Use **PEQ** for up to six standard bands per channel. Output delay is limited to 15 ms on analogue channels and 8 ms on digital channels. Compressor controls, meters, FIR and the special SUB_EQ mode are unavailable in this preview.
4. Use **Edit offline** and select **10x10HD-Demo** to prepare any of four slots locally. New slots start with muted outputs and one-to-one routing. The app stores 300 editable blocks per complete slot. **Export XML** saves a Dan's miniDSP file for this profile. The manufacturer's plug-in XML format still needs verification. Files from the two profiles cannot be interchanged.

**USB is read-only for the 10x10 HD.** The app recognises hardware ID 1 with DSP version 51 and requests master status. The [10x10 HD manual](https://www.minidsp.com/images/documents/miniDSP%2010x10%20Hd%20and%208x8%20kit%20User%20Manual.pdf) specifies 48 kHz for the full configuration. The [Rust profile](https://github.com/mrene/minidsp-rs/blob/8e987f9d16c580482eda1b52692b3238c18d7ab8/protocol/src/device/m10x10hd.rs) lists 96 kHz and omits the sixth output band from its descriptors. The simulator uses the sixth register symbol for each output. Channel order, filter order, high/low-pass groups, source codes and all wire encodings remain provisional. The reduced-input 96 kHz plug-in is unsupported.

## Install on Windows x64

**[DansMiniDSP-1.0.0-win-x64.msi](Installer/DansMiniDSP-1.0.0-win-x64.msi)** · 44.5 MiB · [SHA-256 checksum](Installer/DansMiniDSP-1.0.0-win-x64.msi.sha256)

1. Download the MSI using **Download raw file** on GitHub. The package is unsigned. Check the source and compare `Get-FileHash .\DansMiniDSP-1.0.0-win-x64.msi` with the checksum before running it.
2. Close any running copy and double-click the MSI. It installs for the current user under `%LOCALAPPDATA%\Programs\DansMiniDSP` and includes a private .NET 10.0.16 runtime. No SDK or separate runtime installation is needed.
3. In the Start menu, choose **Dan's miniDSP Demo** to practise without USB or **Dan's miniDSP** for automatic device discovery.

To remove the application, use **Settings → Apps → Installed apps**. Preset XML and backups live separately under `%LOCALAPPDATA%\MiniDSPSharp\Presets`.

## Start here

The examples below describe the **2x4 HD**. The screenshots use **Demo mode**. You can follow along without connecting a processor or playing audio.

1. Launch **Dan's miniDSP Demo** from Start. For an unpacked build, open PowerShell in the application folder and run `.\MiniDSPSharp.Desktop.exe --demo`. If you have the source code, follow [Build from source](#build-from-source).
2. Look for **Simulation only · USB discovery disabled** in the top bar. The simulated 2x4 HD starts on **Config 1** with **Toslink** selected. The moving meters use a generated signal.
3. Try the [EQ example](#try-a-parametric-eq-cut). When you're ready to connect hardware, close the app and start `MiniDSPSharp.Desktop.exe` without `--demo`.

> **Before using USB** — Keep an independent copy of your calibration XML. The app can read master status and meters even when it cannot recover the filters stored on the processor. **Export XML** saves the displayed preset. It cannot back up unknown hardware values.

### Connect a processor

Connect the miniDSP by USB and start the app normally. It selects the first responsive miniDSP. If it finds none, it starts in Demo mode and retries roughly every three seconds. **This automatic Demo mode can switch to USB live.** Use `--demo` to keep USB discovery disabled.

Check two places before editing. The top-right badge tells you where the master controls and meters come from. The line below the tabs tells you which preset data you are editing. **USB live** and a local copy of the filters can appear together.

The USB DSP editor supports the **96 kHz miniDSP 2x4 HD** (hardware ID 10, DSP version 100). Check the sample rate before writing. The 48 kHz variant is unsupported. DDRC-24, Flex, Flex HTx and SHD profiles support master controls. Unknown profiles stay read-only.

| Control | What happens when you use it |
| --- | --- |
| **Config 1–4** | Immediately selects a preset on the connected or simulated device. Use **Edit offline** to inspect another local slot without switching hardware. |
| **Input source** | Switches immediately between Analog, Toslink and USB on the 2x4 HD. |
| **Master Volume** | **−** and **+** change volume immediately in 0.5 dB steps. Dragging the slider previews a value until you press **Set**. |
| **Mute** in the top bar | Toggles master mute immediately. The input meters can still show a signal while the outputs are muted. |
| **Refresh** | Retries the read for the active preset. It sends no settings. Save your changes first because refreshing can discard drafts. |

## Route an input

![Inputs and Routing in Demo mode. Input 1 feeds Outputs 1 and 3. Input 2 feeds Outputs 2 and 4.](Documents/Inputs-Routing.png)

Read the matrix by row. In the screenshot, Input 1 reaches Outputs 1 and 3 at **0 dB** (unchanged level). **Off** means the route is disabled. A dash means the value is unknown.

1. In **Inputs & Routing**, click the **Off** cell where **Input 2** meets **Output 3**.
2. In **Signal processing**, check **Route input to output** and enter the mixing gain. This adjusts only that connection.
3. Choose **Apply to demo** and return to **Inputs & Routing**. The cell now shows the gain. To undo the example, reopen the cell, clear the checkbox and apply again.

For a whole channel, drag its fader. An asterisk marks the draft. Click the gain value beneath the meter to review and apply it. The channel **Mute** button also opens the editor. Meter readings are in dBFS, while the gain buttons show the adjustment in dB.

## Try a parametric EQ cut

Leave **Live edits** off while following this example. The settings below demonstrate the controls on the simulator.

1. Under **Input 2**, select **PEQ**, then choose **EQ7** from the ten coloured bands.
2. Choose **Peak** and clear **Bypass**. Enter **1000 Hz**, **−6 dB** and **Q 0.7071**.
3. Check the orange curve for a dip around 1 kHz. Select **Advanced** to inspect the calculated biquad coefficients.
4. Click **Apply to demo** to send the band to the simulator. The simulator does not process PC audio. To remove the cut, tick **Bypass** and apply again.

![Input 2 with EQ7 selected and a 6 dB cut at 1 kHz. The orange curve dips at the selected frequency.](Documents/Parametric-EQ.png)

Each input and output has ten bands. Higher Q makes a peak filter narrower. Other shapes include low shelf, high shelf and notch. The graph combines the current draft with the known enabled bands for that channel. It omits unknown bands and does not measure the room. Changing blocks or presets discards unapplied edits.

## Adjust an output

![Four output strips with gain, PEQ, HPF, LPF, Delay, Polarity, Comp, FIR and Mute controls.](Documents/Outputs.png)

Open **Outputs** and use the buttons beneath the desired meter. Check the output number at the top of **Signal processing** before applying an edit.

| Button | Use it to |
| --- | --- |
| **HPF** / **LPF** | Attenuate frequencies below / above a cutoff. Each output has independent high-pass and low-pass filters. |
| **Delay** / **Polarity** | Set 0–80 ms of delay rounded to the nearest sample, or invert the signal. These changes may leave the meter level unchanged. |
| **Comp** | Set threshold, ratio, attack and release and watch the compressor meter. |
| **FIR** | Paste or load decimal coefficients and preview the filter. Use 6–2,048 taps per output and up to 4,096 across all four. Bypassed filters retain their allocation. |

### Preview a crossover

On **Output 1**, select **HPF**, tick **Enable crossover**, choose **Linkwitz-Riley 24 dB/oct** and enter **80 Hz**. The curve shows attenuation below 80 Hz. This example illustrates a high-pass filter on the simulator. Choose the cutoff and slope appropriate to your speakers before applying any hardware changes.

![Output 1 high-pass crossover preview at 80 Hz with a 24 dB per octave Linkwitz-Riley slope.](Documents/Crossover.png)

The crossover editor also offers Butterworth 12 or 24 dB/oct and Linkwitz-Riley 48 dB/oct. Crossover and FIR previews show the selected block alone. For FIR, separate values with spaces, commas or semicolons. A six-tap identity filter is `1 0 0 0 0 0`. See the [2x4 HD FIR manual](https://docs.minidsp.com/product-manuals/2x4-hd/dsp-reference/fir-filtering.html).

## Manage presets

A **block** is one editable setting, such as a single EQ band or one route. A **slot** is a whole preset, Config 1–4. The app keeps a working XML file for each slot you use, grouped by device serial number. Demo files are separate.

### Open, edit and export a saved preset

1. Choose **Edit offline**, pick a known device and Config, then confirm. Device controls are disabled. An empty slot starts with muted outputs.
2. Choose **Open XML** and select a legacy 2x4 HD XML file. Inspect the filename and block count. **Close XML preview** returns to your previous settings.
3. To keep the preview, select **Import into slot** and confirm the destination. This replaces the local copy only. Import requires all 104 supported blocks. Partial files are preview-only.
4. Make an edit and choose **Save locally** for each block. Select **Export XML** to save a separate legacy XML file. Exports use a timestamp of zero.
5. Choose **Return online**. The editor follows the active device and slot again. Your saved changes remain local until you send them.

### Send one change or a complete preset

| Action | Scope |
| --- | --- |
| **Apply to USB device** | Saves locally, then sends the selected block. Applying a bypass alone leaves the existing coefficients in place. |
| **Live edits** | Opt-in immediate updates. Press Enter in a numeric field, release a PEQ slider, toggle a processing checkbox or change a filter type to send that block. Use Apply for FIR text. |
| **Sync to demo** | Sends the complete local copy to the simulator. The simulated processor resets at startup. Saved Demo files persist. |
| **Upload to Device** | Overwrites all 104 supported blocks in the active hardware slot, including parameter values for bypassed blocks. |

> **Full USB sync can overwrite a calibration.** Physical writes are still awaiting hardware verification. Test the workflow with **Sync to demo** first.

For a full USB transfer, check the serial number and active Config against the intended local copy. Mute the master, choose **Upload to Device**, review the warning and confirm. Keep the master muted while checking the result. If interrupted, assume the slot may be partly updated. The app does not automatically retry writes.

A different or unknown local timestamp triggers a warning. A missing device timestamp blocks DSP writes. The app checks the timestamp before writing and the active slot between blocks. A matching timestamp or a device acknowledgement cannot verify individual filter values.

### Restore a local backup

In Windows Explorer, open `%LOCALAPPDATA%\MiniDSPSharp\Presets`. Each device folder contains working files such as `Config1.xml` and a **Backups** folder. Each replacement preserves the previous file with a UTC timestamp. Choose **Edit offline** for the intended device and slot, use **Open XML** to inspect a backup, then **Import into slot**. Restoring a file does not change hardware.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| The app stays in Demo mode | Check that you started without `--demo`. Close competing controllers, check the USB cable and access permissions, then allow a few seconds for discovery. |
| USB is live but filters show dashes | On the tested 2x4 HD with firmware 1.17, master status and meters worked while DSP register reads returned zeros. Check the source line. Use **Open XML** if you have a saved export. |
| The official plug-in and this app show different settings | Existing working files take priority. Export a backup, preview the desired XML and deliberately reimport it. Avoid editing in both apps at once. |
| A filter shows only coefficients | Raw coefficients permit a response preview. The original design and bypass state remain unknown. |
| A write failed | The local file may already contain the edit. Check the active preset and mute state before retrying. For FIR, check tap allocation as well. |

<details>
<summary>How automatic preset lookup works</summary>

The app attempts a read at connection and when the active preset changes. If it cannot read usable DSP registers, it checks `Documents/miniDSP/MiniDSP-2x4-HD/setting/<decimal short serial>/settingN.xml`, including OneDrive Documents on Windows. The slot and serial folder must match, and the file timestamp must match the device before and after loading. Generic files are ignored. The app leaves the official files and device timestamp unchanged.

If no matching settings are available, an optional **Preview Config N XML** shortcut reads `Previews/2x4HD-XXXX-ConfigN.txt` beside the executable. Use four uppercase hexadecimal digits for the raw short serial in wire order and 1–4 for N. Put the absolute path to the XML inside the text file. Keep shortcuts out of Git. They select a reference file without verifying its contents.

See the [miniDSP manual](https://docs.minidsp.com/product-manuals/2x4-hd/device-console.html) and [upstream CLI notes](https://github.com/mrene/minidsp-rs/blob/8e987f9d16c580482eda1b52692b3238c18d7ab8/docs/src/cli/index.md).

</details>

## Build from source

Install the .NET 10 SDK. Run these commands in PowerShell from the repository root. No Rust toolchain is required.

```powershell
dotnet build MiniDSPSharp.slnx -c Release
dotnet run --project src/MiniDSPSharp.Desktop -c Release --no-build -- --demo
```

For normal USB discovery, run `dotnet run --project src/MiniDSPSharp.Desktop -c Release --no-build`. The Windows executable is `src\MiniDSPSharp.Desktop\bin\Release\net10.0\MiniDSPSharp.Desktop.exe`.

<details>
<summary>Tests, packaging, API and port details</summary>

To rebuild the [Windows installer](Installer/Build.ps1), run `dotnet restore MiniDSPSharp.slnx` followed by `pwsh -File .\Installer\Build.ps1` on Windows x64 with the .NET 10 x64 SDK. The script uses Windows Installer and MakeCab, stages files under `obj`, and writes the MSI and SHA-256 file to `Installer`. Rebuild when updating the private runtime.

```powershell
dotnet test MiniDSPSharp.slnx -c Release --no-build
dotnet run --project src/MiniDSPSharp.Desktop -c Release --no-build -- --demo --smoke-test
dotnet run --project src/MiniDSPSharp.Desktop -c Release --no-build -- --demo-10x10 --smoke-test
```

The desktop smoke test exits after three samples. The commands above use simulation and require no hardware. The [project checklist](Documents/ToDo.md) tracks hardware verification. The [desktop assets](src/MiniDSPSharp.Desktop/Assets) include the vector logo and Windows icons.

Run `dotnet run --project src/MiniDSPSharp.Api` for the API host. Its only route is [GET /health](http://localhost:5203/health). Append `-- --smoke-test` to run a startup check.

### Port progress

| Project | Current scope |
| --- | --- |
| Protocol | Framing, checksums, hardware ID, EEPROM and float reads, volume, mute, source, preset and Dirac bypass, DSP register writes, biquads, FIR transfers, typed replies and matching |
| Transport | HidSharp USB discovery, serialized 65-byte report exchanges and reply filtering. TCP is pending. |
| Core | Device probing, master status, meter polling, reconnect and 2x4 HD and 10x10 HD simulators |
| Desktop | Avalonia Fluent dashboard with master and DSP controls, filter previews and FIR import |
| Api | ASP.NET Core health endpoint |
| Tests | xUnit protocol and simulated HID checks plus headless Avalonia interaction tests |

Commands encode payloads. `Packet.Frame` adds length and checksum. The transport owns report IDs, padding and transport-specific size limits. The default reader accepts replies without checksums like upstream. Pass `verifyChecksum: true` to MiniDspClient for complete checksummed replies.

The C# port rejects incomplete float values and invalid read sizes. Volume writes require half-decibel steps from –127 to 0 dB to avoid silently changing the requested level. Individual firmware versions may impose narrower limits.

Physical USB discovery, firmware identification, master status, six meter reads and automatic loading of 104 saved blocks for one active preset were exercised on firmware 1.17. Independent meter comparisons, unplug/reconnect tests and physical writes remain open.

</details>

## Credits and licence

Thank you to **[Mathieu Rene (@mrene)](https://github.com/mrene)**, the original author of **[minidsp-rs](https://github.com/mrene/minidsp-rs)**, and to its contributors. Their work on the miniDSP protocol, USB HID transport and device profiles made this C# port possible.

Dan's miniDSP adapts [upstream revision 8e987f9](https://github.com/mrene/minidsp-rs/tree/8e987f9d16c580482eda1b52692b3238c18d7ab8), particularly `protocol/src/packet.rs`, `commands.rs`, `eeprom.rs`, `source.rs`, `device/probe.rs`, `device/m2x4hd.rs`, `minidsp/src/transport/hid` and `minidsp/src/lib.rs`. This project adds the Avalonia desktop interface, local preset management, simulation and .NET tests.

See the [Apache License 2.0](LICENSE).
