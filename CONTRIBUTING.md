# Contributing to the Chasovoy Voidstrap fork

Thank you for considering a contribution. This repository is an independent, unofficial fork of [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap). It contains upstream code as well as fork-specific changes. Please make it clear which part your report or contribution concerns.

## Where to report a problem

- **Fork-specific features** such as Control Center, presets, Safe Fixes, CLI additions, and the Windows fork release workflow: open an issue in [this repository](https://github.com/Chasovoy/Voidstrap/issues).
- **A problem that also occurs in an unmodified upstream build:** check [upstream issues](https://github.com/KloBraticc/Voidstrap/issues) and report it there when appropriate.
- **Questions about inherited Voidstrap features:** the [upstream documentation](https://wiki.voidstrapp.pages.dev/) and [upstream Discord](https://discord.gg/5tJBqBH8ck) may be useful. Do not assume upstream maintainers support this fork.

Before opening an issue, search the existing reports in the repository you intend to contact. For a bug, include the fork commit or release, operating system, steps to reproduce, expected behavior, actual behavior, and relevant logs. Remove passwords, cookies, access tokens, private server links, and other private information before sharing logs. Screenshots and logs are helpful but are not mandatory.

Use the repository's issue forms:
- [Bug report](https://github.com/Chasovoy/Voidstrap/issues/new?template=bug_report.yml)
- [Feature request](https://github.com/Chasovoy/Voidstrap/issues/new?template=feature_request.yml)

A feature request starts a discussion; it is not a promise of implementation. Requests to cheat, exploit Roblox, steal accounts, or bypass Roblox security are out of scope.

## Reporting a security issue

Do not publish vulnerabilities in public issues, pull requests, or chat. Follow [SECURITY.md](SECURITY.md) and use the private reporting route described there.

## Contributing code

### Before making a change

1. Check whether the behavior belongs to upstream Voidstrap or to this fork.
2. Read the related source and existing documentation before designing a new mechanism.
3. Keep the change narrowly scoped. Prefer extending existing settings, mod, script, and platform abstractions over adding a parallel subsystem.
4. Avoid claiming performance improvements unless they can be measured and reproduced.
5. Do not silently overwrite user settings, saved FastFlags, scripts, or mods.

### Development setup

Clone this repository with its submodules:

```powershell
git clone --recurse-submodules https://github.com/Chasovoy/Voidstrap.git
cd Voidstrap
```

For an existing checkout:

```powershell
git submodule update --init --recursive
```

Install the .NET 11 SDK (11.0.100 or later), Rust with the appropriate target, Visual Studio C++ Build Tools, and the Windows SDK for Windows desktop builds. Follow the [upstream platform build guide](https://github.com/KloBraticc/Voidstrap#building) for inherited native dependencies and other platforms. Keep in mind that the fork's own published release workflow currently targets Windows x64.

### Checks

For Windows desktop code, run from the repository root:

```powershell
dotnet build Voidstrap.sln -c Debug -warnaserror
```

For the shared Linux/macOS desktop project:

```bash
dotnet build src/Voidstrap.Cross/Voidstrap.Cross.csproj -c Debug -warnaserror
```

For Android changes, run from the `android` directory (use `.\\gradlew.bat` on Windows):

```bash
./gradlew assemble lintPlayRelease lintDirectRelease
```

For native archive changes, run the relevant Cargo tests as described in the upstream contributing guide. A successful build on one operating system does not prove that a feature works on every platform. State clearly which platforms and configurations you tested.

### Pull requests

1. Create a branch from `main`.
2. Keep each pull request focused on one coherent change.
3. Explain the problem, the user-visible behavior, and any migration or compatibility impact.
4. Include before/after screenshots for UI changes.
5. List the checks you actually ran and any platform you could not test.
6. Do not include generated output, secrets, personal configuration, or local build artifacts.

Reviewers may request changes or additional reproduction details. Do not state that a workflow passed until its result is visible in GitHub Actions.

## Code and UI guidelines

- Follow the style of the surrounding code and keep the build free of warnings.
- Put user-visible desktop text in the shared `Strings.resx` resources and their shipped translations. Use the application's localization binding.
- Keep settings changes explicit and previewable when they can alter a user's launch behavior or saved configuration.
- Validate a complete change set before mutating settings. Do not leave partially applied configuration after a parsing or validation error.
- Avoid automatic changes to FastFlags, graphics, accessibility, audio, privacy, scripts, or mods unless the user has clearly selected the action and can inspect what it will do.
- Explain destructive or disruptive actions before confirmation.
- Prefer official APIs and existing project abstractions. Do not add code that circumvents Roblox security or platform restrictions.
- When changing script or mod behavior, preserve user data and respect the licenses of bundled and downloaded content.

## AI-assisted contributions

AI tools may be used as development aids. Contributors remain responsible for understanding the diff, verifying claims, reviewing generated code, and running the relevant tests. AI-generated code is subject to the same quality and security requirements as any other contribution.

## License

By contributing to this fork, you agree that your contributions to the project are distributed under the [GNU General Public License version 3](LICENSE), subject to the applicable licenses and notices for inherited and third-party components.
