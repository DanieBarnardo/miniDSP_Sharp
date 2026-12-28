# MiniDSPSharp tasks

Update this checklist as work is identified, completed or verified. Keep hardware verification separate from simulator results.

## Next up — verify a physical 96 kHz 2x4 HD

- [x] Confirm physical USB discovery, firmware identification, master status and six meter readings on a 2x4 HD (firmware 1.17, hardware ID 10, DSP version 100).
- [ ] Cross-check source, preset, volume and all six meter values against the official application with a known signal.
- [ ] Unplug and reconnect the device. Verify automatic Demo fallback, reconnection and isolation of pending commands.
- [x] Exercise **Download active preset** on physical firmware 1.17 without writing settings. The preset stayed unchanged. The app rejected zero-filled gate values and recovered no editable blocks or raw coefficient sets. Follow-up reads of the mapped settings returned 4,634 zero words, including the FIR ranges sized from the export. Meter reads remained valid.
- [x] Check the independent XML import (104 blocks). Calculated coefficients matched the exported float values for 18 non-flat PEQs and all eight crossover sections. The other 42 PEQs were flat, with identity coefficients in the file. The device did not supply corresponding filter data for a live comparison.
- [x] Confirm read-only startup with the legacy plug-in on firmware 1.17. The active Config 1 matched its serial folder and device timestamp. The editor loaded 104 saved blocks including gains, routing and high-pass filters. Direct DSP readback remains unavailable.
- [ ] Check Configs 2-4 on hardware when matching per-device files are available.
- [ ] Back up the configuration before testing writes. Verify volume, mute, input selection and switching among all four presets.
- [ ] Verify channel gain, mute, routing, delay, polarity, PEQ, both crossover groups and compressor settings on a test preset.
- [ ] Verify FIR upload, bypass, shared tap limits and master mute restoration. Check device state after an interrupted transfer.

## Mixer interface

- [x] Brand the desktop header, title bar and Windows executable as Dan's miniDSP. Include vector originals and icon sizes from 16 to 256 pixels.

- [x] Add Config 1–4, input and output strips, routing matrix and a ten-band PEQ editor with combined response preview.
- [x] Verify mixer navigation, gain drafts, band and output selection, routing and explicit Apply in Demo mode. All 69 tests and the desktop Demo smoke test passed, including the USB readback and XML preview regression tests.
- [x] On the physical 2x4 HD, verify automatic read attempt, live status and six meters, unknown mixer settings on zero-filled replies, and explicit XML preview of 104 blocks. The preview did not queue writes. Hardware gain, routing and channel mute values remain unverified.
- [x] Exercise all four plug-in slots in simulation. Reject generic files, mismatched devices and slots, unreadable XML, missing or changing timestamps and changes of active preset during loading. All 79 Release tests and the desktop Demo smoke test passed.

## Preset management

- [x] Label the full USB preset transfer **Upload to Device** in the editor and confirmation dialog.

- [x] Add a local four-slot store per serial, versioned backups, offline editing, optional live block changes, XML preview, import and export.
- [x] Round-trip a physical export through the XML writer and parser. Compare all 104 supported blocks.
- [x] Verify full synchronization and readback in Demo mode, including bypassed parameters. Reject an unexpected timestamp or unmuted hardware before sending the first block in simulated USB tests.
- [x] Confirm read-only startup on a physical 2x4 HD with an isolated local store. The matched plug-in file initialized Config 1 with 104 blocks. The permanent suite passed 85 tests and the desktop Demo smoke test passed.
- [ ] Test exported XML in the official plug-in offline, including FIR taps, PEQ and crossover coefficients.
- [ ] After backup and selection of a hardware test slot, verify live edits, full sync and interruption handling on a muted processor.

## 10x10 HD preparation

### Offline

