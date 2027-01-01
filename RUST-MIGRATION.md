# Rust migration assessment and roadmap

**Project:** [Chasovoy/Voidstrap](https://github.com/Chasovoy/Voidstrap)  
**Inventory baseline:** \`main\` at \`749d043ee34cbf1ca3fe2a02a39019a81e745415\` (the \`extended-3\` release commit; original repository inventory snapshot)  
**Release-candidate code baseline:** `954eef28a72d2c7e17b8d495e876da05dc6527fc` (source of the currently verified, unpublished Windows package; subsequent main commit only updates this roadmap).
**Status:** five Control Center Rust slices, the Windows process-control slice [PR #36](https://github.com/Chasovoy/Voidstrap/pull/36), and the Roblox working-set quota slice [PR #37](https://github.com/Chasovoy/Voidstrap/pull/37) are merged into \`main\`. The managed Windows Roblox optimizer and TASX lifecycle were also hardened in [PR #40](https://github.com/Chasovoy/Voidstrap/pull/40): original process settings are captured and restored, live handoff between optimizers is coordinated, and CPU affinity remains independent of TASX focus tuning. The C# desktop shell remains in place while Rust migration proceeds incrementally. Further migration is Windows x64-first; non-Windows ports, adaptations, validation, and packaging are paused.

> **Current development scope (2027-01-01): Windows x64 only.** New feature work, Rust migration, builds, tests, and release validation target Windows x64. Linux, macOS, and Android adaptations, ports, platform-specific CI, and release packaging are paused. Existing source code and build scripts for those systems are retained as frozen legacy material; they are not being expanded or treated as verified targets. Do not add new non-Windows adapters or matrix jobs until the project scope is explicitly reopened.

## Executive conclusion

A gradual transition to Rust is technically realistic. The repository already contains several Rust libraries, a Rust Windows bootstrap executable, an Android Rust workspace, and .NET-to-Rust native bindings. This is a much better starting point than a project with no Rust infrastructure.

However, the main desktop application is still a large .NET codebase. Its Windows UI uses WPF and Windows Forms; the cross-platform desktop build relies on the LibreWPF SDK and platform-specific .NET projects. The fork-specific Control Center, settings services, CLI, bootstrapper, integrations, and much of the inherited launcher logic remain in C#.

The sensible path is **Rust core first, Windows platform services next, and a Rust UI only after a working prototype**. Keep the existing Windows desktop UI and its user data working while each subsystem is replaced behind a stable boundary. Other platform implementations remain frozen, not removed. Rewriting everything at once would create a second launcher before the first one has a reliable migration path.

Rust is not automatically a performance upgrade for every launcher operation. Most launcher work is file, network, operating-system, and UI orchestration. The strongest reasons to move are a coherent native architecture, stronger memory-safety guarantees in newly written code, fewer managed-runtime dependencies in the eventual application, and one language for the core and platform layers.

## 1. What the repository contains today

This inventory is based on the original inventory baseline above, not the current main commit. File counts are approximate repository-tree counts and include inherited or vendored material; they are not counts of fork-authored code.

- The repository tree contains roughly 1,460 C# source files, 180 XAML files, and 100 Rust source files.
- The solution has 13 C# project files. The main application is \`src/Voidstrap.App\`; shared and platform layers include \`Voidstrap.Core\`, \`Voidstrap.Platform.Abstractions\`, \`Voidstrap.Platform.Windows\`, \`Voidstrap.Platform.Linux\`, \`Voidstrap.Platform.MacOS\`, and the desktop projects.
- The Windows application project targets .NET and uses WPF and Windows Forms. The cross-platform desktop project uses \`LibreWPF.Sdk\` and custom build logic to support non-Windows targets.
- The repository already has native Rust crates under \`native/\`: \`voidclip\`, \`voidcontrol\` (Rust-native Control Center preset catalog and FastFlag rule evaluator), \`voidimage\`, \`voidlauncher\`, \`voidlog\`, \`voidpkg\`, \`voidrpc\`, and \`voidstate\`.
- There is also a Rust project under \`src/VirtualDisplay\` and a separate Android Rust workspace under \`android/rust\`, with its own core/helper crates and vendored PPMd implementation.

Several native boundaries are already in active use:

- C# wrappers such as \`NativePackageExtractor\`, \`NativeStateLoader\`, and \`NativeImaging\` call Rust libraries through .NET \`LibraryImport\`.
- The clipper has a C# interop layer and a Rust \`voidclip\` library that exports a C ABI.
- Rust libraries expose version/status functions and explicit buffer-release functions in places where memory crosses the language boundary.
- The cross-platform MSBuild project invokes Cargo build scripts for native libraries, including Linux builds through WSL when applicable.

This proves that Rust interoperability is already practical in the project. It does **not** mean that the desktop application itself is already Rust-based.

## 2. What “the project is in Rust” should mean

There are two different end states:

1. **Rust core with a temporary .NET shell.** Business logic, file formats, process management, and platform services move to Rust, while WPF/LibreWPF remains the UI. This is a useful migration stage, but the shipped application still depends on .NET.
2. **Rust desktop application.** The application entry point, core services, platform integrations, CLI, and UI are Rust-based. C/C++ and other third-party components may still exist where required; “Rust application” does not mean every dependency in the ecosystem must itself be written in Rust.

Because the goal is for Voidstrap to become a Rust project, stage 1 should be treated as an intermediate compatibility layer, not the final destination. The .NET UI must eventually be replaced if eliminating .NET from the main desktop application is a firm requirement.

## 3. Recommended target architecture

A future layout could look like this:

- \`crates/voidstrap-core\`: settings model, schema/version migration, presets, diagnostics, validation, and other platform-independent domain logic.
- \`crates/voidstrap-platform\`: common platform contracts and capability reporting.
- \`crates/voidstrap-platform-windows\`: Windows-specific operations for the current phase. Linux and macOS platform crates are future options only and are outside the active scope.
- \`crates/voidstrap-cli\`: command-line commands that reuse the same core services as the GUI.
- \`crates/voidstrap-app\`: application lifecycle, update orchestration, IPC, and window management.
- \`crates/voidstrap-ui\`: the selected Rust UI framework and UI state.
- Existing native crates remain separate initially. Consolidate them into a workspace only when their ownership, feature flags, target matrix, and release process are clear.

Do not create all these crates immediately. This is a target boundary map, not a request for a large empty scaffolding commit. First identify stable module contracts and migrate one end-to-end feature.

## 4. Migration stages

### Stage 0 — establish compatibility contracts

Before moving code:

- inventory user-visible features, settings keys, file locations, registry/protocol registrations, CLI commands, and update/uninstall behavior;
- add golden tests for existing settings files and representative user configurations;
- record the existing behavior of presets, Safe Fixes, profiles, mod extraction, and platform services;
- separate fork-owned code from inherited upstream code and third-party submodules;
- define what must remain compatible across upgrades.

**Gate:** a test suite can detect a change that loses, renames, or silently rewrites existing user data.

### Stage 1 — standardize the existing Rust boundary

Reuse the current Rust libraries instead of replacing them just to create a new architecture.

- Define a documented ABI for each library: version, input encoding, output encoding, error codes, cancellation, thread-safety, and memory ownership.
- Prefer opaque handles or caller-owned buffers for longer-lived objects. Never let a Rust allocation be freed by the .NET runtime or vice versa.
- Keep panics from crossing an \`extern "C"\` boundary; convert them to a documented error result.
- Add tests for invalid pointers/lengths, oversized input, cancellation, concurrent calls, missing native libraries, and fallback behavior.
- Make the managed fallback and the native implementation produce the same observable result where both are supported.

The current \`LibraryImport\` wrappers are a good starting point. Do not spread ad-hoc P/Invoke declarations through UI code. Keep interop in a small, testable adapter layer.

**Gate:** native libraries can be updated independently without changing user-visible behavior or destabilizing the application.

### Stage 2 — move deterministic shared logic

Start with logic that has few operating-system dependencies and can be tested using input/output fixtures. Suitable candidates include:

- settings schema validation and versioned migration;
- preset definitions, preview generation, and allowlisted Safe Fixes;
- diagnostic rule evaluation and serialization of diagnostic results;
- settings-profile import/export and compatibility checks;
- pure parts of archive/path validation that are not already covered by \`voidpkg\`.

Keep the current C# UI temporarily. It should call a Rust service rather than contain a second implementation of the same rules. Avoid maintaining duplicate C# and Rust rule engines after a migration slice has passed its parity tests.

### Initial vertical-slice pilot — Control Center presets (merged into main)

The first migration slice is the six built-in Control Center preset definitions: Balanced, Competitive, Cinematic, Laptop, Quiet, and Repair. This logic is deterministic, has no operating-system side effects, and has an existing managed implementation that can act as a parity reference.

The first merged slice added a small `native/voidcontrol` Rust library with:

- a versioned C ABI (`voidcontrol_version`, `voidcontrol_get_preset`, `voidcontrol_free`);
- stable UTF-8 input and JSON output;
- explicit status codes for invalid input, unknown presets, and caught panics;
- one Rust-owned source of preset values;
- Rust tests that compare all six output maps with the existing C# catalog and exercise the buffer ownership contract.

The desktop integration uses a small C# `LibraryImport` adapter. It validates the returned buffer size and JSON shape, releases native memory in `finally`, and falls back to the existing C# preset table when the library is unavailable. The active build path uses the Windows `native/crate.proj` mechanism. Non-Windows native packaging scripts are retained but paused.

**Scope limits:** the diagnostic engine, Safe Fixes, preset preview/application, settings persistence, and UI remain in C# in this first slice. The Rust library only supplies the immutable preset catalog. FreeBSD and unsupported build targets continue using the managed fallback. This is intentionally a pilot, not a claim that the Control Center or desktop application has already been rewritten.

**Acceptance gate — passed:** all six Rust outputs match the previous C# maps in exact-output tests; ABI invalid-input and buffer-release tests pass; Windows, Linux, and macOS desktop/package validation succeeded. The optional `macos_overlay_gui` job was skipped by its workflow condition. Missing-library fallback remains in place.

### Second vertical-slice pilot — FastFlag rule evaluation (merged into main)

The second slice moves only the deterministic FastFlag checks from the Control Center advisor into the existing `native/voidcontrol` library. The Rust function accepts a small blittable snapshot containing the three graphics API switches, gray-sky switch, texture override state/level, and total flag count. It returns a bit mask for the five existing findings.

The managed layer remains responsible for case-insensitive FastFlag lookup, string-to-number conversion, localized descriptions, report sorting, scoring, and the compatibility rule evaluator when the native symbol is unavailable. The thresholds and semantics are preserved: multiple forced graphics APIs; debug gray sky; texture override levels 0–1; more than 80 flags; and more than 250 flags, with the latter taking precedence.

Rust unit tests cover each rule and the 80/81 and 250/251 boundaries. The native ABI uses fixed-layout integer fields and has no heap allocation or third-party parsing dependency.

**Scope limits:** settings analysis, Safe Fixes, report scoring and formatting, and UI remained managed in this slice. **Acceptance gate — passed:** PR #28 was merged after its native Rust tests and the then-current desktop/package CI matrix passed. Future validation is Windows x64 only.

### Third vertical-slice pilot — boolean launcher-setting rules (merged into main)

The third slice moves eleven deterministic boolean settings checks into `native/voidcontrol`: launcher bypass, disabled FastFlag manager, disabled update checks, disabled crash reporting, software rendering, color simulation, analytics, log export, custom Roblox channel, forced reinstall, and both notification channels disabled.

The C# adapter preserves the existing default values and string parsing before passing a compact bit field to Rust. Rust returns a finding mask; localized text and report construction remain managed. Numeric settings, CPU affinity, download thresholds, and combined frame-generation/blur checks remain for the next slice. **Acceptance gate — passed:** PR #29 was merged after Windows, Linux, macOS, and package validation completed successfully. Only Windows x64 will be used for future validation.

### Fourth vertical-slice pilot — numeric Control Center rules (merged into main)

The fourth slice moves eight deterministic numeric findings into the Windows-native `voidcontrol` library: CPU affinity pinned to one logical processor, a CPU limit above the online processor count, too few or too many concurrent downloads, too many download segments, an undersized download buffer, an unusual Roblox font scale, and frame generation enabled together with motion blur.

The C# adapter keeps the original parsing contract before constructing a fixed-layout snapshot:
- CPU affinity uses the same current-culture `int.TryParse` and first space-delimited token as the previous advisor.
- Integer settings retain `NumberStyles.Integer` with `InvariantCulture`, the same per-setting defaults, and the same zero/negative handling.
- Font scale retains `NumberStyles.Float` with `InvariantCulture`; the Rust comparison preserves the previous IEEE-754 behavior for NaN and infinities.

Rust returns only a finding bit mask. Localized descriptions, values shown to the user, ordering, scoring, and report creation remain in C#. The native ABI uses a `repr(C)` snapshot with a verified 40-byte layout and no heap allocation.

**Scope limits:** the slice does not change settings persistence, application of settings, CPU-affinity operations, download behavior, or Roblox runtime behavior. It only moves deterministic analysis. An older or unavailable native library continues to use the managed compatibility evaluator.

**Acceptance gate — passed:** PR #32 passed Windows x64 native tests, C# compilation, and both Windows publish checks before merge.

### Fifth vertical-slice pilot — ordered Safe Fix evaluation (merged into main)

The fifth slice moves the allowlisted mapping from Control Center findings to safe setting changes into the Windows-native `voidcontrol` library. The current allowlist remains unchanged:

- `bypass-launcher` → `LaunchWithoutVoidstrap=false`
- `priority-realtime-legacy` and `priority-high` → `PriorityLimit=Above Normal`
- `cpu-pinned` and `cpu-over` → `SelectedCpuPriority=Automatic`
- `downloads-hot` → `MaxConcurrentDownloads=20`
- `segments-hot` → `MaxDownloadSegments=12`
- `buffer-tiny` → `DownloadBufferKb=2048`

The managed adapter sends compact finding IDs in report order. Rust returns a caller-owned sequence of setting/value IDs, preserving the first occurrence of each setting and ignoring unknown findings. No Rust allocation crosses the ABI boundary. The adapter decodes only the exact allowlisted output pairs and falls back to the previous C# mapping if the native entry point is absent or invalid.

**Scope limits:** this moves rule evaluation only. The settings preview, localized confirmation dialog, user approval, AppSettings mutation, persistence, refresh, and rollback/error handling remain in the Windows C# UI. No files, registry keys, processes, or Roblox settings are changed by the analyzer.

**Acceptance gate — passed:** PR #33 passed Windows x64 native tests, C# compilation, and both Windows publish checks before merge. Tests cover the full allowlist, output order, duplicate findings, unknown IDs, empty input, output capacity, and null pointers.

### Initial Windows platform-service slice — Roblox process controls (merged into main)

The first system-service slice introduces the Windows-only `native/voidprocess` crate and moves four existing Win32 process-control operations out of the C# Roblox process optimizer:

- `SetProcessInformation(ProcessMemoryPriority)` for the existing low/normal memory-priority values (2 and 5).
- `Psapi!EmptyWorkingSet` for the existing one-time working-set trim while Roblox is minimized and unfocused.
- `SetPriorityClass` for the existing scheduling priority selection.
- `GetProcessAffinityMask` and `SetProcessAffinityMask` for the existing CPU-affinity read, apply, and restore path.

The C# adapter passes a borrowed process handle and receives a Win32 status code. Rust never closes the handle or retains process state. The managed layer still decides the priority class, computes the affinity mask, checks the Windows processor-group boundary, verifies the applied priority, and retains the original affinity for restoration. If the native library, ABI version, or export is unavailable, the original managed operation remains as a compatibility fallback. A genuine Windows API error is returned to the caller rather than hidden by retrying the same operation through another layer.

**Scope limits:** the optimizer polling loop, process discovery, foreground/minimized checks, settings interpretation, transition grace periods, memory-limit policy and calculations, priority-boost behavior, and original-affinity capture/restoration lifecycle remain in C#. The CPU-affinity mask calculation and processor-group safety check remain managed. This slice changes only the low-level Win32 calls; it does not change when or how often the operations run.

**Acceptance gate — passed:** PR #36 passed Windows x64 Rust tests, C# compilation, and both Windows publish checks before merge. Linux, macOS, and Android implementations are not part of this crate or its validation.



### Second Windows platform-service slice — Roblox working-set limits (merged into main)

This slice moves the process-handle lifecycle and working-set quota APIs used by RobloxMemoryLimit.Apply into native/voidprocess:

- OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION).
- GetProcessWorkingSetSizeEx and SetProcessWorkingSetSizeEx.
- CloseHandle, with the handle owned and released entirely inside Rust.

The native call performs the query and optional update while holding one process handle, avoiding a query/set race caused by opening separate handles. It reports the failing operation stage separately from the Win32 error so C# can preserve the existing special handling for ERROR_ACCESS_DENIED during OpenProcess. The current C# clamping, 64 MiB minimum-floor rule, one-quarter-of-cap upper bound, logging, Hardened session state, and non-Windows system-memory handling remain managed.

The C# Win32 implementation remains as a compatibility fallback when the native library/export is unavailable. The new FFI does not pass a process HANDLE across the language boundary.

**Acceptance gate — passed:** PR #37 passed Windows x64 native tests, C# compilation, and both Windows publish checks before merge. Tests cover quota flags, floor calculation, invalid modes/inputs, and output-pointer validation.

### Windows process-optimization lifecycle hardening (merged into main)

PR #40 corrected state ownership and handoff behavior in the managed Windows Roblox optimizers. The change deliberately keeps policy and process lifecycle in C# while the low-level Win32 process APIs already moved in PR #36 and #37 remain in Rust.

- TASX captures the original Roblox scheduling priority, memory priority, and power-throttling state before changing them. If a value cannot be read, that specific change is skipped or uses an explicitly tracked legacy fallback; exact restoration is claimed only when the original state was captured.
- Successful changes are tracked independently and restoration attempts are not short-circuited by a failure restoring another property.
- The regular optimizer preserves the launch/runtime priority and original memory priority, and restores them before a live settings change hands the process to TASX.
- The Watcher coordinates this handoff only on the TASX enable edge; repeated settings reloads do not repeat it.
- CPU affinity stays active independently of TASX focus/priority tuning. Windows masks are selected from the process's original allowed CPU mask, including sparse masks, and are restored on release.
- The working-set log now describes the limit accurately as a resident-memory working-set limit, not a cap on total committed memory.

**Acceptance gate — passed:** PR #40 passed Windows x64 native tests, C# builds, and both publish tasks on its exact head before merge. The inline P2 finding about the legacy TASX full-speed fallback on Windows versions where the original power-throttling state cannot be queried was addressed, replied to, and resolved. The post-merge `main` validation and release-candidate packaging run are separate checks.

### Stage 3 — move Windows platform services

Move Windows-specific operations behind the Windows platform boundary. The first candidates are process inspection, file-system cleanup, registry and power/game-mode operations, and safe rollback for machine-level changes. CPU affinity, process priority, working-set APIs, and their native primitives have already been partially migrated or hardened as described above; higher-level policy and lifecycle remain managed for now. Do not extend or refactor Linux, macOS, or Android adapters in this phase. Keep their source code frozen and do not infer their compatibility from Windows tests.

### Stage 4 — move application orchestration and CLI

Once the core and platform services have stable interfaces, port the command-line surface and application lifecycle. Keep command names, arguments, exit codes, update channels, deep links, and user-data paths compatible where practical.

This stage should also replace the current .NET bootstrap/runtime selection path. The repository already has a Rust \`voidlauncher\`, but it currently launches the .NET application; it is not yet a replacement for the whole application runtime.

### Stage 5 — choose and prototype the Rust UI

This is likely the largest and riskiest part of a full rewrite. WPF/LibreWPF currently provides a mature UI layer, data binding, windows, dialogs, tray/overlay integrations, and a large existing interface. Rust does not provide a drop-in equivalent for these project-specific controls and behaviors.

Shortlist:

| Option | Fit for this project | Main trade-off |
| --- | --- | --- |
| **Slint** | Strong first candidate for a declarative, native Rust UI on Windows. Its \`.slint\` UI language is distinct from Rust source. | Rebuild the existing WPF/XAML controls and validate windowing, accessibility, localization, tray, overlays, and complex settings screens. Review the exact license for the version and distribution model selected. |
| **iced** | A Rust-first, cross-platform GUI library with a typed, message-driven model. | Build a representative prototype to validate complex desktop widgets, native integrations, and the level of visual customization required. |
| **Tauri** | Useful if a web UI is acceptable and Rust owns the system/backend logic. | The UI is HTML/CSS/JavaScript or TypeScript rendered in a WebView, so this is not an all-Rust UI. |

References: [Slint](https://github.com/slint-ui/slint) and its [desktop support](https://slint.dev/desktop), [iced](https://github.com/iced-rs/iced), and [Tauri architecture](https://v2.tauri.app/concept/architecture/).

Build a small proof of concept before choosing: main window, navigation, settings editor, data-bound diagnostics, modal confirmation, system tray, notifications, and one platform-specific operation. Compare startup time, memory, accessibility, localization, packaging, theme fidelity, and developer effort. Do not choose a UI framework based only on a demo screenshot.

**Gate:** the prototype can reproduce a representative slice of the existing UI on Windows x64, including navigation, settings, diagnostics, dialogs, tray/overlay behavior, localization, and the required Windows APIs.

### Stage 6 — replace the .NET shell and retire compatibility code

Only after feature parity is established:

- switch the normal release entry point to the Rust application;
- provide a migration path for existing settings and cached data;
- package and test the Rust application on Windows x64. Non-Windows builds and validation remain paused until the scope is explicitly reopened;
- remove .NET projects and interop only when no shipped feature depends on them;
- keep the previous build available as a rollback option during the transition.

Do not remove the managed implementation while the Rust implementation is still experimental or missing a platform feature.

## 5. Rules that should not be compromised

1. **No big-bang rewrite.** Migrate vertical slices: one feature, its tests, its compatibility behavior, and its documentation at a time.
2. **One source of truth per feature.** Once a Rust implementation is accepted, remove or thin the old C# implementation rather than letting both evolve.
3. **No user-data breakage.** Settings, profiles, accounts, mods, cache, protocol registrations, and update behavior need explicit compatibility tests.
4. **No unsafe FFI shortcuts.** Define ownership, lifetime, cancellation, thread-safety, and error semantics at every boundary.
5. **Windows-only active target.** Windows x64 is the only active and verified target in this phase. Existing Linux, macOS, and Android code is frozen, not validated, and not to be extended.
6. **Keep upstream attribution and license obligations.** Porting code does not erase the licenses or notices of inherited code and third-party libraries.
7. **Do not make Stable depend on the rewrite.** The current Windows release can be stabilized separately. Rust migration should be a controlled development track with its own milestones.

## 6. Practical recommendation

Proceed with a **hybrid-to-Rust migration**, with a clear end goal of a Rust desktop application:

1. Harden and document the existing Rust FFI libraries using Windows x64 as the active build and test target.
2. Make new fork-specific core features Rust-first where the module is self-contained.
3. Move shared settings/diagnostic/CLI logic behind Rust service boundaries.
4. Move Windows operating-system services and capabilities first. Defer Linux, macOS, and Android work until the Windows application and Rust migration milestones are stable.
5. Prototype Slint and iced against the real Control Center requirements; choose only after the prototype.
6. Replace the WPF/LibreWPF UI and .NET app host as the final major migration, not the first.

This direction is technically feasible and gives the fork a credible route to becoming primarily—and eventually, for its own application code, fully—Rust-based. It is not a small refactor: the UI and inherited integration surface are the dominant cost and risk. The safe decision is to start with a narrow, measurable Rust slice and preserve the current release line until parity is proven.
