# Windows release checks

## Snipit 0.49.0 candidate

- The manual **Release** workflow stages the MSI, PortableApps package,
  SHA-256 checksums, and the 0.49.0 notes from the changelog. This workflow
  cannot publish.
- Test the exact staged MSI and PortableApps package on Windows 11 x64.
  Keep the results separate. For the MSI, check a clean install, Windows
  Settings uninstall, upgrade from 0.48.0, recording, and the old EXE refusal.
  Record a synthetic card with the actual Recorder, stop and reopen the review,
  export a selected range, open a still, and confirm the original stays intact.
  Run the synthetic clip and frame tests separately; neither replaces this path.
  Check the automatic tray launch using `tests/Test-MsiLaunch.ps1` on
  exact staged files: full UI install and MSI upgrade start one ordinary
  user app, a second launch request leaves it alone, and quiet/basic/UI
  opt-out, repair, uninstall and interactive failure do not start Snipit.
  The launch happens on client UI success, not in the install transaction.
  Also qualify default full-UI upgrade of the exact running idle 0.48.0 tray;
  verify its clean exit and the new ordinary-user startup once, with retained
  preferences and library. Busy editor/recording and quiet running upgrades
  must refuse safely and preserve the old process/data. Follow the [running
  upgrade qualification](msi-poc/README.md#running-upgrade-qualification).
  Run the asymmetric [recording orientation test](../docs/RECORDING-REVIEW.md#real-recording-orientation-and-duration) on the exact installed build, for both cropped and whole-monitor captures, including a stationary desktop.
  Separately qualify the explicit software MP4 format choice and CLI flag against the same synthetic orientation/duration fixture; test retained preference, GIF conflict, and exact hardware preparation failure recovery without automatic recording restart. Verify no output is published on failure. Synthetic encoder-only output is not equivalent to the Recorder or WGC path.
  Confirm screen-only recording: the Recorder has no camera options and the compiled App has no camera or device-enumeration references. Test legacy webcam arguments and malformed recording arguments for exit 2 before settings, waiting, capture or output; verify retained MP4 system sound and opt-in microphone settings, GIF silence, and `--no-audio` overriding `--mic`. Do not open a camera. Test pending preparation ownership and cancellation (double start, stale scheduled callback, cancellation before publish, cleanup not confirmed requiring restart), using deterministic/offscreen proofs plus isolated native recording qualification; canceled starts must never publish or change saved preferences.
- Verify the radial launcher and searchable tray palette with actual Windows tray input and pointer selection. Exercise actual Print Screen, both tray Capture entry points and keyboard Ctrl+1 with Radial and persisted Classic, second-press dismissal, active picker cancellation and unchanged Quick Mode. Check actual capture without launcher pixels and recording/audio settings without starting a recording. Follow the launcher scenarios in [the test plan](../docs/TEST-PLAN.md).
- Qualify the new shortcut diagnostics with an actual native RegisterHotKey conflict fixture, explicit own-message receipt, timer boundary in Quick Mode, alternate binding conflict and persistence, and exact Windows Print Screen setting restoration (absent/0/1). Use the [capture shortcut qualification](../docs/capture-shortcut-qualification.md); the simulated state tests cannot replace actual Windows delivery.
- Open Settings from the actual MSI-installed copy. Verify Start at login is available, opt-in creates the matching ordinary-user Run command, restart retains the setting, and disabling removes only the owned value. Exercise a synthetic conflicting value and portable copy without changing unrelated startup entries; turn off before final uninstall. Verify actual enabled and disabled behavior across Windows sign-in; do not infer real Windows logon execution solely from registry readback.
- Qualify Text Capture against a synthetic local OCR image, then verify five, six and seven outer tools plus the independent center, preserving a customized six-position 0.48.0 profile through upgrade. Exercise real dropdowns, preview, duplicate swap, Save/reopen/relaunch, Cancel and reset; use actual Windows keyboard/pointer at 100%, 125%, 150% and 175% scaling (the owner-approved maximum for this release; actual higher-DPI behavior remains unqualified), small-work-area list fallback, and edge clamping. Verify matching appearance for all affected surfaces, Dark/Light/System and High Contrast, every accent, and Save/Cancel. Configure Audio and verify Recorder remains idle. Verify actual local Escape from each picker/countdown returns only to its originating radial/classic launcher, the advanced toolbox backs out a step, whole-session cancel does not reopen, active scrolling cancellation restores scroll position, and independent Recorder region cancellation returns to Recorder. See the detailed launcher scenarios in the test plan.
- For the old EXE test, use the published v0.41.1 package. The MSI must
  refuse it without changing files or registration. The old uninstaller
  can remove other files in its program folder. Follow the
  [backup-first steps](../README.md#move-from-an-older-exe-installation)
  before you run Windows Settings removal. Verify the copied fixture files
  and confirm that a new MSI installation succeeds after old removal.
- PortableApps still uses the pinned CrimsonInstall tool to stage the
  tree and the official PortableApps.com tool to compile the package.
  Check the compiled launcher and portable data separately. Move the package with its Data folder, then reopen an indexed capture and an editable project.
  Save a new capture after the move. Verify output in Data and in a separate test folder.
  Confirm that a normal launch records a custom output folder under Data before moving the package.
  Run the [scrolling and portable output checks](../docs/SCROLLING-CAPTURE.md) against the candidate.
  Do not use the old EXE migration steps on a portable copy.
- CrimsonInstall normally needs a release from current main. For v0.17.0,
  the check accepts only the reviewed commit pair in the script. GitHub
  must confirm that the one later commit modified only AGENTS.md. The
  pinned release still needs successful CI, an exact tag and asset match,
  and a matching package digest. No other commit can use this exception.
- Use **Promote a verified Snipit stage** only for the exact staged files.
  Give the stage run, source commit, archive hash, and both tested package
  hashes. Leave **publish** off for a rehearsal. Do not publish without
  passing native evidence for both packages.

## Legacy Setup reference

The older CrimsonInstall Setup uses `packaging/installer.toml` and
`packaging/build-setup.ps1`. Its 0.29.1 Inno Setup comparison tests are
historical EXE evidence, not proof for the 0.42.0 MSI. Keep the pin in
`packaging/crimsoninstall.json` current for the PortableApps stage.
