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

- [x] Add a local four-slot store per serial, versioned backups, offline editing, optional live block changes, XML preview, import and export.
- [x] Round-trip a physical export through the XML writer and parser. Compare all 104 supported blocks.
- [x] Verify full synchronization and readback in Demo mode, including bypassed parameters. Reject an unexpected timestamp or unmuted hardware before sending the first block in simulated USB tests.
- [x] Confirm read-only startup on a physical 2x4 HD with an isolated local store. The matched plug-in file initialized Config 1 with 104 blocks. The permanent suite passed 85 tests and the desktop Demo smoke test passed.
- [ ] Test exported XML in the official plug-in offline, including FIR taps, PEQ and crossover coefficients.
- [ ] After backup and selection of a hardware test slot, verify live edits, full sync and interruption handling on a muted processor.

## Remaining port work

- [ ] Implement TCP transport and network device discovery.
- [ ] Extend the HTTP API beyond `GET /health` to expose device status and controls.
- [ ] Add DSP profiles beyond the 96 kHz 2x4 HD, including the 48 kHz variant. Verify sample rate and register mappings before enabling writes.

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