- [x] Recognize hardware ID 1 with DSP version 51 as a 10x10 HD candidate. Separate source labels from master write permissions. Test that discovery, reconnect and unknown variants send only reads.
- [x] Make the sample rate, register map, limits and capabilities profile-specific for offline editing.
- [ ] Reconcile the Rust 96 kHz constant with the manual's 48 kHz full configuration. Check the sixth output PEQ and compressor against an official export.
- [x] Test two-byte DSP addresses, big-endian fixed-point coefficients, linear gain, mute, polarity and delay against independent packet examples. Verify stability and response after quantization, including an 18 Hz Butterworth 24 dB/oct high-pass.
- [x] Default to eight analogue inputs and outputs, hide digital source selection and preserve channel numbering, digital settings and routing when toggling the full matrix.
- [x] Simulate four slots and a 10 by 10 on/off matrix. Test digital channels, unavailable meters and hidden unsupported controls. Keep the 2x4 HD tests passing.
- [x] Release build, 107 automated tests, both Demo smoke tests and the standalone Windows 10x10 HD preview smoke test passed without hardware.
- [ ] Check scrolling and readability on a small display with Windows scaling enabled.
- [x] Separate working files by profile, serial and slot. Validate native XML identity and required blocks per profile. Reject incompatible transfers and retain app metadata.
- [ ] Verify official 10x10 plug-in XML with a fresh sample export. Check SUB_EQ behaviour and preserve unmapped plug-in fields before adding compatibility.

### Physical device

- [ ] The incoming processor has no calibration to preserve. Save any subsequent REW calibration before later write tests. With only the intended processor connected, record HID IDs and report sizes, firmware, DSP version, plug-in, serial, status and timestamp semantics using reads only.
- [ ] Compare source IDs, routing, filter order, meter availability and readback with the official software. Distinguish missing data from zero values.
- [ ] Confirm a muted test slot and isolate amplifier outputs before any write tests. Verify one change at a time independently, including measured crossover response and delay, before enabling full uploads.

## Remaining port work

- [ ] Implement TCP transport and network device discovery.
- [ ] Extend the HTTP API beyond `GET /health` to expose device status and controls.
- [ ] Add the 48 kHz 2x4 HD variant. Verify sample rate and register mappings before enabling writes.

## macOS and Linux installers

- [x] Cross-publish self-contained Apple Silicon and Intel app bundles and Debian amd64 and arm64 packages. Check architecture, executable permissions and unpacked payloads.
- [x] Add native builds, tests and Demo launch checks to GitHub Actions.
- [ ] Run the workflow on GitHub and confirm launch and preset persistence on both Mac and Linux architectures.
- [ ] Test Linux package installation, upgrades, removal and non-root USB access. Verify macOS USB discovery independently.
- [ ] Sign and notarize Mac releases with a Developer ID when available.

## Windows installer

- [x] Package the x64 Release with a private .NET runtime and Start menu shortcuts. Extract the MSI payload, verify file sizes and run the packaged Demo smoke test using the private runtime.
- [ ] Verify a full per-user installation, both Start menu shortcuts, upgrade and uninstall on a clean Windows x64 system. Check that presets survive removal.

## Project documentation

- [x] Document the desktop workflow in the [user guide](../README.md) with four branded Demo screenshots and upstream author credit.

- [x] Add [AGENTS.md](../AGENTS.md) with shared development, testing and Git instructions for both PCs.

## Completed in [778800a](https://github.com/DanieBarnardo/miniDSP_Sharp/commit/778800a752fbd3d30b7be3d7add61411532968d7)

- [x] Build the .NET 10 solution, protocol library and Avalonia dashboard.
- [x] Implement USB HID discovery, monitoring, master controls and automatic Demo mode.
- [x] Implement the 2x4 HD DSP editor, filter previews and four simulated presets.
- [x] Add Demo readback for all 104 blocks, an experimental USB register probe and legacy XML import.
- [x] Verify the Release build, Demo startup and 66 automated tests using simulated hardware.
