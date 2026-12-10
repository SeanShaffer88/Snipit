# Quality — Snipit

Self-assessment against the Elite Software Master Prompt's quality bar.
Every claim carries its evidence state: **Verified** (checked, with the check
named), **Partial** (partly checked), or **Unverified** (not checked — never
presented as done). Updated with each release; last updated for v0.40.0 (docs sync 2026-12-09).

## Gates

| Gate | State | Evidence |
|---|---|---|
| Full build, warnings as errors | **Verified** | CI `build-and-test` on every PR and `main` push; Release configuration. |
| Full self-test suite | **Verified** | Same CI job runs `tests/Snipit.SelfTest` on windows-latest; the suite covers every headless Core module plus perf ceilings. No filtered subsets are accepted as a gate. |
| Packaging guards | **Verified** | `tests/Test-Packaging.ps1` in CI and in the release workflow: packager pins hash-checked, release asset set exact, PAF banner/icon/upgrade rule read back from the built `.paf.exe`. |
| Release verification | **Verified** | Tag-only CI-built releases; both binaries re-downloaded and hash-checked against SHA256SUMS.txt after publishing (v0.34.0, v0.35.0, v0.35.1, v0.36.0, v0.37.0, v0.38.0). |

## Engineering

| Area | State | Notes |
|---|---|---|
| Dependencies | **Verified** | Zero NuGet references in the whole tree; encoders, OCR glue and mixing are in-repo. Native surface is in-box Windows plus the bundled, hash-pinned LGPL FFmpeg. |
| Unsafe code | **Verified** | No `unsafe` blocks in `src/`. |
| Binary hardening | **Verified** | CI reads the published exe's PE header on every run (`tests/Test-PeHardening.ps1` in the publish job) and asserts the flags the binary carries: HIGH_ENTROPY_VA, DYNAMIC_BASE (ASLR), NX_COMPAT (DEP) and GUARD_CF (CFG) are all set (first measured in CI run 48241512194). A drop fails CI. This closes the P1 audit's R6 for the app exe; the flags are a property of the built file, not of the source. |
| Layering | **Verified** | Headless `Snipit.Core` (plain net10.0) holds the logic; `Snipit.App` is the Windows surface. Features are implemented as operations first, then wired to the UI/CLI. |
| Error handling | **Verified** | Typed `Failure` results, bounded diagnostics channel, settings quarantine (`.bad-<timestamp>`) instead of silent discard, a version gate with upward migrations for the settings schema (`PrefsMigrations`), atomic file writes. CI now proves the settings paths at runtime (`tests/Test-SettingsQuarantine.ps1`, PR #95, run 48365411005): a corrupt settings file and a schema-99 file are each quarantined with their bytes intact while the real app starts on defaults and completes the Print Screen cycle. The proof caught a real defect on its second run — two bad files inside one second shared one quarantine name and the second file was lost; the name now gains a suffix on collision. |
| Logging | **Verified** | Timestamped daily logs (`run-yyyyMMdd.log`; pre-rename `sharpsnip-*.log` files expire under the same retention window) with structural secret redaction in `LogPolicy.Sanitize`; hook threads never do file I/O (deferred queue). The sanitizer and the retention rule are proven headless. CI also proves the runtime side (`tests/Test-RuntimeLog.ps1`, PR #100, run 48432372857): the proof seeds expired logs under both names plus a fresh control file, starts the real app, and requires the first write to prune the expired files, keep the fresh one, and write today's log with a timestamped `[launch]` line. |
| Crash artifact | **Verified** | A fatal crash writes a local minidump beside the log (newest three kept); never transmitted. CI kills the built exe through its `--crash-test` hook — an unhandled exception after the safety nets are registered — and requires a new, non-empty dump in the log folder (run 48254725586). CI also crashes a live GUI session through the `--crash-test-gui` hook — a worker thread throws while the tray host is up and the Print Screen override is held — and requires the dump plus the switch restored from the record that session wrote (`tests/Test-CrashDumpGui.ps1`, PR #93, run 48354211445). |
| Performance budgets | **Partial** | Perf ceilings exist in the self-test for the scroll-stitch, compose, redaction and undo paths. Since v0.38.0 the app writes one `[launch]` line to the daily log at each start — startup time and working set, measured on the machine. The baseline doc holds its first measured row (CI runner, second start, PR #85); no retail-machine baseline exists yet. |
| Accessibility | **Partial** | The Settings window surface is **Verified**: `tests/Test-SettingsA11y.ps1` reads the real window through UI Automation in CI (run 48444207537) — window name, heading, section list, both pages' controls and the toggle help text all carry their names. Live regions and high-contrast fallbacks are in the code; WCAG contrast math is pinned by tests. Screen-reader behaviour of the overlay windows is **Unverified**. |
| Known large files | **Closed** | `EditorWindow` and `AppHost` are partial classes split by area since v0.37.0 (seven and six files); the split was a pure move, proven by a line-multiset comparison. |

## Privacy and safety

| Rule | State | Evidence |
|---|---|---|
| No network code | **Verified** | Source search over `src/`: no HttpClient, sockets, telemetry, analytics or update checks. The only downloads in the repo are hash-pinned tools in the release workflow. |
| Secrets at rest | **Verified** | The workflow trust key is DPAPI-wrapped (HKCU for installed copies, a wrapped file in `Data` for portable ones) and fails closed on unwrap failure. The round-trip and the fail-closed case are proven end to end in CI on the Windows runner for both stores: the installed (registry) store in `tests/Test-TrustKey.ps1` (PR #88) and the portable file store in `tests/Test-TrustKeyPortable.ps1` (PR #91), which also proves the stored file is wrapped rather than raw and that a portable run writes no trust key value to the host registry. In each proof a second process unwraps what the first stored, and a corrupt store yields a fresh key instead of a crash. |
| Host state | **Verified** | HKCU only; the Print Screen override is recorded before it is taken and restored on exit, crash, logoff, `--restore-printscreen`, `--clean` and uninstall (`pre_uninstall`). Portable copies keep state in the package `Data` folder. CI now drives the full cycle on the runner — takeover, a hard kill, `--restore-printscreen`, a second takeover, and a crash restore — and checks the Windows switch at every step (run 48339441020). CI also proves the two clean paths (`tests/Test-PrintScreenCleanPaths.ps1`, PR #92, run 48350734027): `--clean` after a hard kill hands the key back from the settings record and removes the data folder, and a WM_CLOSE exit — the installer's close path — shuts the app down on its own with exit code 0 and the key restored. CI also proves the portable-copy cycle (`tests/Test-PrintScreenPortable.ps1`, PR #94, run 48358828240): a scratch portable copy takes the key with the record verified inside its own data folder, exits clean, takes the key again, and restores through its own `--restore-printscreen` after a hard kill. CI also proves the logoff path (`tests/Test-LogoffRestore.ps1`, PR #98, run 48383060735): the proof sends the session-end broadcast messages Windows uses at logoff — `WM_QUERYENDSESSION`, then `WM_ENDSESSION` — to the running app, which now answers them with a clean shutdown, and requires a self-exit with exit code 0 and the switch restored. CI also proves the uninstall path (`tests/Test-UninstallRestore.ps1`, PR #99, run 48429833259): the proof packs the real Setup, installs silent, takes the key, hard-kills the installed copy, and runs the silent uninstall; the pre-uninstall task hands the key back and the installed program is gone. The proof first failed because the installer's `Uninstall.exe` copy carried no project config, so the task never ran; CrimsonInstall v0.15.0 fixes the copy, and this proof runs on that pin. |

## Honest gaps

- No field verification on a user machine for v0.31+; the last field-verified build is v0.30.1 (2026-12-05). CI proofs run the real app on Windows runners for the paths they name (logoff, uninstall, upgrade close, portable upgrade, Settings automation, runtime log); every other runtime claim stays **Unverified** until a real run proves it.
- No retail-machine performance baseline; the baseline doc's rows are CI-runner measurements.
- DPI awareness is set by a runtime call, not the manifest (the SDK refuses DPI keys when WinForms is referenced — documented in AUDIT.md).
