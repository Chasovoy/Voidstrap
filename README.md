# Voidstrap — Chasovoy Fork

[![Upstream](https://img.shields.io/badge/upstream-KloBraticc%2FVoidstrap-blue)](https://github.com/KloBraticc/Voidstrap)
[![License](https://img.shields.io/badge/license-GPL--3.0-green)](LICENSE)
[![Fork documentation](https://img.shields.io/badge/docs-fork%20guide-informational)](FORK.md)

**An independent, unofficial fork of [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap), maintained by [Chasovoy](https://github.com/Chasovoy).** It keeps the upstream Voidstrap application as its foundation and adds a settings Control Center, configurable presets, diagnostics, a command-line interface, and confirmation-based safe fixes.

This project is not an official Voidstrap release and is not affiliated with or endorsed by the upstream maintainers or Roblox.

[Русская версия](README.ru.md) · [What this fork changes](FORK.md) · [Rust migration plan](RUST-MIGRATION.md) · [Upstream project](https://github.com/KloBraticc/Voidstrap)

## What is different in this fork?

The fork's additions are focused on making launcher configuration easier to understand and safer to manage.

- **Control Center:** analyzes launcher settings and saved FastFlags, highlights potential conflicts, and explains what the detected settings mean.
- **Six built-in presets:** Balanced, Competitive, Cinematic, Laptop, Quiet, and Repair. Each preset changes only an explicit allowlist of launcher settings.
- **Change preview and confirmation:** shows current and proposed values before a preset or safe fix is applied.
- **Safe Fixes:** offers a conservative set of corrections for recognized configuration issues. It does not rewrite FastFlags or change graphics, accessibility, audio, privacy, or Roblox channel settings.
- **CLI diagnostics:** inspect settings, list presets, preview changes, and apply selected actions from the command line.
- **Separate Windows release workflow:** packages the canonical Windows launcher, verifies required notices, and generates a SHA-256 checksum.

See [FORK.md](FORK.md) for the full feature list, exact preset behavior, commands, safeguards, and current limitations.

## Screenshots and feature status

The Control Center is an interactive workspace, not just a report page. Alongside diagnostics, previewable presets, and Safe Fixes, it now includes direct controls for launcher behavior, download tuning, process priority, CPU affinity, analytics, and logging. It also reuses Voidstrap's existing settings-profile manager and links directly to the FastFlag editor, Mods, Mod Generator, Mod Packs, Extensions, Effects, Theme Editor, and Appearance tools. See [FORK.md](FORK.md) for the exact behavior and safeguards.

The existing Voidstrap features remain the foundation of this fork. Their presence does not mean they were newly created by Chasovoy.

## Download

**The fork's public release channel is separate from upstream.** Do not assume that a download from the upstream Releases page contains Chasovoy's changes.

- [Download Windows x64 ZIP — extended-2](https://github.com/Chasovoy/Voidstrap/releases/download/extended-2/Voidstrap-Windows-x64.zip)
- [SHA-256 checksum](https://github.com/Chasovoy/Voidstrap/releases/download/extended-2/Voidstrap-Windows-x64.zip.sha256)
- [All fork releases](https://github.com/Chasovoy/Voidstrap/releases)
- [Extended desktop release workflow](https://github.com/Chasovoy/Voidstrap/actions/workflows/extended-release.yml)

The release workflow currently targets **Windows x64**. The current published pre-release is [extended-2](https://github.com/Chasovoy/Voidstrap/releases/tag/extended-2), published on December 31, 2026 from commit `631d8eee3a35bc2fb07207416d89f9119b6e2dc1`. It contains `Voidstrap-Windows-x64.zip` and its `.sha256` sidecar. This build includes the current `main` branch state at that commit, including the interactive Control Center, selective settings profiles, hardened managed-mod ZIP extraction, and safe handling of managed-mod store lock timeouts. Open pull requests are not included unless they are merged into the release commit. A normal push creates a temporary Actions artifact; a maintainer must manually run **Extended desktop release** to create or update a public GitHub Release.

The published package is a ZIP containing the final `Voidstrap.exe`, license files, and third-party notices. It is **not a setup installer**. The current Windows package is unsigned and requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Verify the downloaded ZIP using the accompanying SHA-256 file.

For the upstream project's official builds and installation methods, visit [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap). Those builds are maintained separately and do not include this fork's additions.

## Build from source

The source tree is based on the upstream Voidstrap repository. To build this fork, clone **this repository**, not the upstream repository:

```powershell
git clone --recurse-submodules https://github.com/Chasovoy/Voidstrap.git
cd Voidstrap
powershell -NoProfile -ExecutionPolicy Bypass -File .\\publish-all.ps1 -Only windows -NoPause
```

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) version 11.0.100 or later, along with the Windows native build requirements described in the [upstream build guide](https://github.com/KloBraticc/Voidstrap#building). If you already cloned the repository without submodules, run:

```powershell
git submodule update --init --recursive
```

The canonical Windows output is `PublishedBuilds\\Windows\\Voidstrap.exe`. It uses the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) to run.

The upstream codebase contains platform-specific projects for Windows, Linux, macOS, and Android. This fork's own documented release workflow currently packages Windows x64 only; do not interpret inherited project support as a claim that this fork publishes or validates a release for every platform.

## Project links

| Resource | Destination |
| --- | --- |
| This fork's source and issues | [Chasovoy/Voidstrap](https://github.com/Chasovoy/Voidstrap) |
| Fork feature guide and change record | [FORK.md](FORK.md) |
| Fork releases | [Releases](https://github.com/Chasovoy/Voidstrap/releases) |
| Fork build and release automation | [GitHub Actions](https://github.com/Chasovoy/Voidstrap/actions) |
| Original Voidstrap project | [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap) |
| Original documentation and community | [Upstream Wiki](https://wiki.voidstrapp.pages.dev/) · [Upstream Discord](https://discord.gg/5tJBqBH8ck) |

For problems with Control Center, presets, Safe Fixes, or this fork's packaging, use this repository's [Issues](https://github.com/Chasovoy/Voidstrap/issues). For a problem that also reproduces in an unmodified upstream build, the [upstream issue tracker](https://github.com/KloBraticc/Voidstrap/issues) may be more appropriate. Do not post security vulnerabilities publicly; see [SECURITY.md](SECURITY.md).

## What Voidstrap is — and is not

Voidstrap is a launcher and customization project for Roblox. It is not an exploit, does not inject cheats, and this fork does not intend to bypass Roblox security. Features that modify the Roblox client or its files should be used only where permitted by Roblox and the applicable platform rules.

## License and attribution

This fork is based on Voidstrap and retains the project's applicable license notices. Voidstrap code is distributed under [GNU GPL version 3](LICENSE); notices for inherited Corestrap and Fishstrap components are preserved in [LICENSE.CORESTRAP](LICENSE.CORESTRAP) and [LICENSE.FISHSTRAP](LICENSE.FISHSTRAP). Third-party components keep their respective licenses. See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and the detailed license section in the source tree before redistributing.

This repository is an independent fork. Original copyright notices and upstream attribution remain in place. Fork-specific modifications are recorded in [FORK.md](FORK.md) and the Git history.
