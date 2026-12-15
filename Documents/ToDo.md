# MiniDSPSharp tasks

Update this checklist as work is identified, completed or verified. Keep hardware verification separate from simulator results.

## Next up — verify a physical 96 kHz 2x4 HD

- [ ] Confirm USB discovery, firmware identification, master status and all six meters against a known configuration.
- [ ] Unplug and reconnect the device. Verify automatic Demo fallback, reconnection and isolation of pending commands.
- [ ] Run **Download active preset** without writing settings. Record the firmware version, readable blocks, raw coefficients and unavailable settings. Compare with a matching saved XML preset where possible.
- [ ] Back up the configuration before testing writes. Verify volume, mute, input selection and switching among all four presets.
- [ ] Verify channel gain, mute, routing, delay, polarity, PEQ, both crossover groups and compressor settings on a test preset.
- [ ] Verify FIR upload, bypass, shared tap limits and master mute restoration. Check device state after an interrupted transfer.

## Remaining port work

- [ ] Implement TCP transport and network device discovery.
- [ ] Extend the HTTP API beyond `GET /health` to expose device status and controls.
- [ ] Add DSP profiles beyond the 96 kHz 2x4 HD, including the 48 kHz variant. Verify sample rate and register mappings before enabling writes.

## Project documentation

- [x] Add [AGENTS.md](../AGENTS.md) with shared development, testing and Git instructions for both PCs.

## Completed in [778800a](https://github.com/DanieBarnardo/miniDSP_Sharp/commit/778800a752fbd3d30b7be3d7add61411532968d7)

- [x] Build the .NET 10 solution, protocol library and Avalonia dashboard.
- [x] Implement USB HID discovery, monitoring, master controls and automatic Demo mode.
- [x] Implement the 2x4 HD DSP editor, filter previews and four simulated presets.
- [x] Add Demo readback for all 104 blocks, an experimental USB register probe and legacy XML import.
- [x] Verify the Release build, Demo startup and 66 automated tests using simulated hardware.
