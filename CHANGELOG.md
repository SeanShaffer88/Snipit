# Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Versioning: [SemVer](https://semver.org/).

## [Unreleased]

## [0.49.0]

### Removed

- Removed webcam overlays and camera access from screen recording. Remove webcam options from existing scripts. MP4 still supports optional system sound and microphone input.

### Added

- Choose **MP4 (software encoding)** if the default hardware request fails. Start a new recording to retry. The `--software-encoder` flag applies to one MP4 recording and cannot be combined with `--gif`.

- Add Dark, Light and System appearance choices with five accent colours for the radial launcher, classic capture bar, tray command palette and Settings. Windows High Contrast uses the system colours.
- Expand the radial launcher from five to six or seven outer tools when desired. Keep the independent center, fixed Settings button, position selectors, preview and existing six-position defaults. A compact list keeps every assigned command available on displays too small for the full ring.

### Fixed

- Reject malformed or duplicate value-taking recording options before waiting or capturing. `--no-audio` mutes both system sound and microphone input even with `--mic`.
- Reserve recording startup for its initiating request. Cancel while preparing without publishing a recording, prevent stale scheduled starts, and require a restart when native cleanup cannot be confirmed.
- Press Esc while selecting a direct capture tool or waiting for its countdown to return to the originating radial menu or classic capture bar. The explicit advanced toolbox remains a separate step; global shortcut cancellation ends the entire capture.
- Distinguish an interrupted shortcut test (Settings lost focus) and an explicitly canceled test from a timeout or received shortcut. Late notifications stay suppressed until the test is deliberately finished; the test takes no screenshot and does not identify any third-party interceptor.
- Release the running-command guard after successful or canceled asynchronous commands so an idle app can upgrade normally.
- Name the installed Start menu and optional desktop shortcut Snipit rather than Snipit (Installed). Upgrade migrates their MSI ownership without changing the destination or feature choice.

## [0.48.0]

### Added

- **Settings > Hotkeys** shows whether Windows registered the capture shortcut. If registration fails, a persistent tray hint points to actionable guidance; Capture remains available from the tray.
- Test the current shortcut for up to eight seconds without taking a screenshot. The result pauses the shortcut until dismissed or the Hotkeys page loses focus. A timeout does not prove another app intercepted the key. WinRust troubleshooting is advisory; Snipit does not change third-party settings.
- Keep Print Screen as the default or select Ctrl+Shift+F8, F9, F10 or F11. If Windows refuses the selected replacement, keep the previous shortcut choice rather than silently replacing it.

### Fixed

- Record the original Windows Print Screen setting before taking the default shortcut, and restore it when changing to an alternative, handing back the key, or failing to register Print Screen. If Windows cannot release a rejected shortcut, report that restart is required rather than claiming successful cleanup.

## [0.47.0]

### Added

- Choose a tool for each of the six radial launcher positions in **Settings > Radial menu**, including the center. Preview the layout, swap tools by selecting an existing assignment, or reset to the defaults. Text Capture now replaces Audio in the default radial layout; recording audio options remain available.

### Fixed

- Make Start at login available from the verified MSI-installed copy. Preserve unrelated Windows startup entries and refuse portable or foreign copies. Windows startup policy still applies; turn the option off before final uninstall.

## [0.46.1]

### Fixed

- Respect the selected launcher for Print Screen and the Capture action in both tray menus. Pressing Print Screen again dismisses the launcher or cancels the active capture; Quick Mode remains immediate. The launcher center still opens advanced capture modes.
- Allow a full interactive MSI upgrade to close a verified idle installed tray instance cooperatively and start the updated app after success. Refuse busy or uncertain instances, and running quiet/basic upgrades, without forcing them closed.

## [0.46.0]

### Added

- Open a radial capture launcher at the pointer by default, with direct capture, record, region, full-screen, window, recording audio options, and Settings controls. Keep the classic capture bar available as a preference.
- Open a searchable command palette with one click on the tray icon. Use keyboard navigation and local shortcuts or select an action directly. The right-click menu and Print Screen behaviors are unchanged.
- Launch Snipit in the tray after a successful interactive MSI installation or major upgrade. Leave quiet installs, repairs, removals, opted-out installs and already-running instances alone.

## [0.45.0]

### Added

- Open scrolling capture directly from the tray menu or capture launcher.

### Fixed

- Remember a portable Data-relative capture output folder so new captures follow the package after relocation. Keep explicit external paths unchanged.
- Check the real scroll pane, limits, measured movement and visible overlap before saving scrolling captures. Refuse known gaps or truncated results and label wheel captures whose full range cannot be confirmed.
- Make Esc cancel an active scrolling capture, and clear scrolling state when switching to another capture mode.

## [0.44.0]

### Added

- Stop an MP4 recording to review it. Set the start and end, then export a separate MP4. Snipit keeps the original.
- Pause an MP4 in Recording Review and select **Edit this frame** to open a full-size still in the screenshot editor. This does not change the recording.
- Closing Recording Review during an export cancels the export before closing. Snipit keeps the original and never replaces an existing output.

### Fixed

- Keep region recordings upright when the encoder reads packed pixel buffers.
- Keep the whole duration of recordings that end on an unchanged screen, rather than shortening the final frame.
- Name the Recorder audio and camera controls explicitly for accessibility tools.

## [0.43.0]

### Added
- Select **Watermark** to add text to the image. Other annotations stay editable. Press **Ctrl+Z** to remove the watermark.
- Select **Cut strip** to remove rows or columns from the image. The other pixels and editable annotations stay in the image. Press **Ctrl+Z** to restore the strip.
- In the editor, select **Custom...** to enter a hex color for new annotations or for the selected annotation.
- Snipit remembers the last color you apply in **Custom...**. It shows this color the next time you open the chooser. New editor windows still start with red.
- Select **Capture a menu** in the launcher. Drag around the area, then open the menu during the countdown. Press **Esc** to cancel without saving or copying an image.
- Select **Adjust > Resize image** to change the width or height of the open image. You can still edit the annotations. Press **Ctrl+Z** to restore the previous image and annotation positions.

### Fixed

- Keep captures and editable projects in Capture Library when you move the portable app with its Data folder. Captures outside Data keep their original locations. If you update from an older version, save a project or change a tag before you move the folder.

## [0.42.0]

### Added

- Keep editable annotations with **Save editable project**. Open the project again from **Capture Library > Projects**. Projects do not keep undo history.
- Use **Adjust > Save smaller copy** to save a PNG at the width you need. The open image and its annotations do not change.
- Draw freehand lines, highlight an area, or add a label that points to part of the image. Use **Redact** to cover sensitive information with a solid black box.
- Crop, rotate, flip, or change image colors. Use Undo to restore the previous image and its editable annotations.
- Find captures by name, tag, or text inside an image. Snipit does not save that text. Set file and folder name patterns for new captures.
- Draw on a blank whiteboard, measure a screen area without taking a screenshot, or schedule one screenshot of a monitor.

### Changed

- The standard download is a Windows Installer package (MSI) for the current user on Windows 11 x64. For a clean installation, open the MSI. For a portable copy, use the PortableApps download.
- The bundled FFmpeg build is n8.1.3-1018-g945159fc5b (LGPL).

### Move from an older EXE installation

**Back up your files before you uninstall.** In a test of the published
Snipit 0.41.1 EXE, its uninstaller removed another file from the program
folder. The new MSI does not uninstall older EXE copies.

1. Right-click the old Snipit shortcut. Select **Properties**, then **Open
   File Location** on the **Shortcut** tab. Use this folder even if you
   chose a custom location.
2. Close Snipit. Copy the files you want to keep, your captures, and your
   settings to a different folder **outside the old program folder**.
3. Open the copies, or compare them with the originals. Do not continue
   if you cannot find the old folder or verify the copies.
4. In **Windows Settings > Apps > Installed apps**, uninstall the old Snipit.
   When removal finishes, open the MSI. Keep your backup.

These steps do not apply to a clean MSI installation or a PortableApps copy.

### Fixed

- Cropped MP4 and GIF recordings use a Windows frame reader that can read the selected area.
- Snipit reports a recording error if it cannot save the file. It keeps an existing file with the same name.
- If cropped MP4 cannot record the requested duration, Snipit reports the error and does not save the short clip.
- The width label in **Save smaller copy** is readable in the dark editor.
- The command-line Capture Library reports a damaged index without changing it.
- When automatic redaction is on, one-time command-line captures and interval frames are checked. Snipit does not save an image it could not check.

## [0.41.1] - 2026-12-11

### Fixed

- If automatic redaction cannot check for sensitive text, Snipit does not save or copy the capture.
- If a capture is too large for Windows to read the text, Snipit asks you to select a smaller area.
- Press Tab to move between controls in the editor. Press Space to select a color. The editor tells screen readers the color name and if it is selected. Press F6 or Shift+F6 to move between annotations.
- The portable launcher now starts Snipit. To start it without the PortableApps menu, open `SnipitPortable.exe` in the portable folder.

## [0.41.0] - 2026-12-10

### Added

