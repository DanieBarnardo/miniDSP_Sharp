# MiniDSPSharp contributor guide

MiniDSPSharp is a native C# port of [minidsp-rs](https://github.com/mrene/minidsp-rs) with an Avalonia desktop controller. Keep the .NET build independent of Rust. The [README](README.md) records the upstream revision, supported profiles and known limitations. Preserve Apache 2.0 attribution when adapting upstream code.

## Starting work on either PC

1. Read [README.md](README.md) and [Documents/ToDo.md](Documents/ToDo.md). Inspect the relevant code and tests before changing behaviour.
2. Run `git status -sb` and check the current branch and remote. Preserve local edits. When bringing a clean local `main` up to date, use `git pull --ff-only origin main`. If histories diverge, inspect both sides before integrating changes.
3. Use repository-relative paths. The working directory, connected devices and local configuration may differ between PCs.

## Code organisation

| Project | Responsibility |
| --- | --- |
| `src/MiniDSPSharp.Protocol` | Frames, checksums, typed commands, responses and byte encoding |
| `src/MiniDSPSharp.Transport` | Device discovery, HID report handling and serialized packet exchanges |
| `src/MiniDSPSharp.Core` | Device profiles, monitoring, commands, DSP maths, preset handling and simulation |
| `src/MiniDSPSharp.Desktop` | Avalonia views, view models, controls and response plots |
| `src/MiniDSPSharp.Api` | ASP.NET Core HTTP host |
| `tests/MiniDSPSharp.Tests` | xUnit protocol, simulated device and headless Avalonia tests |

Follow the existing C# style, nullable annotations and shared settings in `Directory.Build.props`. Keep device logic in Core so the desktop and API can share it. Use asynchronous I/O with cancellation and keep blocking HID calls off the UI thread. Use explicit byte order for wire data. Cover protocol changes with known request and response bytes from the upstream source or verified captures.

## Demo mode and hardware

- Every new DSP feature must work in Demo mode. Exercise the same command and response path as USB. Preserve independent settings for all four simulated presets and test the effect on readback or meters where applicable.
- Keep automatic Demo fallback and USB reconnection. Forced `--demo` must never access USB. Discard pending actions on connection changes and check the active preset before applying DSP edits.
- Keep discovery, monitoring, preset downloads and opening XML files read-only. Send changes only in response to an explicit control action. Never replay an unconfirmed write automatically.
- The existing DSP register map targets the 96 kHz 2x4 HD. Verify the sample rate, addresses, encodings and limits before enabling DSP writes for another profile. Keep unknown profiles read-only.
- Distinguish device readback, simulated state, XML previews, session edits and defaults in the UI. Acknowledgements alone do not verify settings. Report unavailable or partial reads and leave unknown filter parameters and bypass states explicit.
- Use simulated devices for routine testing. Before physical write tests, confirm the intended device and test preset, back up its configuration and follow the hardware checklist in `Documents/ToDo.md`. Report physical verification separately from simulated results.

## Build and verification

Use the .NET 10 SDK from the repository root. For code changes, build and run the tests. For desktop or simulator changes, also run the self-terminating Demo smoke test.

```powershell
dotnet build MiniDSPSharp.slnx -c Release
dotnet test MiniDSPSharp.slnx -c Release --no-build
dotnet run --project src/MiniDSPSharp.Desktop -c Release --no-build -- --demo --smoke-test
```

For an interactive offline session, omit `--smoke-test`. For API changes, run `dotnet run --project src/MiniDSPSharp.Api -c Release --no-build -- --smoke-test`. Add regression tests for changed behaviour. For documentation-only changes, check links, commands and staged whitespace.

## Finishing work

- Maintain [Documents/ToDo.md](Documents/ToDo.md) as tasks are discovered, completed or verified. Leave hardware checks open until performed on a physical device. Update the README when setup, behaviour or limitations change.
- Review the diff and stage only intended files. Keep machine-specific paths, credentials, private device configurations and build output out of Git. Run `git diff --cached --check`.
- Commit and push when requested. For a push to `origin/main`, verify the branch and remote, use `git push origin main`, then compare `git rev-parse HEAD` with `git ls-remote origin refs/heads/main`. Report the commit, checks run and any remaining local changes or unverified behaviour.
