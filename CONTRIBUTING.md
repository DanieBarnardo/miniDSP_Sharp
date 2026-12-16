# Contributing to Dan's miniDSP

You can contribute a bug fix, documentation, a test or a feature without owning a miniDSP. Anyone with a GitHub account can fork this public repository, create a branch in the fork and submit a pull request to `main`. You do not need write access to this repository.

## Start a change

1. Check the [open issues](https://github.com/DanieBarnardo/miniDSP_Sharp/issues) and [pull requests](https://github.com/DanieBarnardo/miniDSP_Sharp/pulls) for related work. For a new device profile or a large change, describe your proposal in an issue first.
2. [Fork the repository](https://github.com/DanieBarnardo/miniDSP_Sharp/fork) on GitHub. Install Git and the .NET 10 SDK for code changes.
3. Replace YOUR-USERNAME with your GitHub username. Use a short branch name that describes your change.

```powershell
git clone https://github.com/YOUR-USERNAME/miniDSP_Sharp.git
cd miniDSP_Sharp
git remote add upstream https://github.com/DanieBarnardo/miniDSP_Sharp.git
git fetch upstream
git switch -c fix/peq-preview upstream/main
```

For a small documentation edit, you can also use GitHub's pencil button and propose the change from your fork.

## Build and test

Run these commands from the repository root for code changes. The last command launches the desktop app without USB discovery and closes it after three samples. Omit `--smoke-test` for an interactive Demo session.

```powershell
dotnet build MiniDSPSharp.slnx -c Release
dotnet test MiniDSPSharp.slnx -c Release --no-build
dotnet run --project src/MiniDSPSharp.Desktop -c Release --no-build -- --demo --smoke-test
```

- Add a regression test for behaviour changes. Exercise new DSP features in Demo mode and keep all four presets independent.
- Keep startup, discovery and preset previews read-only. Never replay an unconfirmed hardware write after reconnecting. Verify protocol changes against known request and response bytes.
- Hardware testing is optional. If you test writes, back up your calibration first, use a dedicated test preset and follow the [hardware checklist](Documents/ToDo.md). Report simulated and physical results separately.
- For documentation changes, preview the Markdown and check links and images. Update the [user guide](README.md) when controls or behaviour change.
- Keep credentials, serial numbers, private calibration files, machine-specific paths and generated binaries out of your PR. Preserve the [Apache 2.0 licence](LICENSE) and upstream attribution. See [development conventions](AGENTS.md) for project structure and additional checks.

## Submit a pull request

Review the diff and stage only the files you intend to contribute. Replace the example path and message with your own.

```powershell
git status --short
git add -- README.md
git diff --cached --check
git diff --cached
git commit -m "Clarify how to preview a PEQ band"
git push -u origin HEAD
```

1. Open [Compare changes](https://github.com/DanieBarnardo/miniDSP_Sharp/compare) and select **compare across forks**. Set the base to **DanieBarnardo/miniDSP_Sharp** on **main** and the head to your fork and branch.
2. Explain the problem, the change and how to reproduce or verify it. Link any related issue. Include test results, any untested areas and a Demo screenshot for visible UI changes.
3. Open a draft if you want early feedback. Mark it ready for review when the change is complete.

## Review and approval

Everyone is welcome to review and comment. **Only [@DanieBarnardo](https://github.com/DanieBarnardo) can provide the required code-owner approval for contributions to main.** Other reviews cannot replace that approval. The [ownership rule](.github/CODEOWNERS) covers every path, including this guide and the ownership file itself.

To address feedback, commit and push to the same branch in your fork. GitHub updates the existing PR. New changes after approval require another review. Leave merging to the repository owner.