- **Text reads can now use the LensText engine.** Settings gains an OCR engine choice: Windows OCR (the default) or LensText. Snipit loads lenstext.dll at run time from the lenstext folder beside the program, the folder set in Settings, or the program folder. No LensText file ships with Snipit in this change. Snipit works in full when the DLL or its language data is absent.
- **The LensText bundle does not ship inside Snipit.** The LensText 1.2.0 bench (docs/PERFORMANCE.md in the LensText repo) shows sound reads on light, dark, and small UI text. The startup cost, the working set, and the bundle size do not beat a built-in engine that adds no size and no memory. The verdict is do not bundle. A user places the LensText bundle in a folder and points Settings at the folder.
- **A LensText failure falls back to Windows OCR for that capture.** The result panel and the capture toast name the engine that read the capture. The fallback text is exact: "LensText failed. Windows OCR read this capture."
- **A new test hook, `--text-test X,Y,W,H`, reads one screen rectangle.** The hook runs the same capture, routed OCR, and clipboard path as Text mode. It prints the engine line and the notice line.
- **CI now proves the OCR engine path.** The test shows a window with known text and reads its rectangle with a portable copy and an installed copy. The clipboard must hold the text after each read. The LensText leg runs only when a bundle is present in CI; the skip reason prints when no bundle is present.
- **The DPI map is now a tested Core rule.** DIP and physical pixel maps use the scale of the monitor that holds the point. Tests cover simulated mixes of 100%, 150%, and 200% monitors. Real multi-monitor runtime stays Unverified.

- **The app now ends clean on a Windows logoff or shutdown.** Windows sends two session messages before a logoff. The app now answers the messages with a clean exit. The Print Screen key returns at once. The logoff path used the process-exit safety net only before this change.
- **CI now proves the logoff Print Screen path.** The test sends the real session-end messages to the running app. The app must end on its own. The app must hand the Print Screen key back.
- **CI now proves the uninstall Print Screen path.** The test packs the real Setup and installs the app. The test takes the Print Screen key and kills the app with force. The silent uninstall must hand the key back through the pre-uninstall task.
- **CI now proves the runtime log.** The test seeds old log files and starts the real app. The app must delete the old files and keep the new files. The log for the day must hold a launch line with a time stamp and a level tag.
- **CI now proves the upgrade close path.** The test packs the real Setup and installs the app. The test starts the installed copy and runs the Setup again over the copy. The installer must close the copy clean. The copy must end with exit code 0 and hand the Print Screen key back.
- **CI now proves the portable upgrade path.** The test lays out the real package shape and runs the portable copy. The test replaces the whole program side and keeps the Data folder. The trust key, the settings record, and a marker file must stay the same.
- **The portable package now uses its own Data folder.** The path rule read the program folder with a trailing separator and missed the package layout. The portable copy wrote settings and logs to the host profile. The rule now trims the separator. A headless test covers the real path shape.
- **CI now proves the Settings accessibility surface.** The test opens the real Settings window and reads it through UI Automation. The window name, the section list, the page controls, and the help text must carry their names.
- **CI now proves the BMP, GIF, and TIFF encoders.** The test takes a real capture and writes it as PNG, JPEG, BMP, GIF, and TIFF. Each file must start with the signature of its format. Each file must open in two decoders, WIC and GDI+, at the size of the monitor.
- **CI now proves the clipboard formats.** The test empties the clipboard and runs a real capture to the clipboard. After the capture process ends, the clipboard must hold the PNG data and the DIB data. Both must hold an image at the size of the capture.
- **CI now proves the editor accessibility surface.** A new test hook, `--editor-test FILE`, starts the app and opens the file in the editor. The test reads the real editor window through UI Automation. The toolbar, the zoom controls, the tools, the stroke width box, and the metadata panel must carry their names. No button or box may lack a name.
- **CI now measures cold and warm starts.** The publish job times the first start of a fresh portable copy and five more starts. The job adds a cold row and a warm row to the baseline file and reports both rows. The rows come from a CI runner, not a home machine.

### Fixed

- **The editor zoom buttons and the stroke width box now have screen-reader names.** The zoom buttons read as "minus" and "plus" before. They now read as "Zoom out" and "Zoom in". The 100% button reads as "100% (actual size)". The stroke width box had no name.

## [0.40.0] - 2026-12-09

### Added

- **CI now measures a real launch of the shipped build.** The publish job starts the single-file build two times on the CI runner. The job reads the `[launch]` line from the app log on the second start. The job records the startup time and the memory in use. The first row in `docs/PERFORMANCE_BASELINE.md` holds the values. The values come from a CI runner. They are not values from a home machine.
- **CI now checks the shipped exe file flags.** The publish job reads the PE header of the built exe. The check proves ASLR, DEP, high-entropy VA, and CFG are on. A lost flag fails the build.
- **CI now proves the trust key store.** The build runs the app three times on the CI runner. The first run stores the workflow trust key in wrapped form. The second run must read the same key back. A store that holds junk bytes must fail in a safe way, with no crash. The check proves the wrap and unwrap path works.
- **CI now proves the portable trust key store.** The test copies the build to a scratch folder. A data folder beside the exe makes the copy portable. The test runs the copy three times. The key must sit in a wrapped file in the data folder. The host registry must hold no key after the runs.
- **CI now proves the crash dump path.** A hidden test command kills the app with a real crash. The crash handler must write a dump file to the log folder. The test fails when no dump file appears.
- **CI now proves a crash in a live GUI session.** A hidden test command starts the full app. A worker thread throws a real crash two seconds in. The crash handler must write a dump file. The crash handler must hand the Print Screen key back.
- **CI now proves the Print Screen restore.** The test starts the app and checks the key takeover. The test kills the app with force. The restore command must hand the key back. A crash must hand the key back too.
- **CI now proves the clean Print Screen paths.** One test kills the app with force. The clean command must hand the key back and must remove the data folder. One test asks the app to close in the same way the installer asks. The app must end on its own. The app must hand the key back.
- **CI now proves the portable Print Screen cycle.** The test builds a portable copy in a scratch folder. The copy takes the key. The record must sit in the copy's own data folder. The copy exits clean and takes the key again. A hard kill and the restore command must hand the key back.
- **CI now proves the settings safety paths.** The test writes a broken settings file. The app must set the file aside with the text intact. The test writes a settings file from a newer version. The app must set that file aside too. The app must start on safe defaults both times.
- **A second bad settings file in the same second is no longer lost.** Two bad files once shared one set-aside name. The second file was lost. The name now gains a suffix when the name is in use.
- **CI now proves the single-instance hand-off.** The test starts the app. The test starts a second copy. The second copy must end at once with success. The second copy must write no start record. One process must remain. The first copy must keep the key.

### Changed

- **The log files use the run name now.** New daily logs are `run-yyyyMMdd.log`. The old name used the pre-rename product name. Old log files still expire under the same 30-day rule. No log file is lost at the switch.
- **The portable build now uses the shared DevTools build tools.** One shared script builds the portable package for all projects. The build fetches the script from the DevTools repo at a pinned commit. A check of the package tree runs before the build. A read-back check runs on the built file after the build. Snipit's own script keeps the tree build and the tool pins.

## [0.39.0] - 2026-12-08

### Added

- **Settings files now use a migration path.** The app checks the settings schema version at load. A step list upgrades an old file in order. A renamed setting keeps its value. A file from a newer build is kept safe. The app does not overwrite the file. The app keeps the old file as a backup after an upgrade.
- **A baseline file now names the launch measurement method.** The file is `docs/PERFORMANCE_BASELINE.md`. The file holds no numbers yet. Real runs of the shipped app fill the file.

## [0.38.0] - 2026-12-08

### Added

- **The app records one launch measurement.** The record holds the time to ready and the memory in use. The app writes one `[launch]` line to `run.log` at each start. The numbers come from real runs. The app uses no estimate.

## [0.37.0] - 2026-12-08

### Changed

- **All windows are real windows now.** Each window shows a button on the taskbar. Screenshot tools can select each window and capture it alone. The change covers the editor, the captured-text window, settings, the recorder, the export window, the workflow window, the capture launcher, and pinned images. The capture overlay, the countdown chip, and the tray popup do not change. They exist only during a capture or as a popup.
- **Two large files are split into smaller files.** `EditorWindow` and `AppHost` are partial classes now. The split moves code only. It changes no behavior.

## [0.36.1] - 2026-12-08

### Fixed

- **Selected text stays readable.** In the captured-text window — and every text box on the theme — selecting text painted an opaque dark-red block that hid the words under it. The highlight is translucent now, the selected text is drawn in white, and text selection renders outside the adorner layer so that white is actually honoured; before, the framework ignored it and the opaque overlay covered the glyphs.

## [0.36.0] - 2026-12-08

### Changed

- **Audio capture no longer polls.** The WASAPI stream (system sound and microphone) runs in event-driven mode: the capture thread waits for the device to signal that a packet is ready instead of waking every few milliseconds to check. Capture failures are logged now too — a source that cannot start records a warning and the recording continues without it, where before it failed silently.

### Added

- **A crash leaves a local dump.** When an unhandled exception ends the app, it writes a small dump file (`crash-<date>-<time>.dmp`) next to the log, keeping the newest three. The dump stays on your machine — Snipit has no network code and sends nothing anywhere — and gives a hard crash something diagnosable.
- **`QUALITY.md` and `PARITY.md`** at the repo root: the quality self-assessment with evidence states, and an honest feature comparison against the leading capture tools.
## [0.35.1] - 2026-12-08


### Fixed

