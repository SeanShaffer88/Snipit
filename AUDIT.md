# Audit — current state v0.40.0 (published; runtime unverified)

Snapshot 2026-12-10, repo at v0.40.0 plus the proof batches merged after the
release (main `c5bd888`, through PR #105). This header is the only part of this
file that tracks the present; everything from *Audit — v0.2.0* down is the historical
per-version record, kept as written at the time.

## What is verified, and how

| Area | State | Evidence |
|---|---|---|
| Build | **Verified** | CI `build-and-test` on every PR and `main` push: Release build with warnings-as-errors, full self-test suite, CLI smoke checks. |
| Self-tests | **Verified** | The suite runs in CI on Windows; it covers every headless Core module plus the command catalog, tray geometry, editor transforms, undo budget and the perf ceilings. |
| Packaging | **Verified** | `tests/Test-Packaging.ps1` runs in CI *and* in the release workflow: the CrimsonInstall and PortableApps.com Installer pins must match their releases' asset digests, the release asset set is exactly Setup.exe + `SnipitPortable_<version>.paf.exe` + SHA256SUMS.txt, and the PAF build script must brand the installer builder package and read the built `.paf.exe` back (banner hash, icon frame, upgrade rule) before a release can pass. |
| Release | **Verified** | v0.40.0 published 2026-12-09 by the release workflow — every step succeeded, including the PAF read-back preflight. `releases/latest` → v0.40.0. |
| Release artifacts | **Verified (re-downloaded)** | `Snipit-v0.40.0-x64-Setup.exe` 156,178,667 B, `sha256:9fa7b136…`; `SnipitPortable_0.40.0.paf.exe` 98,777,924 B, `sha256:a94090f6…`. Both re-downloaded after publishing; hashes match SHA256SUMS.txt. |
| PAF banner in the shipped file | **Verified (in artifact)** | The `$PLUGINSDIR\modern-wizard.bmp` extracted from the shipped v0.40.0 `.paf.exe` is byte-identical to `packaging/paf-banner.bmp` (sha256 `1a75cf61…`). In v0.35.0 the compiled banner was the PortableApps default — the installer wizard deletes tree-side bitmaps; v0.35.1 brands the builder package's own `App\installer` slot instead and the release preflight proves the result in the built file. |
| PE hardening of the shipped exe | **Verified (in artifact)** | The `Snipit.exe` apphost inside the shipped `.paf.exe` carries ASLR (DYNAMIC_BASE), DEP (NX_COMPAT) and CFG (GUARD_CF, with a load config). |
| Setup running on Windows | **Partial** | Packed by CrimsonInstall v0.15.0. CI now runs the real Snipit install, uninstall and upgrade-close end to end on the runner (`tests/Test-UninstallRestore.ps1`, `tests/Test-UpgradeClose.ps1`). A field run on a user machine has not happened. |
| **Closing a running copy on upgrade** | **Verified** | CI proof `tests/Test-UpgradeClose.ps1` (run 48436375439): the packed Setup ran over the running installed copy; the copy ended on its own with exit code 0 and handed the Print Screen key back; the reinstall succeeded. |
| Portable runtime (install, upgrade keeping Data, residue) | **Verified** | CI proof `tests/Test-PortableUpgrade.ps1` (run 48441003806): the package layout ran in place, the whole program side was replaced, and the Data folder (trust key, settings, a marker file) survived unchanged. The proof found a real defect first: the data-root rule missed the package layout when the program path ended in a separator, so the shipped portables v0.35.0–v0.40.0 wrote settings and logs to the host profile. The rule is fixed on main, a headless test covers the real path shape, and the fix ships in the next release. |
| The app itself (capture, editor, recorder, OCR, tray) | **Unverified for 0.31–0.40.0 outside CI** | CI runs real parts of it on the runner: full-screen captures written in five formats and to the clipboard (§4.5, §6), the tray host's start, single-instance hand-off and clean exits, and the Settings and editor windows read through UI Automation. Interactive capture (overlays, pickers), recording and OCR have not run anywhere. The last field-verified build is **v0.30.1** (owner, 2026-12-05). |

## What changed since the last verified build (v0.30.1 → v0.40.0)

- **0.33.0** — editor object model (select/move/resize/delete annotations, `Tab` cycling, per-gesture undo), `Ctrl`+wheel zoom and middle-drag pan with `ZoomPlan`, off-thread flattening, tray panel replacing the long menu, byte-budgeted undo (`UndoBudget`), OCR engine released when idle, per-window UIA hover cache, source-generated settings/CLI JSON, perf guards in the self-test, publish-size guard in CI.
- **0.33.1** — the tray panel fits the screen: one narrow vertical card column (456 × 698 DIP), height from its content instead of a fixed 550 DIP body, placed inside the monitor work area, scrolls only if the screen cannot hold it. Geometry bugs fixed in `TrayOverlayLayout` (tile margins and card border were not counted).
- **0.33.2** — setup packed by CrimsonInstall **v0.13.0** instead of v0.7.1: close-running, the one-installer lock, atomic install/upgrade rollback and registry rollback on uninstall, `--verify --repair-if-needed`, components, task phases, high contrast. `close_running = true`. `ShutdownSignal` added to the app. `tests/Test-Packaging.ps1` added so the pin cannot rot again.
- **0.33.3** — **Exit** added to the tray menu as its footer row, after a separator.
- **0.34.0** — the P1 discovery audit's top-7 batch: `ScrollStitch.FindOverlap` probes a few rows before a full compare (equivalence + timing ceiling in the self-test); wheel scroll capture grows a reusable buffer (`ScrollBuffer`) instead of re-copying per strip; recording reuses frame buffers and the WGC readback caches its staging texture and wrappers; the uninstaller runs `Snipit.exe --restore-printscreen` first (`pre_uninstall` task); log lines are redacted structurally (`LogPolicy.Redact`); the workflow trust key is DPAPI-wrapped with legacy migration; hook-callback failures log through a deferred queue instead of doing file I/O on the hook thread; the duplicate WCAG contrast math is one implementation.
- **0.35.0** — the portable zip is replaced by a real PortableApps.com package (`SnipitPortable_0.35.0.paf.exe`): package-side upgrade keeps `Data`, the app resolves its portable data root to the package `Data` folder, the portable trust key is a DPAPI-wrapped file in `Data`, and installer + launcher icons match the program icon.
- **0.35.1** — the PAF installer's custom banner actually lands: the build brands the installer builder package's own bitmap/icon slots (the wizard deletes tree-side bitmaps) and the release preflight reads the built `.paf.exe` back — banner hash, icon frame and upgrade rule must match before the release can pass.
- **0.36.0** — WASAPI capture is event-driven (`AUDCLNT_STREAMFLAGS_EVENTCALLBACK` + a buffer-ready event the capture thread waits on) instead of a 5 ms sleep-poll, and the silent `catch` blocks now log; a fatal crash writes a local minidump (`crash-<timestamp>.dmp`, newest three kept, `CrashDumpPlan` in Core) beside the log — nothing is transmitted; `QUALITY.md` and `PARITY.md` added at the repo root.
- **0.36.1** — selected text stays readable: the captured-text window's opaque highlight hid the selected words (the framework ignores `SelectionTextBrush` under adorner rendering, which the app never turned off). The project file now sets the non-adorner rendering switch and the highlight is translucent in the theme and the window. Merged on its own, then shipped inside 0.37.0 — there is no standalone 0.36.1 release.
- **0.37.0** — all windows are real windows: each shows a taskbar button and screenshot tools can capture each window alone (the capture overlay, the countdown chip and the tray popup are unchanged — they exist only during a capture or as a popup). `EditorWindow` and `AppHost` are split into partial-class files by area; the split is a pure move, proven by a line-multiset comparison against the originals.
- **0.38.0** — the app records one launch measurement: a `[launch]` line in the log at each start holds the time to ready and the working set, measured on the machine (`LaunchRecord` in Core, format pinned by the self-test). CLI runs write no line.
- **0.39.0** — settings files gain a migration path: the schema version is checked at load, a step list upgrades an old file in order, a renamed setting keeps its value, a file from a newer build is kept safe and never overwritten, and a successful upgrade keeps a backup. `docs/PERFORMANCE_BASELINE.md` added, naming the launch measurement method.
- **0.40.0** — the CI-proof release: the publish job measures a real launch of the shipped build and checks the shipped exe's PE flags; CI proofs cover the trust key store (installed and portable), the crash dump path (plain and in a live GUI session), the Print Screen restore paths, the settings safety paths, and the single-instance hand-off. Daily logs are `run-yyyyMMdd.log` now. The portable build uses the shared DevTools build tools at a pinned commit.
- **After 0.40.0 (unreleased)** — the app ends clean on a Windows logoff or shutdown (the session-end messages run the clean shutdown, not only the process-exit net); the CrimsonInstall pin moved to v0.15.0, whose uninstaller copy now carries the project config so the pre-uninstall task runs; CI proofs cover the logoff path, the uninstall path, the runtime log, the upgrade close path, the portable upgrade path, and the Settings automation surface; the portable data-root defect above is fixed. A later batch (PR #105) proves the still-image encoders, the clipboard formats and the editor automation surface, names the editor's zoom chips and stroke width box for screen readers, and adds a `--editor-test FILE` proof hook; the publish job now records cold and warm launch rows.

## Release v0.33.3 assets

| Asset | Size | SHA-256 |
|---|---|---|
| `Snipit-v0.33.3-x64-Setup.exe` | 156,164,165 B | `232f69fa6b2c976ff99fb18932a04abcd6110c61b1ab4c7efbdd4fd75bfb1491` |
| `Snipit-v0.33.3-x64-Portable.zip` | 155,372,754 B | `813403b1f3a0470aa0b08dedbc09caaac06acb354edc8391ff7cd4d76fb0babe` |
| `SHA256SUMS.txt` | 195 B | `81a5e16f21ccbe8bfae473d62c268cc5c4ad9f2493a771bc11c3b016d74cde04` |

These are GitHub's stored digests for the uploaded assets. They were **not** downloaded and
re-hashed here: `release-assets.githubusercontent.com` is outside this environment's network
allowlist. Verify with `Get-FileHash <file> -Algorithm SHA256` before running the setup.

## To promote this to "verified"

The owner runs the shipped build on Windows and records, for v0.33.3:

1. Install over a running copy — `Snipit-v0.33.3-x64-Setup.exe --install --silent` — and confirm Snipit closes, the tray icon goes, and the install succeeds without a "file in use" failure.
2. The tray panel opens as a narrow column that fits the screen with no tile cut off (0.33.1's fix).
3. A capture, the editor's select/move/resize/undo, and one recording still work (0.33.0's changes).
4. **Exit** at the bottom of the tray menu quits, the tray icon goes, and the process ends (0.33.3).
5. Uninstall removes the app, the shortcuts and the Run entry.

Then replace this header with *v0.33.3 (verified)* and the date.

---

# Audit — v0.2.0 (blueprint v2 + roadmap phase 1 slice)

Evidence labels: **Verified** (run and checked), **Partial** (compiled, reviewed, not run), **Unverified** (not run, depends on real Windows), **Not implemented**.

## What was actually done
- Compiled for `net10.0-windows10.0.19041.0` (cross-build on Linux): 0 errors, 0 warnings, warnings-as-errors on.
- Ran the self-test project: 80 passed, 0 failed (Linux).
- **Nothing in the Windows layer has been executed.** No overlay, hook, UI Automation, capture, clipboard or editor code has run on a real machine.

## Blueprint coverage

| Blueprint item | State | Evidence / note |
|---|---|---|
| §1 state machine | Verified (logic) | `AppStateMachine`, tested; router uses it |
| §1.1 Per-monitor V2 DPI | Pending native transition proof | The executable manifest selects PMv2 before WPF startup; synchronous native display, window and capture coordinate queries use a restoring PMv2 thread scope. The WPF-owned entry point intentionally suppresses only the WinForms manifest recommendation (WFO0003). Read-only geometry tests compare display bounds with physical display modes. Bidirectional live DPI/resolution capture and mixed-monitor acceptance remain separate. |
| §1.2 hotkeys | Changed by owner direction 2026-11-13 | All configurable hotkeys removed. Print Screen is the only global hotkey (`RegisterHotKey`, unconditional, failure logged only); the Windows Snipping switch is forced off while Snipit runs and restored on exit. Nothing to configure means no conflict errors can exist. Runtime Unverified. |
| §1.3 UIA pre-warm | Partial | STA worker touches `RootElement` at start |
| §1.4 D3D11 / WGC pre-warm | Partial | At startup a background thread creates the process-shared D3D11 device and pulls one throwaway frame through the full WGC pipeline (`WgcCapture.Prewarm`), so the first user capture is served warm; the shared device replaces per-capture device creation, and any capture failure drops the cache (that capture falls back to GDI, the next builds a fresh device). Runtime effect Unverified — no Windows machine has measured the warm/cold difference yet. |
| §1.5 monitor cache + WM_DISPLAYCHANGE | Partial | message-only window refreshes cache |
| §1.6 prefs | Verified (logic) | load/save/quarantine tested |
| §2 mode menu, per-monitor overlays | Partial | WS_EX_LAYERED/TOPMOST/TOOLWINDOW (+TRANSPARENT, NOACTIVATE) |
| §3A element picker | Partial | 50 ms sampling, 1 s UIA budget, tree navigation, region fallback |
| §3B region picker | Partial (geometry Verified) | handles, move, resize, snap, loupe, double-click |
| §3C window picker | Partial | extended frame bounds, client toggle |
| §3D full-screen picker + instant hotkey | Partial (target/stitch logic Verified) | |
| §3D.4 delay + countdown chip | Partial | chip excluded from capture, Esc cancel, logic tested |
| §3D.5 / §4.2.1 stitching | Verified (geometry) / Unverified (pixels) | placements, gaps, mixed DPI tested on paper-geometry; BitBlt untested |
| §3D.6 display change mid-countdown | Partial | re-enumerate, fall back to primary monitor |
| §4.5 clipboard PNG + DIB | Verified (CI) | `tests/Test-ClipboardFormats.ps1` (run 48460519936): after a real capture, with the capturing process gone, the clipboard held "PNG" (signature checked, decodes at the capture size) and CF_DIB (BITMAPINFOHEADER of the capture size, 32 bpp, full pixel data). The writer places CF_BITMAP; Windows synthesizes the CF_DIB from it. |
| §5 editor | Partial | all listed tools except Share (see Deviations) |
| §6 export | Verified (CI) | `tests/Test-ExportFormats.ps1` (run 48460519936): a real capture written as PNG, JPEG, BMP, GIF and TIFF; each file carries its signature and decodes at the monitor size (1024x768 on the runner) in WIC and GDI+; the atomic write leaves no temp file. PDF, APNG and TGA writers are logic-Verified only. |
| §11 threading | Partial | UIA on STA thread, overlays on UI thread |
| §11 watchdog 60 s | Partial | |
| §11 security / privacy | Partial | no network code, no UIA tree persisted, SetWindowDisplayAffinity on overlays and chip |
| §11 accessibility | Partial | keyboard-only flow, high-contrast mode, UIA live regions on hint and countdown. The Settings window (run 48444207537) and the editor window (`tests/Test-EditorA11y.ps1`, run 48460519936) are read through UI Automation in CI: every button and box carries a name and help text. The editor's colour swatches are not exposed to UI Automation (mouse only). Screen-reader behaviour of a non-activating window is unverified |
| §13 acceptance criteria (latency, ±1 px, Chrome/VS Code/etc.) | Unverified | see docs/TEST-PLAN.md |

## Added after the blueprint (v0.2)
| Item | State | Note |
|---|---|---|
| Active-window capture | Unverified | `GetForegroundWindow` + extended frame bounds; refuses Snipit's own windows; no check for fullscreen/exclusive apps. Reached from the menu's Window mode (its hotkey was removed 2026-11-13 with all configurable hotkeys) |
| Repeat-last capture | Unverified | the rectangle persists in settings (sanitised on load, clipped to the current desktop on use) — still not run on Windows. Its hotkey was removed 2026-11-13 |
| Default hotkeys Win+Shift+W / Win+Shift+R | Removed 2026-11-13 | Owner direction: no configurable hotkeys at all — on his machine both keys are owned by another program, which made every Settings save carry a conflict warning. Print Screen is the only hotkey now |

## Deviations from the blueprint
1. **Capture uses GDI BitBlt only; Windows.Graphics.Capture is not implemented.** WGC needs D3D11 interop and a frame pool; it was left out of v0.1 rather than shipped untested. Effects: no DRM-aware black-region detection (protected windows may capture as black without a warning), no HDR "converted" badge, hardware-accelerated or exclusive-fullscreen content may not capture. Planned for Phase 1.
2. **MSAA fallback is reduced to window-bounds detection.** If `AutomationElement.FromPoint` fails, the picker reads the window rectangle and then switches to the region picker, as §3A.3 requires for opaque apps.
3. **Own-overlay hit test.** Overlays are click-through, but if UIA still returns an overlay element, the picker finds the real window by z-order and walks down to the child under the cursor. Unverified.
4. **WebP export not implemented.** WPF has no WebP encoder; adding one needs a package, which the charter forbids without approval.
5. **"Share" button is "Reveal"** (save, then show in Explorer). The Windows share sheet needs WinRT interop; deferred.
6. **Esc behaviour.** Esc inside a picker returns to the mode menu (§3A/§3D.3); Esc in the menu ends the session (§1). §13 says "Esc from any picker returns to IDLE". Both are honoured in the sense that no hook, timer or overlay survives; pressing Esc twice reaches Idle. Right-click behaves like Esc. Print Screen pressed again while the toolbox is open cancels the session outright (no capture), and the countdown chip is destroyed before the capture starts; the overlays are hidden and closed before the heavy clipboard/save work — the interface is gone as soon as the capture is done. Runtime Unverified (the Windows layer has not run on hardware).
7. **Overlays are not re-shown after capture** (§4.6). A toast appears; the editor never opens after a capture (owner direction, 2026-11-13 — it remains for deliberate opens from the capture history only).
8. Captures default to the user's Pictures folder. Earlier versions used `Pictures\SharpSnip`.
9. **Hotkey hook scope.** Keys pressed with Ctrl/Alt/Win held are never swallowed so system shortcuts keep working; all other keys (except bare modifiers) are swallowed while a picker is active.
10. **Loupe needs OS-level capture exclusion.** On Windows older than 10 2004 the region picker runs without the magnifier.

## Known limitations
- Elevated (administrator) windows: UI Automation from a non-elevated Snipit is blocked by UIPI, so those apps fall back to region mode.
- Per-pixel correctness at the seam of mixed-DPI monitors is untested.
- WPF windows moved across monitors with different DPI can be resized by the framework; the overlay re-applies exact physical bounds in `OnDpiChanged`. Unverified.
- CI workflow exists locally (unreleased commits) but is not live until pushed; workflow files on this account have needed browser-side approval.
- Overlay colours are neutral (accent #2D9CFF). Conformance to the TesselGUI standard is **pending Sean's confirmation**; no mockups were made (standing instruction).
- No automated tests exist for the Windows layer.

## Charter checks
| Rule | State |
|---|---|
| No external packages | Met (0 packages) |
| No secrets, no network | Met (no network APIs referenced) |
| No `unwrap`-style crashes; errors at boundaries | Partial: every hook handler and session is wrapped; unhandled UI exceptions are logged, not shown |
| Local timestamped logs | Met |
| Atomic writes | Met (settings, images) |
| Window size/position persisted and validated against monitors | Editor only (the only resizable window) |
| Tooltips on interactive controls | Met in editor and settings |
| Remember window geometry on display change | Partial |

## Unreleased additions (v0.8.0)

- Workflows (Core `WorkflowPlan`, App `WorkflowRunner` + manager window, **Verified (logic)**; runtime Unverified): local after-capture/after-recording step chains. Steps are data (spec lines), sanitized and capped in Preferences; external programs run without a shell and only when a workflow names them — no new ambient execution surface.
- APNG (Core `ApngWriter` + `Crc32`, **Verified (logic)** against the PNG/APNG chunk rules): streaming writer, frame count patched on close like the WAV writer; interval captures and still exports both route through it.
- Recording output size (Core `RecordingSize`, **Verified (logic)**): height-capped, never-upscale target shared by the MP4 transcoder profile and the GIF sink.
- FFmpeg bundle (**dependency, owner-approved 2026-11-13**): the release workflow downloads one pinned LGPL shared build (pin + SHA256 in `tools/ffmpeg.json`), verifies the hash, and ships ffmpeg.exe + DLLs + LICENSE.txt under `ffmpeg/` in both assets; THIRD-PARTY-NOTICES.md states the license, source and replacement rights. Presets (Core `FfmpegPlan`, **Verified (logic)**) use only encoders present in an LGPL build — a test pins the absence of libx264/libx265; H.264 goes through Windows' MediaFoundation encoder. Runtime Unverified (exports have never run here). **Exit sketch:** delete the workflow step, the `ffmpeg/` lookup falls back to the Settings override, and export reports FFmpeg missing — every other feature is untouched. Cost of the dependency: the payload adds 165.5 MB uncompressed to both release assets.

## Unreleased additions (after v0.6.1)

- Recording (`WgcStream` + `ScreenRecorder` + `--record` CLI + tray Recorder window; planning math in Core `RecordingPlan`, WAV writing and PCM mixing in Core `WavWriter`/`PcmMix`, **Verified (logic)**): **compile-verified only — runtime Unverified** until the owner records a clip on Windows and plays the MP4 back. An unconsumed frame is dropped rather than queued, so a slow encoder lowers the effective frame rate instead of growing memory. Region recording rides the pixel path (readback + crop, throttled to the target rate) while full monitors ride GPU surfaces; the window's region option records a rectangle — picked fresh with its "Pick region…" button (remembered across runs) or falling back to the last capture rectangle; a freehand-shaped recording region is not built. Monitor/crop resolution is Core `RegionCrop`, Verified (logic). Audio: WASAPI loopback (system) + default mic, each to its own WAV, mixed at Stop by streaming (chunked reads, on-the-fly resample — Core `WavReader`/`PcmResampler`, Verified (logic) as sample-identical to the whole-array mix, so long recordings no longer load whole tracks into RAM) and muxed using the exact bundled LGPL FFmpeg, copying the already-encoded video packets and encoding stereo AAC with audio padded/trimmed to video length. The former second MediaComposition encode failed independently on a synthetic file-only fixture (0xC00D6D60). Corrected WASAPI IUnknown out-interface metadata and the standard 22-byte WAVEFORMATEXTENSIBLE descriptor; unsupported, missing or unfinished tracks are reported and excluded. A failed mux keeps the silent video with an explicit warning instead of losing the recording. File-only mux proof independently decoded real stereo test tones and matched all 20 original video packet hashes/timestamps; actual native endpoint and audio-over-screen qualification remains separate. Audio/video start skew is tens of milliseconds, not sample-synced. Pause/resume (Recorder window button, both recorders): frames drop while paused and later timestamps shift by the paused span (Core `PauseClock`, Verified (logic)); the audio captures close a segment file per pause and reopen on resume, the segments joining back into one track at Stop (Core `WavConcat`, Verified (logic)) — so paused time is absent from audio and video alike; the runtime path is Unverified like the rest of recording. The 0.49.0 candidate records the screen without camera access. GIF recordings (`GifRecorder`) share the pixel path and quantise through WPF like the interval GIF sink; the draw-on-screen overlay is a plain topmost window, so captures and recordings include it by construction.
- Windows.Graphics.Capture stills backend (`WgcCapture`, raw COM interop, no packages): **compile-verified only — its runtime is Unverified** until the owner captures something GDI blacks out (DRM video, a game) and confirms the picture, plus a normal capture to confirm no regression; the log names the serving backend on every capture. Frame assembly uses Core `PixelBlit`, **Verified (logic)**. GDI remains the automatic fallback, including when a WGC frame arrives entirely black. Deviation noted: the session's border-suppression property is not in the 19041 SDK contract this project targets, so it cannot be set; for full-monitor items the border overlay sits on the screen edge, outside the captured frame. This closes REVIEW.md's P0 in code, pending the field verdict.

## v0.6.1 additions (compile-verified on Linux only; not run on Windows)

- Owner-directed fixes from his v0.6.0 field captures, all compile-verified only: Print Screen takeover is the default and self-applies at startup when it was never applied (prior value recorded first, same machinery as the Settings path); the unset output folder resolves to the OS Pictures folder (`OutputNaming.ResolveFolder` contract updated, logic **Verified**); Settings Cancel/Esc close the modeless window explicitly (root cause: `IsCancel`/`DialogResult` are inert without `ShowDialog`); the Settings window is themed to TesselGUI revision 2 tokens (`TesselTheme`, values copied from the standard's `docs/tokens.json`) — its two XAML control templates are XML-validated here but only render on Windows, so the theme itself is Unverified until the owner's next look. Noted from the same captures, pre-existing and unchanged: a Settings Save is rejected while any hotkey conflicts (his Win+Shift+W / Win+Shift+R are owned by another program), so an in-Settings change cannot persist until those two are reassigned — the startup takeover apply does not depend on it.

## v0.6.0 additions (compile-verified on Linux only; not run on Windows)

- Mode bar (owner-picked design A, from rendered mockups): `ModeBarLayout` (bar geometry + hit-testing in device-independent units) is **Verified (logic)**. The overlay rendering (`OverlayWindow.SetModeBar`: tab attached to the top edge of the cursor's monitor, slides in over 180 ms, hover states, high-contrast variant, screen-reader names with keys) and `MenuPicker` click/hover dispatch are compile-verified only. The text HUD menu is gone; all keys (E/R/W/S/F/D/C, 1..9, Space, Esc, right-click) behave as before, and the bar's Full screen button means "this monitor" (all monitors stays on F).
- Theme: all four `TesselTheme` windows (Settings, Recorder, Workflows, Export) conform to TesselGUI revision 3 (Carmine, standard v2.0.0) as of v0.10.0 — token values copied from the standard's `docs/tokens.json` (charcoal surfaces, Carmine accent/action family); token conformance is Verified by inspection against the published standard, the rendering itself is Unverified until the owner sees it on Windows. The capture overlay/mode bar keep their owner-picked design A colours (see the overlay note above).
- Print Screen override (owner direction, 2026-11-13; replaces the old optional takeover and its `PrintScreenPlan`): unconditional and not a setting. At startup the app records the Windows switch's original state once (`PrintScreenKey` reads HKCU\Control Panel\Keyboard\PrintScreenKeyForSnippingEnabled — including "value absent" — into settings with a recorded flag, kept across runs so a crash cannot corrupt the record) and writes the switch off; Print Screen is registered as the menu hotkey. A graceful exit restores the recorded state and clears the record, so the next start records fresh; `--clean` restores from a leftover record. The record's persistence/clamping is **Verified (logic)**; the registry/runtime path is compile-verified only; TEST-PLAN.md has the manual rows.
- Hide tray icon (tray menu): sets `ShowTrayIcon` off and hides the icon; a second launch signals the running instance over a named event to restore the icon and open Settings. Compile-verified only.

## Field verification — 2026-11-13 (owner's machine, v0.5.0 release build)

- SEAN ran the shipped v0.5.0 and reports: "Everything works." His captures show the tray context menu with every entry (including Scrolling capture) and the hotkey-conflict notification — Win+Shift+W and Win+Shift+R were already owned on his machine, and the app said so plainly instead of failing silently. The Windows layer is therefore no longer never-run: startup, tray icon and menu, notifications, and hotkey registration are field-observed working. The TEST-PLAN manual rows were not re-run one by one; the deep rows (scrolling capture end-to-end, OCR accuracy, idle memory) still stand as listed there.

## v0.5.0 additions (compile-verified on Linux; the build was field-run 2026-11-13 — see Field verification)

- Editor whole-image adjustments: `PixelAdjust` (invert, grayscale, brightness/contrast, flips, 90° rotation on raw BGRA buffers) is **Verified (logic)** — exact byte expectations including luma values, clamping, rotation provenance and argument validation. The editor wiring (`TransformBase`: flatten → BGRA convert → op → base swap through the shared `BaseEdit`, so Undo restores base + annotations) is compile-verified only. Brightness/contrast has no editor control yet.
- Editor Redact: `Redactor` detectors (URL/email priority claiming, Luhn-validated cards, octet-validated IPv4, phone shapes, token shape = long + letters + digits) and span→word-box mapping are **Verified (logic)**, including the split-email case (OCR engines often break an address at the '@'; the detector tolerates one space either side). Boxes land in the editor as ordinary undoable annotations. The editor wiring is compile-verified only.
- Editor Copy text (OCR): `OcrText` reading-order assembly is **Verified (logic)** (line grouping by median-height tolerance, ordering, blank filtering). The WinRT call site (`OcrService`: PNG hand-off to BitmapDecoder, OcrEngine from user profile languages) is compile-verified only; recognition quality is the OS engine's and varies with installed language packs.

- Scrolling capture: `ScrollStitch` (strip planning, composition, overlap detection) is **Verified (logic)** — pixel-provenance tests reproduce a source image exactly from overlapping strips, and the plan/anchor/edge cases are pinned. The app layer (`ScrollCapture`: ScrollPattern driving, wheel injection via SendInput, focus handling) is compile-verified only; TEST-PLAN.md has the manual rows. Known design limits: fixed-position headers inside a scrolled page will repeat in the wheel path (the pattern path is exact); a page that reflows while scrolling can misalign strips.

## v0.25.1 changes (compile-verified on Linux; not run on Windows)
- Core `WorkflowTrust` keyed with HMAC-SHA256: **Verified** by self-tests (blank-with-launch rejected, other-key rejected, legacy hash rejected, empty key rejected). `TrustKey` (HKCU) is **Unverified** on Windows. If the registry is unavailable the key is random per run, so settings read as changed (fails closed).

## v0.25.0 additions (compile-verified on Linux; not run on Windows)
- Callout and Stamp are editor UI only (WPF shapes on the annotation layer); no Core change, so no new self-test checks (484). **Unverified:** bubble layout, tail alignment, long-text wrapping (capped at 360 px), glyph rendering (Segoe UI Symbol). The bubble's top-left, not the tail tip, sits at the click.

## v0.24.0 additions (compile-verified on Linux; not run on Windows)
- Core `HueShift` and `ColorBalance`: **Verified** by 7 self-test checks (identity, wrap, green-dominant at 120 degrees, grey and alpha preserved, clamps). Hue uses the common Rec.601 rotation matrix, an approximation, not a perceptual HSL rotation. Dialog: Unverified. No live preview; apply, look, Undo.

## v0.23.0 additions (compile-verified on Linux; not run on Windows)
- Core `LoupeView.Zoom`: **Verified** by 5 self-test checks. Editor Magnify tool (`ImageBrush` with a relative viewbox): **Unverified**. Zoom fixed at 2x. Assumes the capture bitmap maps 1:1 to layer units (96 dpi), as the rest of the editor does.

## v0.22.0 additions (compile-verified on Linux; not run on Windows)
- Editor Spotlight tool (`CombinedGeometry` Exclude over the layer, 55% black). UI only, no Core change: **Unverified**. Dim strength is fixed. Window MinWidth raised to 960 (1020 from v0.23) so the tool cells fit.

## v0.21.0 additions (compile-verified on Linux; not run on Windows)
- Core `Saturation` and `Sharpen`: **Verified** by 9 self-test checks (identity, grey, clamp, flat/edge, alpha, bad input). Editor menu items: Unverified (not run). Sharpen strength (0.8) and colour step (±30%) are fixed guesses, not tuned by eye.

## v0.20.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- Editor chrome restyled (`EditorChrome`): icon tool cells, key hints, swatches, slider, dark menus, status bar, themed dialogs. Build 0 warnings, 463 self-test checks pass (no Core change).
- **Unverified:** every pixel of it. XAML control templates are parsed at runtime (`XamlReader`), so a template typo would only show when the editor opens. High Contrast variant and hotkeys likewise not run.
- Removed Apply B/C sliders; Brightness / contrast is now a dialog.

## v0.19.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- `AreaMask` bounds and masking are self-tested. The Region picker's A and Backspace keys, the extra overlay outlines and the dim holes are Windows-layer code that has never run on hardware. Multi-area works within one capture; there is no scrolling or freehand variant, and a delay countdown re-resolves only the single-area case.

## v0.18.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- `ImageCut` strip removal and the drag-to-band decision are self-tested. The tool's drag feedback and the swap-in through `TransformBase` are unverified on hardware. One strip per drag; no zigzag or torn join along the seam.

## v0.17.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- `EffectSettings` and the new preference clamps are self-tested, including that automatic values equal the old hard-coded ones. The Effects… dialog (validation messages, save on OK) is unverified on hardware. Settings apply to all four effects at once; there is no per-side choice for Torn/Wave.

## v0.15.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- `EdgeEffects` pixel math is self-tested (size, depth limit, determinism, side selection, transparency). The editor buttons are wired through the existing `TransformBase` path and are unverified on hardware. Effects cut all four sides at a fixed depth; there is no per-side or depth setting yet.

## v0.14.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- Movable mode bar: placement math and grip hit-testing are self-tested; the live drag (hook move events, per-monitor DPI, save on release) is unverified on hardware.
- Known limits: the bar slides along the top edge only (no side or bottom docking), and stays on the monitor under the cursor when it opens; the stored fraction applies to every monitor.

## v0.13.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- Mode bar restyle (`ModeBar.cs`, `OverlayWindow.SetModeBar`, `ModeBarLayout`): visual only. Hit-testing math is covered by the self-tests; rendering, the drop shadow, the High Contrast look and icon legibility at 100-200% scale are unverified on hardware.
- Known gaps: the bar has no keyboard focus ring because it is not tabbable (keys are direct hotkeys); there is no persistent selected state because choosing a tool leaves the bar.

## v0.12.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- `ColorFormat` and `ImageFrames` (border, shadow) are **Verified (logic)**: exact bytes, margins, clamping, determinism and the opacity-0 and transparent-image cases are in the self-test.
- Colour picker overlay, magnifier, key handling, clipboard text and sampling a desktop snapshot taken before the overlays open are **unverified on hardware**. The colour comes from the capture backend, so HDR or colour-managed displays may differ slightly from what the eye sees; there is no HDR handling.
- Editor Frame / Shadow buttons use fixed proportions (border ≈ 1/60 of the short side; blur ≈ 1/40, 4-24 px, offset about half the blur plus 2); no dialog yet. Shadow on a JPG flattens to black.

## v0.11.0 additions (compile-verified on Linux against .NET 10; not run on Windows)
- Print Screen recovery: `PrintScreenKey.Restore` / `RestoreFromFile`, ProcessExit and UnhandledException hooks, `--restore-printscreen`, tray item. Logic is simple but **unverified on hardware**; a hard kill (Task Manager, power loss) still skips every hook, so `--restore-printscreen` and the next clean exit are the only recovery there.
- Recorder mux fallback and the "keep the raw video" path: **unverified** (needs a forced mux failure).
- Accessibility: contrast ratios are **Verified (logic)** by the self-test; UIA names, High Contrast mapping and the text-box focus ring are **unverified** — need a Narrator pass and a High Contrast theme pass.
- Workflow trust: `WorkflowTrust`, `CliArgs`, `WorkflowPlan.ExpandArgs/QuoteArg`, `LogPolicy` are **Verified (logic)**. A blank hash is accepted, so a config planted *before* the first run is not caught.
- .NET 10: builds with 0 warnings; WGC/WinRT interop behaviour on .NET 10 is **unverified at runtime**.

## v0.4.0 additions (compile-verified on Linux only; not run on Windows)
- PDF export: `PdfWriter` is **Verified (logic)** — structure, xref offsets, stream length and Flate round-trip are self-tested, and a sample file was verified with Poppler (`pdfinfo`: title/page size; `pdfimages`: embedded image extracted pixel-exact; a `pdftoppm` page render resamples and is not pixel-exact on noise, which is a renderer artifact, not a file defect). The WPF BGR→RGB call site is compile-verified only.
- CI workflow added (windows-latest, build + self-test) — **not yet live**: it takes effect on push, and workflow files on this account have previously needed a browser-side approval.
- Reliability bundle: repeat-last persistence, unique auto-save names, single-buffer capture pixels (`CapturePixels`, byte-tested against the previous algorithm's semantics), and 30-day log retention — all **Verified (logic)**; their Windows call sites are compile-verified only.
- Animated GIF (interval runs): the Core `GifWriter` is **Verified (logic)** — the self-test decodes its output with an independent test-side decoder (structure, delays, loop block, pixel round-trips incl. dictionary-growth/clear cases), and a sample file was additionally decoded pixel-exact by Pillow (frames, 2 s delays, loop-forever). The WPF quantisation step (`FormatConvertedBitmap` to the halftone palette) and the tray/CLI wiring are compile-verified only — **Unverified** on Windows. Palette is 256 colours, so gradients will band; that is inherent to GIF.
- Export formats BMP/GIF/TIFF: format selection, alias canonicalisation, alpha-flatten policy and file naming are **Verified (logic)** in `ImageFormats` (self-test). The WPF encoder calls (`BmpBitmapEncoder`, `GifBitmapEncoder`, `TiffBitmapEncoder` with LZW) are compile-verified only — **Unverified** on Windows until the TEST-PLAN export-format rows are run. GIF output is a single still frame. This also fixes a pre-existing mislabel: `--out file.bmp` (etc.) previously received PNG bytes.

## v0.3.0 additions (compile-verified on Linux only; not run on Windows)
- Fixed-size region picker: unverified on hardware (cursor follow, arrow nudge, clamp across mixed DPI).
- Interval capture: unverified on hardware (PeriodicTimer loop, 3-failure stop, tick skipped while a capture is open). "Current monitor" is fixed at start.
- Per-monitor hotkeys: removed 2026-11-13 with all configurable hotkeys (per-monitor capture remains on the mode bar's `1`..`9` keys and the CLI's `--monitor`).
