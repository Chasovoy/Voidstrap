# Chasovoy fork: features, behavior, and release guide

**Project:** [Chasovoy/Voidstrap](https://github.com/Chasovoy/Voidstrap)  
**Upstream:** [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap)  
**Maintainer:** [Chasovoy](https://github.com/Chasovoy)  
**Fork modifications documented here:** 2026-12-30  
**Rust migration assessment:** [RUST-MIGRATION.md](RUST-MIGRATION.md)

This is an independent, unofficial fork. It is based on the upstream Voidstrap source and retains the original project attribution and applicable license notices. It is not an official Voidstrap release and is not endorsed by the upstream maintainers or Roblox.

## 1. What is inherited and what is fork-specific

The application, its platform implementations, settings infrastructure, FastFlag handling, mod support, and other existing Voidstrap functionality come from the upstream codebase and its dependencies. This fork builds on that work; it does not claim to have created those features.

The fork-specific work currently documented in this repository is:

- the **Control** page (Control Center) in the desktop settings window;
- settings and FastFlag diagnostics with human-readable findings;
- six launcher-settings presets;
- a change preview and confirmation step before applying a preset;
- a conservative Safe Fixes flow with preview and confirmation;
- CLI commands for diagnostics, preset listing, preview, apply, and Safe Fixes;
- a separate Windows x64 packaging and GitHub Release workflow.

The Control Center currently has English and Russian text in its implementation. It is not yet fully connected to the application's shared localization resources.

## 2. Control Center

The Control page reads the launcher's current settings and saved FastFlags, then analyzes them together with the number of logical processors reported by the operating system. It is organized as an interactive workspace with three areas: **Overview**, **Quick controls**, and **Customization & tools**. Overview shows the report, findings, and built-in presets. Quick controls exposes real launcher settings. Customization & tools reuses the existing settings-profile manager and opens the existing FastFlag, mod, extension, effects, theme, and appearance tools.

The report is advisory. A finding is not proof that a setting is the cause of a performance or stability problem. Hardware, Roblox updates, game-specific behavior, drivers, and network conditions can change the result.

### What it checks

The current analyzer contains checks for:

- launching Roblox without Voidstrap, which can bypass launcher-managed settings and features;
- legacy process-priority values, including the old `Realtime` value that Voidstrap maps to `High`, not true real-time scheduling;
- process priority and CPU affinity settings that may be unnecessarily aggressive or inconsistent with the available logical processors;
- unusually low or high download concurrency, segment, and buffer values;
- visual effects such as motion blur and frame generation that can add latency or affect clarity;
- the built-in FPS unlocker setting;
- Voidstrap usage analytics and related privacy preferences;
- logging and update-related settings;
- Roblox release-channel configuration;
- selected FastFlags that may conflict with other settings or with each other.

The analyzer does not benchmark the device, change GPU drivers, guarantee higher FPS, or infer a Roblox server's performance.

### Interactive quick controls

The current Quick controls tab can change:

- whether the saved FastFlag manager is applied at launch;
- foreground optimization, reduced resource use while Roblox is unfocused, and background audio ducking;
- the process priority class (recommended choices include Normal and Above Normal; legacy High or Realtime values remain visible if already configured);
- CPU affinity on Windows and Linux, with Automatic or the supported logical-processor counts. Limiting CPU affinity can reduce performance, so Automatic is normally recommended;
- the Windows FPS unlocker setting, including returning it to the default behavior;
- download concurrency, file segments, and write buffer using values accepted by the existing download configuration;
- Voidstrap analytics and log export.

Changes are saved through the application's existing settings mechanism. Turning the FastFlag manager on asks for confirmation because saved `ClientAppSettings.json` values can become active again. Download controls affect launcher updates and downloads, not in-game frame rate. Process priority is not an FPS guarantee.

### Existing profile and customization tools

The Customization & tools tab embeds Voidstrap's existing Settings Profiles control. A saved settings profile contains an application-settings snapshot and the saved FastFlags. Applying one replaces the current settings and FastFlags and restarts the application; review a profile before applying it. This is an inherited full-settings profile mechanism, not a selective preset editor or a rollback history.

The page also links to inherited Voidstrap tools: FastFlag editor/settings, Mods, Mod Generator, Mod Packs, Extensions, Effects, Theme Editor, and Appearance. The buttons are navigation shortcuts to those existing pages; they do not represent new fork-specific mod or script engines.

## 3. Presets

Presets are explicit collections of launcher-setting changes. They do not import a downloaded flag list. Except for the behavior described below, they do not rewrite the contents of the user's saved FastFlags.

| Preset | Intended use | Main changes |
| --- | --- | --- |
| `balanced` | A conservative everyday configuration | Enables update checks and the FastFlag manager, disables launcher bypass, restores Normal priority, and turns off motion blur and frame generation |
| `competitive` | Prioritizes responsiveness | Enables the foreground optimization behavior, selects Above Normal priority, disables motion blur and frame generation, enables the built-in FPS unlocker, and disables the splash screen |
| `cinematic` | A restrained visual-effects profile | Uses Normal priority, enables a moderate motion-blur setting, and leaves frame generation off |
| `laptop` | A less aggressive launcher configuration | Reduces download concurrency, segments, and write buffer; disables visual effects; enables lower resource use while Roblox is unfocused |
| `quiet` | Fewer launcher interruptions | Disables Voidstrap analytics, hides the notification window, disables headset loudness, and ducks Roblox audio while unfocused |
| `repair` | Requests a fresh Roblox client state | Forces a Roblox re-download on the next launch, returns to the default channel, enables the FastFlag manager, restores launcher use, and enables log export |

### Important behavior

- A preset modifies only the keys explicitly listed by that preset. It does not reset all other launcher settings to defaults.
- `balanced` and `repair` enable `UseFastFlagManager`. They do not edit the saved `ClientAppSettings.json` file, but enabling the manager can cause previously saved FastFlags to be applied again. Review that file before using these presets if you previously disabled the manager to stop a flag from taking effect.
- `repair` sets the reinstall request. Roblox is downloaded again on the next launch. It is not a one-click repair of every Voidstrap or Roblox problem.
- Preset names and descriptions are recommendations, not universal performance guarantees. For example, an FPS unlocker does not guarantee a higher stable frame rate.

Before applying a preset in the UI, Control shows the exact current and proposed values and asks for confirmation. The CLI provides the same preview/apply distinction. The Repair preset requires an additional explicit confirmation in the CLI.

## 4. Safe Fixes

Safe Fixes is a conservative, allowlisted correction flow based on findings produced by the analyzer. It does not apply every suggested action and does not make broad changes.

| Finding | Setting proposed by Safe Fixes | Proposed value |
| --- | --- | --- |
| Launcher bypass enabled | `LaunchWithoutVoidstrap` | `false` |
| Legacy Realtime or High priority finding | `PriorityLimit` | `Above Normal` |
| CPU affinity pinned or inconsistent | `SelectedCpuPriority` | `Automatic` |
| Download concurrency unusually low | `MaxConcurrentDownloads` | `20` |
| Download segment count unusually high | `MaxDownloadSegments` | `12` |
| Download write buffer unusually small | `DownloadBufferKb` | `2048` |

Only the settings in this table are eligible. Safe Fixes deliberately does **not** enable `UseFastFlagManager`, because that could reactivate previously saved FastFlags the user intentionally stopped applying. It also leaves FastFlags, graphics, accessibility, audio, privacy, and Roblox channel settings untouched.

The UI and CLI re-analyze the current settings, show the exact changes, and require confirmation. Validation occurs before values are committed to the in-memory settings object. This is not a full backup/restore system; export or back up important configuration before experimenting.

## 5. Command-line interface

Run these commands from the Voidstrap CLI entry point:

```text
Voidstrap cli settings advise
Voidstrap cli settings advise ru
Voidstrap cli settings advise en
Voidstrap cli settings presets
Voidstrap cli settings preview balanced
Voidstrap cli settings apply balanced
Voidstrap cli settings preview repair
Voidstrap cli settings apply repair --confirm
Voidstrap cli settings fix
Voidstrap cli settings fix --confirm
```

| Command | Behavior |
| --- | --- |
| `settings advise [ru|en]` | Prints the current diagnostic report |
| `settings presets [ru|en]` | Lists available presets and summaries |
| `settings preview <preset>` | Prints the exact changes without applying them |
| `settings apply <preset>` | Applies the selected preset |
| `settings apply repair --confirm` | Applies Repair after explicit confirmation |
| `settings fix` | Previews available Safe Fixes; does not apply them |
| `settings fix --confirm` | Applies the currently available Safe Fixes |

The command-line language defaults to the current UI culture and can be overridden with `ru` or `en`. Unknown preset names are rejected.

## 6. Safety and data handling

- The Control Center reads the launcher's local settings and saved FastFlags to generate its report.
- Presets only change the specific launcher settings listed in their implementation.
- Safe Fixes are allowlisted and require an explicit confirmation.
- No remote FastFlag list is downloaded by the Control Center.
- No settings are changed merely by opening the Control Center or running `settings advise`, `settings presets`, `settings preview`, or `settings fix` without `--confirm`.
- Repair is intentionally disruptive because it requests a fresh Roblox download.
- The Control Center is not an anti-cheat bypass, exploit, or Roblox security circumvention tool.

For important configurations, keep your own backup. The inherited Settings Profiles mechanism can preserve and restore a full settings/FastFlags snapshot, but the Control Center does not yet provide a per-setting change history, automatic rollback of arbitrary actions, or a selective undo button.

## 7. Build and release

### Build Windows from source

Requirements include Git with submodule support, the .NET 11 SDK (11.0.100 or later), Rust with the MSVC target, Visual Studio C++ Build Tools, and the Windows SDK.

```powershell
git clone --recurse-submodules https://github.com/Chasovoy/Voidstrap.git
cd Voidstrap
powershell -NoProfile -ExecutionPolicy Bypass -File .\\publish-all.ps1 -Only windows -NoPause
```

If the checkout already exists:

```powershell
git submodule update --init --recursive
```

The canonical output is `PublishedBuilds\\Windows\\Voidstrap.exe`. The current Windows package requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

### Current published pre-release

The current published pre-release is [`extended-2`](https://github.com/Chasovoy/Voidstrap/releases/tag/extended-2), published on December 31, 2026 from commit `631d8eee3a35bc2fb07207416d89f9119b6e2dc1`. It contains the current `main` branch state at that commit, including the interactive Control Center, selective settings profiles, hardened managed-mod ZIP extraction, and safe handling of managed-mod store lock timeouts. The release assets are `Voidstrap-Windows-x64.zip` and `Voidstrap-Windows-x64.zip.sha256`.

This is a Windows x64 ZIP package, not a setup installer. The executable is unsigned and requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). The release is marked as a pre-release; the label does not mean that the published archive is an Actions-only artifact. Verify the ZIP with the accompanying SHA-256 file before running it. Changes in open pull requests are not part of this release unless merged into the target commit.

### Publish a Windows x64 fork release

The [Extended desktop release workflow](https://github.com/Chasovoy/Voidstrap/actions/workflows/extended-release.yml) uses the upstream canonical `publish-all.ps1` packaging path and validates the resulting ZIP and legal notices.

- A push to a matching source path runs validation and uploads an Actions artifact. It does not create a public Release.
- A maintainer must start the workflow manually from GitHub Actions to create or update a public Release.
- The workflow currently targets Windows x64.
- The ZIP includes `Voidstrap.exe`, the project license files, `THIRD-PARTY-NOTICES.txt`, and a release readme.
- The package is not a setup installer.
- The executable is currently unsigned.
- The .NET 10 Desktop Runtime is required.
- A SHA-256 sidecar is generated for the archive.

To run it, open **Actions → Extended desktop release → Run workflow**, choose a tag and prerelease status, and start the run. Do not publish a release until the packaging and verification jobs have succeeded.

### Verify the archive

In PowerShell, from the directory containing the ZIP and its checksum file:

```powershell
$actual = (Get-FileHash .\\Voidstrap-Windows-x64.zip -Algorithm SHA256).Hash.ToLowerInvariant()
$expected = (Get-Content .\\Voidstrap-Windows-x64.zip.sha256).Split(' ')[0]
$actual -eq $expected
```

The result should be `True`.

## 8. Current limitations and roadmap

The following are not claimed as finished features:

- full localization through the shared Voidstrap `.resx` system;
- user-defined selective presets that capture only chosen settings, rather than full application-settings/FastFlags snapshots;
- hardware-aware recommendations based on CPU, GPU, and RAM;
- a fork-specific FastFlag profile layer with richer comparison, conflict explanations, and selective import/export beyond the existing editor;
- a unified, compatibility-aware workspace over the inherited Mods, Mod Packs, Extensions, Mod Generator, and Rojo Studio scripting integrations;
- per-setting change history and selective rollback beyond the inherited full Settings Profiles mechanism;
- a public release workflow for Linux, macOS, or Android.
- a progressive migration of the desktop application, shared logic, and platform services to Rust. The current desktop application is still .NET; existing Rust crates are native components, not a completed application rewrite. See [RUST-MIGRATION.md](RUST-MIGRATION.md) for the architecture assessment and proposed stages.

These are possible development areas, not promises that every requested feature will be implemented. Any future mod or script functionality must respect the upstream architecture, Roblox rules, operating-system security, and the licenses of the relevant components.

## 9. License and attribution

This repository retains the upstream license files and third-party notices. See [LICENSE](LICENSE), [LICENSE.CORESTRAP](LICENSE.CORESTRAP), [LICENSE.FISHSTRAP](LICENSE.FISHSTRAP), and [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Third-party components retain their own licenses.

The fork's modifications are visible in the Git history. Preserve original copyright and license notices when copying or redistributing code. For legal interpretation of a particular distribution, consult the complete applicable license texts.