- **The portable installer's custom banner actually shows now.** In 0.35.0 the banner bitmap sat in the package tree, where the PortableApps.com wizard deletes it before compiling and substitutes its own default — so the shipped package opened with the stock image (proven by extracting the shipped file). The build now writes the banner and the matching installer icon into the builder package's own branding slot before the wizard runs, and reads the finished `.paf.exe` back to prove the compiled banner, the program icon and the Data-preserving upgrade rule are really inside before anything is released.

## [0.35.0] - 2026-12-08

### Changed

- **The portable download is a PortableApps.com package now.** Releases ship `SnipitPortable_<version>.paf.exe` instead of the portable zip (the release set is Setup.exe, the package, and SHA256SUMS.txt). The package is built by `packaging/build-paf.ps1`: CrimsonInstall `paf-tree` makes the PortableApps tree from the same payload, and the official PortableApps.com Installer — hash-pinned in `packaging/crimsoninstall.json`, like the packager — builds it. Upgrading runs the new package over the old folder: `App` and `Other` are replaced, `Data` is preserved (written out in the tree's `installer.ini`, not left to defaults).
- **Portable copies use the package's `Data` folder.** In the PortableApps layout (`<package>\App\Snipit`), settings and logs resolve to `<package>\Data` — the folder upgrades preserve — instead of needing a `data` folder inside `App`, which an upgrade would replace. A plain `data` folder beside the exe still works as before.
- **A portable copy leaves nothing in the registry.** Its workflow trust key is stored as a DPAPI-wrapped file in its data folder instead of under HKCU, so the key travels with the folder and no host entry is left behind. Installed copies keep the key in HKCU, unchanged. (Start at login already only ever applied to installed copies, and the Print Screen switch is still restored by the app itself on exit, crash and logoff — in both modes.)

## [0.34.0] - 2026-12-07

### Fixed

- **Scrolling capture is much cheaper at the end of a page.** The overlap search compared every candidate strip in full; the no-match case — the normal last step of a wheel scroll capture — was the most expensive one. It now probes a few rows first and only compares survivors in full, with the same result. The wheel path also grows one accumulation buffer instead of copying the whole image again for every strip.
- **Uninstalling hands Print Screen back.** The uninstaller now runs `Snipit.exe --restore-printscreen` before removing anything, so the setting is restored even when Snipit was killed hard before the uninstall. The manual step still works as a fallback.
- **Recording allocates far less per frame.** The GIF recorder reuses one frame canvas, the MP4 pixel path rotates three, and the capture readback reuses its staging texture instead of building a new one for every frame.

### Changed

- **The workflow trust key is stored protected.** It is wrapped with DPAPI for the current user instead of sitting in the registry as raw bytes. Keys from older builds are re-stored wrapped the first time they are read, so existing approvals keep working.
- **Log lines are scrubbed before they are written.** Anything shaped like a password, token or service key is replaced with `[redacted]` in `run.log`, whatever code path wrote the line.
- **Hook failures are logged off the hook thread.** A failed input-hook handler used to write to the log file inside the callback; it now queues the line for a background writer, so a slow disk cannot cost the session its hooks.

## [0.33.3] - 2026-12-07

### Added

- **Exit in the tray menu.** The right-click menu now ends with **Exit**, below a separator, so quitting no longer needs the panel: the tray icon alone is enough even when the panel will not open. Exit had existed only as a tile in the panel's App card, which is the wrong place for the one action a user looks for in a tray menu. It is now menu-only, drawn as the menu's footer (`TrayOverlayLayout.MenuFooter`) rather than as one more row under "App", and self-tests assert it stays reachable from the tray and is not duplicated as a tile.

## [0.33.2] - 2026-12-07

### Changed

- **The setup is packed with the current CrimsonInstall.** The packager pin in `packaging/build-setup.ps1` had stayed on **v0.7.1** while the installer itself reached **v0.13.0**, so the 0.33.x setups were built by a packager seven releases old and without any of the install-time fixes since: closing a running copy before an upgrade, the one-installer lock, all-or-nothing registry rollback on a failed uninstall, atomic install rollback, `--verify --repair-if-needed`, components, task phases, high contrast and the time-remaining progress line. The pin is now **v0.13.0**, hash-verified as before, and a new CI step (`tests/Test-Packaging.ps1`, in both CI and the release workflow) fails the build if the pin ever falls behind the latest CrimsonInstall release or the manifest drifts from what the shipped installer depends on. The 0.33.2 setup in this release is the first one built with it, so the installed copy now gets the installer fixes the app has been asking for.

### Fixed

- **An upgrade closes a running Snipit, and Snipit lets it.** `packaging/installer.toml` now sets `close_running = true`, so installing over — or uninstalling — a copy that is already running closes it instead of failing on a locked `Snipit.exe`. Unattended installs (`Setup.exe --install --silent`) close it without a prompt; the installer window asks first. The app had to meet that halfway: at rest a tray app owns no visible window, and the installer's close request is aimed at top-level windows, so every upgrade would have ended in its five-second forced kill — losing a recording in flight and skipping the Print Screen hand-back. Snipit now keeps one hidden, zero-size top-level window (`ShutdownSignal`) whose only job is to receive that request and shut down through the normal path, so the tray icon goes, the recording is stopped and muxed, and Print Screen is restored before the setup replaces the files.

## [0.33.1] - 2026-12-07

### Fixed

- **The tray panel fits the screen.** It was 330 DIP wide, laid its cards out in rows and gave its body a fixed 550 DIP height, so the last card and a half — 378 DIP of tiles — were cut off at the bottom with no way to reach them. The panel is now one narrow vertical column of cards (456 × 698 DIP with four tiles across), its height is the sum of its cards rather than an assumed number, it is placed inside the monitor's work area so it never runs under the taskbar, and a screen too short for it scrolls instead of clipping. The column arithmetic in `TrayOverlayLayout` now counts each tile's margin and the card's border, so the card really holds the number of tiles it was measured for, and self-tests cover the panel fitting a 1366 × 768 screen.

## [0.33.0] - 2026-12-07

### Added

- **The editor's annotations are objects now.** Click one to select it (a dash outline with eight grips, or two ends for a line and arrow), drag it to move, drag a grip to resize, press `Delete` to remove it, double-click a text label to retype it, nudge with the arrow keys (Shift for 10 px) and step through objects with `Tab`. Alt is not needed for anything: a tool draws, the pointer edits. Everything is undoable as one step per gesture; the undo stack is bounded by the bytes its pixel snapshots hold.
- **Zoom, pan and scrolling in the editor.** `Ctrl`+wheel or `Ctrl`+`+`/`-` zooms 10–800% around the pointer (a plain wheel still scrolls, so a capture taller than the window stays browsable), middle-drag pans, `Ctrl+0` fits the capture in the window, `Ctrl+1` shows it at 100%. A capture larger than the window scrolls; the capture's own DPI is kept, so a 200% display shows it at its real size, and moving the window to another display re-fits it. Zoom and the "keep the point under the pointer" arithmetic live in headless Core (`ZoomPlan`) with self-tests.
- **Flattening happens off the UI thread.** Save, Copy and Pin snapshot the frozen base image plus the shape list and compose on a worker thread, so a large capture no longer freezes the window while it is written. The composition path (`EditSession.Compose`) is one function shared by all three.
- **A tray panel instead of the long menu.** A single click on the tray icon opens a card grid of every action — Capture (eight tiles), Record, Library and App — each with its icon, label and tooltip, plus Quick Mode and a compact-menu chip on its header row. The panel is excluded from screen captures, closes on focus loss or `Esc`, and walks with the arrow keys and `Tab`. Its catalog and card geometry are headless Core (`TrayOverlayLayout`) with self-tests over the whole command set.
- **Undo is bounded by real bytes, not a guess.** The undo history used a fixed twelve-step cap and a guessed per-step size; it now measures the bytes its snapshots actually hold and caps those at 512 MB. A shared snapshot is charged once even when several edits reference it, annotation-only edits cost a few hundred bytes, and once the budget is reached the oldest whole-image edits are dropped while the newest is always kept. The accounting is headless Core (`UndoBudget`) with self-tests over eviction order and the shared-array case.
- **OCR lets go of its engine when idle.** The Windows OCR engine used to stay loaded for the life of the process after the first text pick. It is now shut down after five seconds without use and shut down explicitly at exit, which returns the recogniser's memory on a machine that only occasionally reads text.
- **One UIA walk per window, not one per pointer move.** Hovering during element pick reused no work: every 50 ms sample walked the UI Automation tree again. A small per-window cache now answers while the pointer stays inside the rectangle it just resolved on a window that has not moved, and the saved hits are logged when the picker closes.
- **The settings file and CLI JSON are source-generated.** `Preferences`, its deep copy and `--list-monitors` are mapped by `JsonSerializerContext`s; the settings format stays indented and human-editable and the monitor JSON stays one compact line with the same keys, but nothing depends on reflection serialisation any more.
- **Performance guards in the self-test.** Scroll-stitch composition, the redaction scan, text assembly, block copies and undo accounting now run under loose time ceilings on every test run, so an accidental quadratic or a per-pixel allocation fails CI instead of being noticed on a large capture. The harness is a few lines in the test project — no benchmarking package.
- **Publishing is checked on every PR.** CI builds the self-contained single file and fails if it grows past a size guard, and the supported/unsupported publish modes (AOT: no) are written down in `docs/ARCHITECTURE.md`.

### Changed

- **Text mode is a real text surface.** A text capture now opens a selectable box over the recognised text instead of a transcript: drag to select, `Ctrl`+`C` copies the selection, `Ctrl`+`A` takes everything, and the words on screen are used as a starting point so the read does not begin from nothing. Small selections are read at an integer upscale and the boxes mapped back, so a caption or a line of a table can be picked out of a screenshot.
- **The tray menu and the tray panel are decoupled.** The menu keeps only the most-used actions (Capture, All screens, Record, Settings), the live Stop recording, Quick Mode and Recent captures; everything else moved to the panel. Both are rebuilt from the same command registry at open time, so titles, enablement and check marks cannot disagree, and a command appears in exactly the surface its tests expect.
- **Freehand pen and highlighter are gone from the editor toolbar.** The six annotation tools named in the product brief — arrow, line, rectangle, ellipse and text, with numbered steps kept alongside — are what the editor now offers as objects; a pen stroke is not resizable, which made the freehand and highlight strokes the one thing on the canvas that could not be edited like the rest. Blur and Mosaic stay as privacy tools and still bake into the pixels.
- **The editor no longer stretches the capture to fit.** It opened in a `Viewbox`, which scaled every capture up or down to the window and made annotation coordinates depend on the window size; the canvas is now shown at its real size and scaled only by the zoom.

## [0.30.1] - 2026-12-05

### Changed

- **Log integrity.** Log lines are sanitized before they are written (CR/LF escaped, other control characters spaced), so a multi-line exception message can no longer forge extra log entries. Covered by self-tests.
- **One quoting standard for external program arguments.** The external-editor launch now quotes its file argument with the same `WorkflowPlan.QuoteArg` used by workflow steps.
- **CI.** Superseded runs on the same ref are cancelled automatically.
- **Repo hygiene.** `.gitattributes` normalizes text line endings and keeps image assets binary; `AUDIT.md` opens with a current-state snapshot; the reference-only `installer.iss` version is synced; release proof artifacts are no longer tracked.

## [0.30.0] - 2026-12-03

### Added

- **Text capture mode.** Drag a box around on-screen text (`T` in the mode bar, tray → **Copy text from screen…**) and Snipit reads it with the built-in offline Windows OCR: the whole recognised text is copied to the clipboard and a panel styled like the capture toolbar opens over the box, where the text can be selected and copied in part or whole (Esc closes). No image is saved; a failed read (no OCR language installed) is reported and nothing else happens.
- **The capture viewer is now a viewer and an editor.** The editor window carries an annotation toolbar — pen, arrow, line, rectangle, ellipse, highlighter, text (emoji-friendly), auto-numbered steps and callouts — plus privacy tools (blur and mosaic) that bake into the base image, all behind a bounded undo/redo stack (Ctrl+Z / Ctrl+Y). Annotations stay vector until Save or Copy flattens them into the pixels at native resolution through one shared rendering path.
- **Pin-to-screen.** The editor's **Pin** button opens a borderless always-on-top copy of the capture: drag to move, mouse wheel to resize, the ✕ chip or Esc to unpin. Nothing is saved or mutated — the pixels are frozen at pin time.
- **Combine images into a PDF.** New tray command under Library: pick several images and Snipit writes them as one multi-page PDF (the hand-rolled `PdfWriter` is now multi-page) in the output folder. Unreadable files are skipped and reported; single-image saves keep working through the same writer.
- **TGA save format.** A hand-rolled uncompressed 32-bit TARGA writer joins PDF and APNG; alpha is preserved. The Settings format list picks it up automatically.
- **WMV export preset.** The FFmpeg export list gains WMV (wmv2/wmav2) alongside WebM, AV1, H.264, MKV and the GIF/audio presets.
- **30-second capture delay.** The delay cycle is now 0 → 3 → 5 → 10 → 30 → 0 seconds, in the Settings list and the mode bar's Space cycling alike.
- **Webcam overlay mirror and round shape.** Recorder options add **Mirror webcam** (horizontal flip, on by default) and **Round webcam** (circular bubble), applied in the shared pixel compositor for both MP4 and GIF recording and remembered in preferences.
- **A centralized command registry and a typed diagnostics channel.** Every user-facing action (tray items, launcher tiles, the Print Screen hotkey) has a stable id (`Snipit.Core.CommandIds`) and is registered in `CommandRegistry`; execution is funneled through `CommandHost`, which catches handler failures, reports them once and keeps the app running. Structured diagnostic events (`DiagEvent`/`DiagnosticLog`, a bounded in-memory tail every log line also feeds) and a uniform `Failure` record (module, stable code, message, detail, hint) make failures reproducible from data. `AppStateMachine` now keeps a transition history (`RecentTransitions`, `Describe`). Headless self-tests cover the registry, the channel, the failure model and the state-machine snapshots; `docs/ARCHITECTURE.md` documents the module map, boundaries and trade-offs.

### Changed

- **The capture-adjacent surface edits again.** The v0.29.x decision to strip the editor is reversed by request: the viewer window was rebuilt as a viewer+editor, and the README's "capture-only product" framing is retired. The auto-effect, redaction and copy-text stay baked in at capture time, unchanged.
- **The tray menu is regrouped and themed like the capture toolbar.** Actions are grouped under quiet section headers — Capture, Record, Library, App — and the whole menu is painted in the mode bar's Carmine palette (raised surface #232326, edge #43434A, ink #E6E3E1) with rounded hover cells and the toolbar's accent on check marks. Windows High Contrast keeps the stock system menu. The menu is now rebuilt from the command registry at open time (titles, enablement, check marks), so items no longer hold state of their own.

## [0.29.3] - 2026-12-02

Installer-only release: the app is unchanged from 0.29.2. The setup is re-packed with CrimsonInstall v0.7.1, which fixes three installer bugs:

* **Installer options work now.** The scope radios and checkboxes never held a checked state, so the installer showed no marks and silently ignored the choices at install time — including the pre-ticked "Start at login" option, which now takes effect as shown. Choices now register and show bold marks.
* **The installer shows the Snipit icon** in its title bar and the taskbar (the packed icon was previously hidden from Windows by a resource-ordering bug in the packager).
* **Welcome screen cleaned up.** The tagline sits under the program name in smaller text and wraps instead of running off the edge; the version is on its own line; the license link is gone and the button is now called **Read License**; the crimson accent is darker.

## [0.29.2] - 2026-12-01

### Changed

- The release packager is now [CrimsonInstall](https://github.com/SeanShaffer88/CrimsonInstall) instead of Inno Setup. `packaging/installer.toml` + `packaging/build-setup.ps1` pack the same self-contained `dist/files` payload (FFmpeg bundle included) into the Setup.exe, stamping Snipit's version info and `assets/icon.ico` into it; the packager itself is a hash-pinned CrimsonInstall v0.6.0 download, verified in the script. `installer.iss` stays in the repo, superseded. Release assets are renamed to the CrimsonInstall shape: `Snipit-v<Version>-x64-Setup.exe` and `Snipit-v<Version>-x64-Portable.zip`, plus `SHA256SUMS.txt` as before.
- The install itself is unchanged in effect: per-user into `%LocalAppData%\Programs\Snipit`, desktop + Start Menu shortcuts, and the same HKCU entries the app reads — CrimsonInstall's Apps & Features registration writes `Uninstall\Snipit` with `InstallLocation`, and Start at login writes the same `Run` key the Settings toggle owns. One difference: Start at login is now a pre-checked checkbox in the installer that can be cleared during setup, instead of being written unconditionally.

### Notes

- Capability gaps found while switching: Inno's `AppId` GUID has no CrimsonInstall equivalent (uninstall identity is the `Uninstall\Snipit` key, which is what the app detects, so nothing the app reads changes). `installer.iss` declared no file associations or protocol handlers, and none are registered now either. The packed installer's Windows install/uninstall run is unverified until the next release runs on a real PC; the pack itself is verified — `packaging/proof/` holds the pack + inspect output for the released v0.29.1 portable payload (identity stamped, payload listing identical).

## [0.29.1] - 2026-11-28

- Recording export uses a newer FFmpeg build because the previous download was removed.

- List your monitors from the command line without taking a screenshot.
- If a monitor is missing, a one-shot capture stops instead of grabbing the
  wrong screen. An unknown command no longer starts the tray app.

## [0.29.0] - 2026-11-23

### Changed

- Snipit is now a capture-only tool. The mini annotation editor is gone: every editor tool (pen, highlighter, arrow, connector, rectangle, ellipse, text, step markers, blur, crop, resize, watermark, OCR find & replace, brightness/contrast, invert/grayscale, flip/rotate, stamps, blur/spotlight, effects and dialogs) was removed, together with its chrome, dialogs, undo budget, loupe, edge effects, frames and the cut-out plan. The capture history opens a thin viewer that hands the capture where it belongs — clipboard, file, external editor, Explorer — and nothing else.
- Everything worth keeping moved into the capture pipeline itself: the optional Border/Grayscale auto-effect is baked into every still capture at capture time, and an optional post-capture pass can recognise the text in the image (built-in offline Windows OCR) and copy it to the clipboard alongside the image, or scan it for emails, cards, IPs, phone numbers and key-shaped tokens and cover every match with black boxes before it is saved. Both are off by default in Settings and never block the capture when they fail.
- Settings: the editor tool-shortcuts toggle and the Frame/Shadow/Edge-depth controls are gone. New toggles: **Copy text** and **Redact sensitive text**.
- The Draw-on-screen overlay (live pen strokes captured into captures and recordings) was removed — live annotation does not belong on a capture-only product; baked pixels at capture time are the only visual effects.
- The release packager is now [Inno Setup](https://jrsoftware.org/isinfo.php) (per-user, x64): the release workflow no longer builds SeanPak (which is unavailable). The installer is `installer.iss`; the portable ZIP is compressed with Deflate in the same workflow. The installer writes the same HKCU startup entries the app already reads (`Uninstall\Snipit` with `InstallLocation`, plus the `Run` key the Start at login toggle owns).

## [0.28.4] - 2026-11-23

### Added

- Press Print Screen again while the capture toolbox is open to cancel the activation (it discards the pick and closes the toolbox, like an undo; no capture is taken). The same key while a countdown is running cancels the countdown.
- Open the top-edge, half-honeycomb capture launcher from the tray. Its shortcuts cover capture, all screens, recording, opening an image, and Settings.

### Changed

- Settings use a left navigation rail with General, Capture, Hotkeys, Editor, Output, and Workflows. Save and Cancel stay visible when switching sections.
- The tray menu groups capture, recording, and app commands and adds direct **Capture all screens** and **Open image…** actions.

### Fixed

- The capture interface now leaves the screen as soon as the capture is done — the overlays are hidden and actually closed before the clipboard and save work starts, which was blocking the UI for hundreds of milliseconds and left the interface on screen until the save finished. The countdown chip closes and is destroyed before the capture starts.

## [0.28.3] - 2026-11-15

### Added

- Press **Ctrl+V** in a File Explorer folder to paste a capture as a `.jpg` file. Image-aware apps still receive PNG or bitmap data, and the saved capture uses the format selected in Settings.

### Changed

- Routine successful screenshots are silent. Save and clipboard failures still display alerts when notifications are enabled.
- Settings are grouped in a scrollable window with **Save** and **Cancel** always visible.

## [0.28.2] - 2026-11-14

### Changed

- The portable ZIP now uses Deflate compression. In a same-payload Windows benchmark, the ZIP shrank 58.5%, from 371,249,650 to 154,045,390 bytes. All 487 extracted files matched byte for byte.
- Median one-time extraction increased from 196 ms to 1,244 ms on the same Windows runner. [Windows benchmark](https://github.com/SeanShaffer88/Snipit/actions/runs/43660594319)

## [0.28.1] - 2026-11-14

### Added

- Installed copies of Snipit start when you sign in to Windows by default. To disable it, clear **Start at login** in **Settings** and select **Save**. Reinstallation preserves your choice. Portable copies leave Windows startup settings untouched.

### Fixed

- Both the registered uninstaller and the installer's uninstall option remove `Uninstall.exe` and the Snipit startup entry. A standard uninstall preserves settings.

The Windows lifecycle test verified the startup toggle, upgrades and reinstalls, and settings preservation through both uninstall paths. [Windows test results](https://github.com/SeanShaffer88/Snipit/actions/runs/43656174153)

## [0.28.0] - 2026-11-14

### Added

- **Quick Mode** in the tray menu makes Print Screen immediately capture the full-screen target set in Settings. Snipit copies and saves the image. Left-click the tray icon or choose **Capture…** to open the capture toolbox.

### Changed

- **Region capture** finishes when you release a normal drag. Hold Shift when starting a drag to keep the selection on screen for adjustment or multiple areas. Click inside the staged selection or press Enter to finish.

### Fixed

- If Snipit cannot copy a capture to the clipboard, the notification reports the clipboard failure and shows where the image was saved.

## [0.27.0] - 2026-11-14

### Added
- **Click-by-click polygon capture.** In Freehand mode a plain click now starts a polygon instead of a drag outline: click each corner, then click the first point, double-click the last point, or press Enter to finish. Backspace removes the last corner; Esc clears the polygon (a second Esc leaves the mode); right-click cancels. A live rubber-band line follows the cursor. Dragging still draws a freehand outline. Save as PNG to preserve transparency outside the outline.
- `PolygonBuilder` in Snipit.Core holds the click, timing, close, and undo rules. The mask clears every pixel channel outside the outline.

## [0.26.0] - 2026-11-14

### Added
- **Connector tool** in the editor (key `L`). Drag to draw a right-angle line with a dot at each end, bending along the longer drag axis; a near-flat drag stays straight. Uses the current colour and thickness. Undo/redo work like any other annotation.
- `ConnectorRoute` in Snipit.Core holds the routing, with 5 new checks.

### Changed
- Editor window is 40 px wider (min 1140) to fit the extra tool.

## [0.25.8] - 2026-11-14

### Fixed
- The three-press Esc shortcut stays active when changing capture modes and during the capture countdown.
- Redact and Replace text finish before another image edit can start, preserving edits and keeping OCR coordinates aligned with the image.

### Changed
- **Self-test split by area.** The 1,200-line `Program.cs` is now eight `Tests.<Area>.cs` files plus a short runner, so new checks no longer clash on top-level names. Same 509 checks.
- **One version number.** `Snipit.exe --version` and the help text read the version stamped from `Directory.Build.props`; the hardcoded copy in `Program.cs` is gone. A release now edits `Directory.Build.props` and `seanpak.json` only.

## [0.25.7] - 2026-11-14

### Changed
- **Docs: uninstalling.** The README now says to exit Snipit (or run `Snipit.exe --restore-printscreen` if it was killed) before uninstalling, because the SeanPak installer has no uninstall hook that could hand the Print Screen key back. The roadmap records the missing SeanPak feature. I looked at using the installer's registry writes instead and rejected it: it would change Print Screen behaviour at install time for everyone.

## [0.25.6] - 2026-11-14

### Security
- **Release workflow supply chain pinned.** GitHub Actions are pinned to commit SHAs (with the version in a comment), and the SeanPak packager is checked out at a pinned commit instead of its moving default branch, so a tag push builds exactly the code that was reviewed. FFmpeg was already hash-pinned. A weekly Dependabot check proposes action bumps as PRs.
- Tooling and CI only; no change to the program.

## [0.25.5] - 2026-11-14

### Fixed
- **Saving Settings no longer resets the Frame, Shadow and Torn/Wave settings.** The Settings window built a fresh preferences object and only copied some fields, so pressing Save reset the Effects… values (frame width and colour, shadow blur and strength, edge depth) to automatic. It now starts from a copy of the stored settings and changes only what the window edits, so a setting added later can never be dropped this way.

### Added
- **Single-key tool shortcuts in the editor can be turned off** (Settings > Single-key tool shortcuts in the editor; on by default). Meets the WCAG rule that letter-key shortcuts must be switchable.
- Core: `Preferences.Clone`. 3 new self-test checks (509 total), including one that fails if any simple setting is lost by the copy.

## [0.25.4] - 2026-11-14

### Fixed
- **Muted text now meets WCAG AA.** The muted grey (#89868A, about 4.3:1 on the toolbar) used for key hints, labels and status text is lightened to #A3A0A4 (about 5.6:1) in the editor and the themed windows. This departs from the TesselGUI token value on purpose.
- Core: `WcagContrast`, with self-tests asserting the foreground and muted tokens pass 4.5:1 on every dark surface. 7 new checks (506 total).

## [0.25.3] - 2026-11-14

### Fixed
- **Whole-image editor edits no longer freeze the window.** Sharpen, Hue, Colour, Shadow, Torn, Wave, Frame, Cut out, Invert, Grayscale, Flip, Rotate and the rest now do their pixel work off the UI thread. The editor is disabled with a wait cursor and a status line while an edit runs, then enabled again.
- Undo history uses a 512 MB estimated budget for whole-image edits. The latest edit is kept.
- Core: `UndoBudget`. 5 new self-test checks (499 total).

## [0.25.2] - 2026-11-14

### Fixed
- **A stuck overlay can always be escaped.** Pressing Esc three times within 1.5 seconds now ends the capture session, region pick or colour pick from the input hook itself, whatever the picker is doing. A single Esc still goes back one step as before.
- **Contained errors are no longer silent.** When the UI thread hits an exception that Snipit contains, a tray notice says something went wrong and points to the log (at most once a minute).
- Core: `EscapeChord`. 5 new self-test checks (494 total).

## [0.25.1] - 2026-11-14

### Security
- **Workflow trust check hardened.** The hash over the editor, FFmpeg override and workflow settings is now keyed (HMAC-SHA256) with a per-user key kept in HKCU, so a settings file planted in a downloaded portable `data` folder, copied from another PC or edited by hand cannot carry a valid hash. A blank hash is now trusted only when there is nothing to launch; blank plus an editor, an FFmpeg override or a run/editor step reads as changed. Program-launching steps stay blocked until you press Save in Settings once.
- Upgrade note: existing settings carry the old unkeyed hash, so program-launching workflow steps pause once after upgrading until you press Save in Settings.
- 5 new self-test checks (489 total).

## [0.25.0] - 2026-11-13

### Added
- **Callout tool** in the editor (key K): click, type, Enter, and a white speech bubble ringed in the chosen colour appears with a tail below it. Esc discards.
- **Stamp** menu in the options row (key G repeats the last stamp): check, cross, question, exclamation and star marks in a coloured disc. Click the image to drop one.
- Editor window opens at 1200 wide (minimum 1100) so all tool cells fit.

## [0.24.0] - 2026-11-13

### Added
- Editor **Adjust > Hue / colour balance…** dialog: rotate hues (-180..180 degrees) and add or remove red, green and blue (-100..100). Annotations are baked in; Undo restores.
- Core: `PixelAdjust.HueShift`, `PixelAdjust.ColorBalance`. 7 new self-test checks (484 total).

## [0.23.0] - 2026-11-13

### Added
- **Magnify tool** in the editor (key M): drag a circle over a detail and it is shown 2x larger inside the circle, ringed in the chosen colour. An annotation: Undo removes it. It magnifies the image underneath, not other annotations.
- Core: `LoupeView.Zoom` (source window, kept inside the image). 5 new self-test checks (477 total).

## [0.22.0] - 2026-11-13

### Added
- **Spotlight tool** in the editor (key S): drag the area to keep bright; everything else dims. It is an annotation, so Undo removes it and it is baked in on save like the others.

## [0.21.0] - 2026-11-13

### Added
- Editor **Adjust** menu: **Sharpen**, **More colour**, **Less colour** (saturation about luma). Annotations are baked in; Undo restores.
- Core: `PixelAdjust.Saturation`, `PixelAdjust.Sharpen`. 9 new self-test checks (472 total).

## [0.20.0] - 2026-11-13

### Changed
- **Editor redesigned to match the capture mode bar** (TesselGUI revision 3, Carmine). Tools row: line-and-dot icons over labels with key hints, a Carmine underline on the active tool, Undo / Redo / Copy, and a single Carmine **Save** button. Options row: colour swatches (the chosen one wears a ring), a thin width slider, and **Text / Effects / Adjust / More** dropdown menus that replace the old wall of buttons. Dark canvas, status bar, side panel and editor dialogs. High Contrast is black and white; animations follow the system setting.
- Brightness / contrast moved to an **Adjust > Brightness / contrast…** dialog (was two sliders plus Apply B/C).

### Added
- Tool hotkeys in the editor: P pen, H highlight, A arrow, R rect, O ellipse, T text, N step, B blur, C crop, X cut out (ignored while typing).

## [0.19.0] - 2026-11-13

### Added
- **Multiple-area capture** in the Region tool: draw an area, press **A** to keep it, draw another, and so on (up to 16). Enter captures them as one image: the bounding box of all areas, with everything between and around them transparent, so save as PNG. Areas you added stay undimmed and outlined; **Backspace** removes the last one (or the area you are drawing). A single area behaves exactly as before.
- Core: `AreaMask` (`Bounds`, `ApplyAlpha`). 9 new self-test checks (463 total).

## [0.18.0] - 2026-11-13

### Added
- **Cut out tool** in the editor: drag across the image to remove a strip and join the two sides, to drop the boring middle of a tall or wide capture. A drag that covers more of the image's width than its height removes rows; a taller drag removes columns. A drag over the whole image does nothing. Annotations are baked in; Undo restores.
- Core: `ImageCut` (`Plan`, `Remove`, `CutAxis`). 14 new self-test checks (454 total).

## [0.17.0] - 2026-11-13

### Added
- **Effects… button in the editor**: set the Frame width and colour, the Shadow blur and strength, and the Torn/Wave depth. Zero means automatic by image size, which is exactly how the buttons behaved before, so nothing changes until you set a value. Settings are validated (bad numbers or colours show a message and nothing is saved) and remembered between runs.
- Core: `EffectSettings` resolves each setting to pixels for a given image, with clamps; new `Preferences` fields `FrameThickness`, `FrameColor`, `ShadowBlur`, `ShadowOpacityPercent`, `EdgeDepth`, all clamped on load. 14 new self-test checks (440 total).

## [0.16.0] - 2026-11-13

### Changed

- **SharpSnip is now Snipit.** Launch `Snipit.exe` and update any scripts or shortcuts that called the old executable. The new installer registers Snipit as a separate app.
- Portable copies use the `data` folder beside the executable. Installed copies continue using an existing `%APPDATA%\SharpSnip` folder, including saved settings and Print Screen recovery. Fresh profiles use `%APPDATA%\Snipit`.
- Release tags and downloads before v0.16.0 retain the SharpSnip name.

### Windows field verification

On 2026-11-14, Sean tested the v0.16.0 Windows x64 installer and portable build. He verified live UI and Print Screen behavior, confirmed existing SharpSnip settings carried over, and confirmed uninstall cleaned up the installed build.

## [0.15.0] - 2026-11-13

### Added
- **Torn** and **Wave** edge effects in the editor. Torn rips all four edges like paper; Wave gives them a smooth ripple. The cut area becomes transparent, so save as PNG to keep it. The cut is about 1/40 of the shorter side deep and never more than a quarter of it. Both bake in annotations and are undoable like the other whole-image effects. Torn is different on every click.
- Core: `EdgeEffects` (`Apply`, `Profile`, `EdgeStyle`, `EdgeSides`), deterministic per seed, same canvas size. Self-tests cover depth limits and narrow crops.

## [0.14.0] - 2026-11-13

### Added
- **Movable capture mode bar**: a dotted drag handle on the bar's left end. Press it, slide the bar along the top edge of the screen and release. The position is saved after each move and used the next time the bar opens. It is stored as a fraction of the monitor width, so it stays put across resolution and DPI changes, and the bar always stays fully on screen. Esc mid-drag keeps the position reached.
- Core: `ModeBarLayout` placement math (`Left`, `CenterFor`, `SanitizeCenter`) and a grip hit zone; `Preferences.ModeBarCenter` (0..1, default 0.5, clamped on load). 9 new self-test checks (403 total).

### Changed
- The mode bar is 16 units wider for the handle.

## [0.13.0] - 2026-11-13

### Changed
- **Capture mode bar redesigned to the TesselGUI revision 3 (Carmine) standard**, design approved by the owner from a mockup. Raised charcoal surface, 1px edge, popup shadow, 12px bottom corners, compact 64x60 cells (was 76x80) with a visible key hint on each (E, R, W, D, H, C, Sp, Esc). Hover is a quiet fill, never colour alone.
- **New icon set in the Nothing-OS line-and-dot style**: 24x24 grid, 1.6 stroke, round caps and joins, one small dot accent each. The outline carries the meaning; the dots are decoration. Replaces the 28x28 hand-drawn glyphs.
- **High Contrast mode is now black and white** (white ink and edge on black; hover inverts to black on white), not black on yellow.
- The slide-in is skipped when Windows animations are turned off.
- Core: `ModeBarLayout` constants resized (button 64, bar 72, close 36, separator 9) with `CellHeight`; self-tests updated. 394 checks.

## [0.12.0] - 2026-11-13

### Added
- **Colour picker** (tray → "Pick colour…"): move over any pixel on screen, read it in the 8x magnifier, press 1-5 or Tab to change the format, click or Enter to copy. Formats: HEX (`FF8000`), RGB (`rgb(255, 128, 0)`), HTML (`#FF8000`), C++ (`0x0080FF`, COLORREF byte order) and Delphi (`$000080FF`, TColor). The last format is remembered. SharpSnip captures the desktop before its picker overlays open and samples that frozen image.
- **Frame** and **Shadow** buttons in the editor. Frame adds a solid border outside the image (the canvas grows). Shadow adds a soft, offset drop shadow on a transparent margin; save as PNG to keep the transparency. Both bake in annotations and are undoable like the other whole-image effects.
- Core: `ColorFormat` (formats, hex parsing, gradient palette helper) and `ImageFrames` (border and shadow pixel math), 20 new self-test checks (394 total).

## [0.11.0] - 2026-11-13

A hardening release from a full review of v0.10.0. No new capture features.

### Fixed
- **Print Screen is handed back after a crash or kill.** The Windows "Print Screen opens Snipping Tool" switch used to be restored only by a clean exit. It is now also restored on process exit, on an unhandled exception, and by the new `--restore-printscreen` command and "Give Print Screen back" tray item (use it before uninstalling). The restore is idempotent and reads the settings file itself.
- **A recording can no longer vanish silently.** If adding audio fails, the silent video is saved and a toast says so. If even that copy fails, the raw video is kept in the temp folder and its path is shown, instead of being deleted. Stopping a recording that throws now reports an error instead of doing nothing.
- **Every swallowed error is logged.** The ten empty `catch { }` blocks now write a log line (debug level for plain cleanup, a warning for the recorder's temp-folder cleanup and the size check).
- **Focus is visible.** The focus ring and check marks use a light tint (#E8939F, at least 3:1 on every surface; the deep Carmine was about 1.9:1). Text boxes, which showed no focus ring at all, now do. A self-test pins the palette's contrast ratios.
- **Screen readers can name the fields.** Each input in Settings, Recorder, Export and Workflows is now labelled by the text beside it, and tooltips become help text.
- **Windows High Contrast is honoured**: windows use system colours and stock controls, and capture overlays switch to the high-contrast highlight.
- **Workflow "run" and "editor" steps handle paths with spaces**: `%path%`, `%dir%`, `%name%` and `%ext%` are quoted automatically unless you already put them in quotes. The process handle is released.
- **Command-line values can't be mistaken for flags**: `--out --clean` now means a file named "--clean", not "wipe my settings".
- **Log files are capped** at 5 MB per day (rolled to `.1`).

### Changed
- **.NET 10 (LTS)**: the project, tests, CI and release workflows move from .NET 8, whose support ended on 2026-11-10. One interop call (`Marshal.QueryInterface`) changed signature and was updated.

### Security
- **Settings edited outside the app can no longer launch programs.** SharpSnip records a hash of the external editor, the FFmpeg override and all workflow steps whenever you save in the app. If the settings file changes any other way (a planted portable-mode config, a text editor), `run`/`editor` steps and the FFmpeg override stay blocked, with a toast, until you press Save in Settings. Fresh installs and upgrades record their current settings the first time.

## [0.10.0] - 2026-11-13

### Added
- **Pause and resume recordings**: the Recorder window gains a Pause button (both MP4 and GIF). Paused time is cut, not kept — video frames drop while paused and every later timestamp shifts by the paused span, and the audio captures close a segment file at each pause and reopen on resume, the segments joining back into a single track when the recording stops. The window's clock shows media time, so it freezes while paused, and stopping from a pause works as expected.

### Changed
- **Print Screen is the only hotkey, and it is not optional**: SharpSnip now overrides Print Screen for as long as it runs — the Windows "Print Screen opens Snipping Tool" switch is turned off at startup and **restored to its previous state when SharpSnip exits** (the original state is recorded once and survives crashes, so a later exit still restores the truth). There is no Settings option for it and nothing to conflict, so the "already used by another program" message is gone for good.
- **TesselGUI revision 3 (Carmine) theme**: every window (Settings, Recorder, Workflows, Export) moves from the revision 2 GitHub palette to the current standard — near-black charcoal surfaces, off-white text, and the deep Carmine accent carrying selection, focus and the action buttons.

### Removed
- **Every configurable hotkey**: the menu, full-screen, active-window, repeat-last, per-monitor and preset hotkeys and their Settings fields are gone, along with the Print Screen takeover checkbox. Captures are started from Print Screen, the tray menu, the mode bar's keys once a session is open, or the command line (`--fullscreen`, `--record`, …). Settings saved by older versions load fine — the old keys are ignored — and a preset region is still captured from the tray menu.

## [0.9.2] - 2026-11-13

### Changed
- **Captures never open the editor** (owner direction): the post-capture editor and its Settings option are gone, along with the stored preference — no setting can bring it back. A capture is clipboard + file + workflow, always. The editor remains for deliberate opens only: a past capture from the tray's Recent captures. The Settings auto-effect (Border / Grayscale), which the editor used to apply when it opened, is now applied to the capture itself, so the clipboard image and the saved file carry it.
- **Recording audio mixes by streaming now**: the system + microphone tracks are combined in chunks with an on-the-fly resample instead of loading both tracks into memory at Stop, so long recordings no longer need RAM proportional to their length. The streamed result is sample-identical to the old whole-track mix (pinned by tests).

### Fixed
- **Settings saves are no longer all-or-nothing** (owner field report: the editor option appeared unticked yet the editor kept opening — the stored setting never changed, because every save was being discarded whole when the hotkey registration failed against another program's keys). Validation and applying are per-field now: an invalid or conflicting entry keeps its previous value and is named in a "saved, with notes" warning, and everything else in the same save applies and persists.
- A Settings save no longer silently clears the Recorder's picked region (the save now carries it over, like the other recording preferences).

### Added
- **WGC pre-warm (§1.4)**: at startup SharpSnip warms the capture pipeline on a background thread — the D3D11 device is created once, shared by every capture, and primed with a throwaway frame — so the first screenshot of a session no longer pays the full device + pipeline setup cost. If a capture ever fails on the shared device, the cache is dropped (that shot falls back to GDI) and the next capture builds a fresh one.
- **The Recorder can pick its own region**: a "Pick region…" button drags a fresh rectangle on screen (remembered as the recording region for next time), instead of only reusing the last capture's rectangle — which remains the fallback, and the window now shows which rectangle will be recorded. The monitor/crop resolution moved into tested Core logic (`RegionCrop`).

## [0.9.1] - 2026-11-13

### Fixed
- **Choosing a tool in the mode bar could still take the screenshot** (owner field report on v0.9.0; the v0.8.1 fix probed the physical button state at picker takeover, which races the queued release event — the probe could run after the hardware release but before that release was delivered). Tool switches from the bar now carry their mouse origin through the router, and a Core `ClickGate` decides purely from the event stream: the release that ends the arming click is always swallowed, and capture requires a fresh, complete click of the user's own — the Snipping Tool contract. Keyboard tool switches are unaffected.

## [0.9.0] - 2026-11-13

### Changed
- **Captures no longer open the editor by default** (owner direction): a capture goes straight to the clipboard and its file, with a toast. The editor opens after a capture only when "Open the editor after a capture" is ticked in Settings. Existing installs keep whatever their saved setting says — untick it once in Settings to get the new behavior.

### Added
- **Workflows can convert recordings**: a `format:` step in a recording workflow now names an FFmpeg preset (`format: webm`, also av1, h264, mkv, gifhq, mp3, m4a) and converts through the bundled FFmpeg, continuing the chain with the converted file — so "record → make a WebM → copy it to the share folder" is one hands-free chain. Still workflows keep using image formats, and mismatches (a preset on a still, an image format on a recording, FFmpeg missing) stop the chain with a plain reason.

## [0.8.1] - 2026-11-13

### Fixed
- **Mode bar no longer captures by itself** (owner field report on v0.8.0): every picker confirms on mouse-button release, so the release of the very click that chose a tool in the bar landed in the new picker as its capture click — choosing Window instantly "captured" the window under the bar. A picker that takes over while the button is still held now swallows that stranded release; tools arm on the bar click and capture on the next full click, as expected.

## [0.8.0] - 2026-11-13

### Added
- **Workflows** (ShareX-style after-capture chains, fully local): named step lists — copy, format, effect (Border/Grayscale), external editor, run a program with %path%/%dir%/%name%/%ext% — assigned to captures and recordings in Settings, managed in their own window, and runnable by hand with `--run-workflow NAME --file PATH`.
- **Animated APNG**: interval captures can save APNG alongside GIF (hand-written APNG writer; a still .apng export is a proper one-frame APNG).
- **Recording output size**: Original / 1080p / 720p / 480p cap in the recorder window and as a setting; never upscales; applies to MP4 and GIF recordings (`--size` on the CLI).
- **FFmpeg export** (bundled LGPL FFmpeg, owner-approved): tray *Export with FFmpeg…* converts recordings and GIFs to WebM (VP9), AV1, H.264 MP4 (Windows encoder), lossless MKV, palette GIF, MP3 or M4A, with a custom-arguments mode for a user-supplied build; `--export PRESET --file PATH [--out PATH]` on the CLI; Settings FFmpeg override path; license and source notice in THIRD-PARTY-NOTICES.md. The SharpSnip code itself still uses no third-party packages.

## [0.7.0] - 2026-11-13

### Added
- Integration pack: **Recent captures** in the tray menu (the newest stills and recordings from the output folder — stills reopen in the editor, recordings play in your default player) and an **External editor…** button in the editor (path set in Settings; saves, then opens the file in that program). Live screen drawing arrived with the recording extras.
- Capture completion pack: **Freehand capture** (mode bar or H — draw an outline; the bounding box is captured and everything outside the outline becomes transparent), a **preset-region hotkey** (set the region in Settings from your last capture, give it a hotkey, or use the tray's "Capture preset region"), and a **loupe colour readout** — the magnifier now shows the pixel under the cursor as #RRGGBB, its RGB values and its screen position.
- Editor completion pack: **Step tool** (click to drop numbered markers 1, 2, 3…), **Resize…** (new pixel dimensions with aspect lock), **Watermark…** (corner or tiled diagonal text), **Brightness/Contrast sliders** with Apply B/C, **Replace text…** (OCR find & replace — the original is covered with the surrounding colour and the new text drawn in), and an **Auto effect** setting (None / Border / Grayscale) applied when a capture opens. All are undoable like every other edit. (Also fixed: saving Settings no longer resets the recording preferences to defaults.)
- GIF recording: the Recorder window's Format picker (or `--gif`) records straight to an animated GIF with real frame timing — silent, capped at 20 fps, for short shareable clips.
- Draw on screen: a live annotation overlay (tray item, or the Recorder window's button) — draw with the mouse over any monitor; the strokes appear in captures and recordings as they happen. Keys 1–5 change the pen, C clears, Esc finishes.
- Recording limits and scheduling: optional max-minutes and max-size stops (Recorder window fields, CLI `--max-mb`), and a one-shot scheduled recording — set a start time and duration in the Recorder window, or `--record N --at HH:MM` on the command line.
- Webcam picture-in-picture for recordings (Recorder window checkbox + corner picker, CLI `--webcam [--webcam-corner C]`), composited with a tested layout engine, plus recording quality presets (Low / Medium / High / Ultra) in the window and via `--quality`.
- Recording audio: system sound (WASAPI loopback) is recorded by default and the microphone can join it (Recorder window checkboxes, CLI `--mic` / `--no-audio`); the two tracks are mixed and muxed into the MP4 when you stop. A missing audio device never blocks a recording — that source simply drops out.
- Screen recording: `--record N [--monitor K] [--fps F] [--region X,Y,W,H] [--out FILE]` records a monitor — or one rectangle of it — to MP4 (H.264, hardware-accelerated MediaTranscoder over the WGC stream, cursor included). In the app, the tray's "Record screen…" opens a small recording window (monitor picker, "last capture region" option, frame rate, Start/Stop with elapsed time) and "Stop recording" finishes from the tray; recordings land in the output folder with a toast.
- Windows.Graphics.Capture backend for stills (owner-approved program: completion pack + recording suite, 2026-11-13 — this is its foundation slice). Captures now try WGC first and fall back to GDI BitBlt automatically, with the serving backend named in the log. WGC keeps working where GDI returns black — hardware overlays, DRM video, some games. A WGC frame that arrives entirely black is treated as a failure, not a picture, and also falls back. The frame-assembly copy (`PixelBlit`) is unit-tested in the Core layer.

## [0.6.1] - 2026-11-13

### Changed
- Print Screen replaces Snipping Tool **by default**: on a first run (or any profile that never stored the choice) SharpSnip now applies the takeover itself at startup — the live Windows switch value is recorded, the switch turned off, and Print Screen becomes the menu hotkey. Unticking the Settings option still hands everything back exactly as before.
- The default output folder is now the user's Pictures folder itself (was a SharpSnip subfolder inside it). A folder set in Settings still wins.
- The Settings window follows the TesselGUI revision 2 design standard (GitHub scheme): dark surfaces, 1px edges, Segoe UI, green Save action, themed text boxes, combo boxes and check boxes. The OS title bar is unchanged.

### Fixed
- Settings: the Cancel button did nothing. The window is shown modeless, where the old `IsCancel`/`DialogResult` wiring is inert — Cancel (and Esc) now close the window explicitly, and Save closes it the same way after applying.

## [0.6.0] - 2026-11-13

### Added
- Mode bar: the mode menu is now a Snipping-Tool-style tab that slides down from the top-centre of the screen (design picked by the owner from rendered mockups) — icon buttons with labels underneath for Element, Region, Window, Full screen (this monitor), Scrolling and Delay (click cycles it), plus a close button. It replaces the text HUD; every keyboard shortcut works exactly as before (E/R/W/S/F/D/C, 1..9, Space, Esc), and Fixed-size region stays on its `S` key.
- Settings → "Print Screen replaces Snipping Tool": turns off the Windows switch that gives Print Screen to Snipping Tool and makes Print Screen SharpSnip's menu hotkey. The previous switch value and menu hotkey are remembered and restored when the option is unticked, and `--clean` restores them too.
- Tray icon can be hidden from its own context menu ("Hide tray icon"). Running SharpSnip again while it is running in the background brings the icon back and opens Settings.

## [0.5.0] - 2026-11-13

### Added
- Editor whole-image adjustments: Invert, Grayscale, Flip horizontal, Flip vertical and Rotate 90° buttons. Each applies to the flattened image and swaps it in as the new base (annotations baked in, exactly like Crop), and Undo restores the previous image. The pixel math lives in the tested pure-logic layer (`PixelAdjust`), which also carries a brightness/contrast operation whose editor control is still to come.
- Editor "Redact": one click finds sensitive text in the capture — emails, URLs, payment cards (Luhn-validated, so random numbers are left alone), IPv4 addresses, phone numbers, and long letter+digit tokens shaped like API keys — and covers each with a black box annotation (undoable like any other edit). Detection and span-to-box mapping live in the tested pure-logic layer (`Redactor`), reusing the OCR line grouping; it runs fully offline.
- Editor "Copy text": recognises the text in the capture with the OCR engine built into Windows (Windows.Media.Ocr, offline, no package) and copies it to the clipboard in reading order. Reading-order assembly (line grouping, ordering) lives in the tested pure-logic layer (`OcrText`); when no OCR language is installed the status line says so and how to add one.
- Scrolling capture: pick a scrollable element (tray → Scrolling capture…, or [C] in the mode menu) and SharpSnip captures its full content as one tall image. Uses the element's UIA ScrollPattern when available (planned strip offsets, exact composition, original scroll position restored afterwards); otherwise falls back to synthetic wheel scrolling stitched by measured strip overlap, stopping at the end of content. Bounded at 40 strips / 32,767 px. Strip planning, composition and overlap detection live in the tested pure-logic layer (`ScrollStitch`).

## [0.4.0] - 2026-11-13

### Added
- PDF export: captures can be saved as a single-image PDF (Settings format, editor save, `--out file.pdf`) — hand-written writer in the pure-logic layer (`PdfWriter`, no package), pixels embedded losslessly (Flate), page sized to the image at 96 dpi. Cross-verified with Poppler: `pdfinfo` reads the metadata/page size and `pdfimages` extracts the embedded image pixel-exact.
- CI workflow (`.github/workflows/ci.yml`): build + self-test on windows-latest for pushes and PRs. Takes effect when these commits are pushed; AUDIT.md notes workflow files on this account may need a browser-side approval.
- Animated GIF for interval capture: when the format is GIF, an interval run (tray or `--interval`) now produces one looping `animation.gif` — frame delay equals the interval — instead of a folder of still GIFs. Frames are quantised by WPF to a 256-colour palette and streamed through a hand-written GIF89a writer in the pure-logic layer (`GifWriter`, no package), so memory stays at one frame. The writer's output was cross-verified with an independent decoder (Pillow) as well as the self-test's own decoder. A single capture in GIF format remains a still image.
- Export formats BMP, GIF and TIFF (in-box WPF encoders), alongside PNG and JPEG: selectable in Settings, honoured by interval capture, and chosen by extension for `--out FILE`. Previously any `--out` path that was not `.jpg` was silently written as PNG bytes under that name; the written bytes now always match the file name.
- Format policy lives in the tested pure-logic layer (`ImageFormats`): aliases canonicalise (`jpeg` → `jpg`, `tiff` → `tif`, case-insensitive), unsupported formats fall back to PNG in settings, and JPEG/BMP/GIF flatten alpha while PNG/TIFF keep it.

### Changed
- One existing self-test fixture used `gif` as an example of an unsupported format; it now uses `webp` (still unsupported — WPF has no WebP encoder).
- Self-test: 210 checks.

### Fixed
- "Repeat last" now survives a restart: the last capture rectangle is stored in settings (validated on load; re-checked against the current desktop before use, as before).
- Auto-generated save names can no longer overwrite an earlier capture when two saves land in the same millisecond; they gain a `-2`, `-3`, ... suffix instead. Paths named explicitly with `--out` still overwrite, as asked.
- Capture post-processing uses one pixel buffer instead of three full-frame copies, and the alpha/matte logic moved into the tested pure-logic layer (`CapturePixels`).
- Daily log files are now pruned after 30 days (previously they accumulated forever; `--clean` still removes everything).

## [0.3.0] - 2026-11-12

### Added
- Fixed-size region mode (`S` in the menu): a W×H frame follows the cursor, arrows nudge 1 px (Shift = 10), click or Enter captures. Size set in Settings (default 1280×720).
- Interval capture: tray toggle, or `--interval N --count M [--all | --monitor K] [--out DIR]`. Frames go to a new `Interval-<time>` folder as `frame-00001`, ... No clipboard. Stops after 3 failed frames in a row.
- Per-monitor hotkeys: one hotkey per monitor, default `Ctrl+Alt+Shift+1..4` (Win+Shift+digit is reserved by Windows). Up to 9, set in Settings.
- CLI `--monitor N` for `--fullscreen`.
- Settings: monitor hotkeys, fixed width/height, interval seconds. All hotkeys checked for duplicates together.
- Self-test: 98 checks.

## [0.2.0] - 2026-11-12

### Added
- Active-window hotkey (`Win+Shift+W`): foreground window frame straight to clipboard and file.
- Repeat-last hotkey (`Win+Shift+R`, also in the tray menu): same screen rectangle as the previous capture (kept for the session).
- Both honour the default delay and re-read the target after the countdown.
- Settings: two new hotkey fields; all four hotkeys are checked for validity and duplicates, and a taken hotkey restores the previous set.
- Self-test: 4 new checks (80 total), including loading a v0.1 settings file.

### Changed
- Instant full-screen, active-window and repeat-last share one capture pipeline.

## [0.1.0] - 2026-11-12

First build, implementing blueprint v2.

### Added
- Element picker on UI Automation with sibling/parent/child/container navigation and region fallback.
- Region picker: 8 handles, move/resize, size read-out, magnifier, window-edge snapping.
- Window picker with client-area toggle.
- Full-screen picker (current / all / numbered monitor) and one-shot full-screen hotkey.
- Capture delay 0/3/5/10 s with cancellable countdown chip excluded from capture.
- Multi-monitor, mixed-DPI stitching in physical pixels; matte fill for L-shaped layouts.
- Editor: pen, highlighter, arrow, rectangle, ellipse, text, blur, crop, undo/redo, copy, save, metadata panel.
- Clipboard (PNG + bitmap), atomic PNG/JPEG export, timestamped file names.
- Tray icon, settings window, JSON settings with quarantine of corrupt files, portable mode, local logs.
- Command line: `--fullscreen`, `--clean`, `--verbose`, `--version`, `--help`.
- Dependency-free self-test project (76 checks) for all pure logic.

### Known gaps
See [AUDIT.md](AUDIT.md): Windows.Graphics.Capture, WebP, HDR badge, DRM detection, Windows share sheet.
