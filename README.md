# Snipit

Screenshot apps,\
elements, anything!

Windows capture tool with an **element picker**: hover any button, toolbar, pane or window, click, and capture exactly that rectangle. Region, window and full-screen (single monitor or all monitors, mixed DPI) are built in, plus a capture delay, optional capture-time redaction and text copy, and a recording feature. Captures open in a built-in editor: annotate with pen, arrows, lines, shapes, a highlighter, text, numbered steps and callouts, blur or pixelate sensitive areas, undo and redo, then save, copy or pin the result to the screen. Anything deeper belongs in an external editor you point Settings at.

Offline only. No telemetry, no accounts, no network code.

> **Status v0.33.3.** The capture viewer is a full editor again, and its annotations are objects: draw an arrow, box, ellipse, line or label, then click it to select, drag to move, drag a grip to resize, or press `Delete` — with smooth `Ctrl`+wheel zoom, middle-drag panning, and an undo history measured in bytes rather than steps. Save and Copy flatten the objects into the image at native resolution, off the UI thread. A single tray click now opens a tall panel of cards holding every action instead of a long menu. Also new: a 30-second delay step, the TGA save format, multi-page PDF (tray → **Combine images into a PDF…**), WMV export through the bundled FFmpeg, and mirror and round shaping for the webcam recording overlay. Settings and CLI JSON are source-generated, the OCR engine is released when idle, and element picking no longer walks the UI tree on every pointer move.

> **Status v0.29.0.** Snipit is now a capture-only product: the mini annotation editor and the Draw-on-screen overlay are gone (baked pixels at capture time are the only visual effects). The optional auto-effect, copy-text and sensitivity-redaction are baked into captures at capture time. The capture history opens a thin viewer that hands the capture to the clipboard, file, external editor and Explorer — it edits nothing.

> **Status v0.28.4.** Press Print Screen again while the capture toolbox is open to cancel the activation (an undo — the pick is discarded and no capture is taken), and the capture interface now leaves the screen as soon as the capture is done. v0.28.3 made successful still captures silent (save/clipboard failures can still show alerts), added grouped, scrollable Settings with Save and Cancel always visible, and lets you paste a capture into File Explorer as a JPG. v0.28.2 compressed the portable ZIP, cutting its download size by 58.5% in the Windows benchmark. v0.28.1 added Start at login for installed copies, a Settings option to turn it off, and removal of `Uninstall.exe` while preserving settings. v0.28.0 added Quick Mode for instant Print Screen capture and made normal region capture finish on mouse release. v0.27.0 added click-by-click polygon capture in Freehand mode. v0.26.0: The Connector tool draws an elbow line with endpoint dots (L when single-key shortcuts are enabled). v0.25.8: Self-test split into per-area files; version read from one place. v0.25.7: Uninstall guidance for the Print Screen override. v0.25.6: Release workflow actions and the SeanPak packager are pinned. v0.25.5: Settings Save no longer resets effect settings; editor letter-key shortcuts can be turned off. v0.25.4: Muted text lightened to pass WCAG AA contrast. v0.25.3: Editor edits run off the UI thread; undo history uses a 512 MB estimated budget for whole-image edits. v0.25.2: Triple-Esc panic exit and visible contained errors. v0.25.1: Workflow trust hash is now keyed per user. v0.19.0: Region capture can combine several areas into one image. v0.18.0 added a Cut out tool; the editor has a Cut out tool that removes a strip and joins the sides. v0.17.0 added an Effects… dialog for Frame, Shadow, Torn and Wave sizes. v0.16.0 renamed SharpSnip to Snipit. Earlier releases introduced the movable capture mode bar, colour picker, and Frame, Shadow, Torn and Wave editor effects. See [CHANGELOG.md](CHANGELOG.md) for version history and [AUDIT.md](AUDIT.md) for verification status.

## Uninstalling and Print Screen

While Snipit runs it switches off Windows' "Print Screen opens Snipping Tool" setting, and it hands the setting back when it exits, crashes or you log off. If Snipit was killed hard (power loss, Task Manager) the setting can stay off. **The uninstaller now runs `Snipit.exe --restore-printscreen` before it removes anything, so a leftover setting is handed back as part of uninstalling.** If that step ever fails, the manual path still works before you uninstall: exit Snipit from its tray menu; if it was killed, run `Snipit.exe --restore-printscreen` first.

**Windows field test (v0.16.0).** Sean tested the installer and portable build, verified the live UI and Print Screen behavior, and confirmed that SharpSnip settings carried over and uninstall cleaned up the installed build. [Full test results](CHANGELOG.md#windows-field-verification)

## Features

The installer enables **Start at login** by default. To turn it off, clear **Start at login** in tray → **Settings** and select **Save**.

| Mode | What it does |
|---|---|
| Element | UI Automation hit-test under the cursor. `Tab` next sibling, `PgUp`/`PgDn` parent/child, `Ctrl+Wheel` expand to container. Falls back to region when an app exposes no UIA. |
| Scrolling | Pick a scrollable element (tray → Scrolling capture…, or `C` in the mode menu) and capture its full content as one tall image — UIA ScrollPattern when available, wheel-and-stitch otherwise. |
| Region | Drag and release to capture. To adjust or combine areas, hold Shift when starting the first drag. Move or resize the staged selection, or press A to keep it and draw another. Click inside the current selection or press Enter to capture. |
| Freehand | Drag an outline, or click corners for a polygon (click the first point, double-click the last point or press Enter to finish; Backspace undoes) (`H` in the menu); the bounding box is captured. Save as PNG to preserve transparency outside the outline. |
| Text | Drag a box around on-screen text (`T` in the menu, or tray → **Copy text from screen…**): the built-in Windows OCR reads it, the whole text lands on the clipboard, and a themed panel over the box opens the text for selecting — copy the selection or everything. No image is saved. |
| Recording | Record a monitor or region to MP4 — system sound and microphone mixed in, optional webcam picture-in-picture, quality presets, time/size limits, one-shot scheduling — or straight to animated GIF. Tray → Record screen…, or `--record`. |
| Window | Window under cursor, full frame or client area only (`C`). |
| Full screen | One monitor, all monitors, or a chosen monitor (`1`..`9`). Mixed DPI and L-shaped layouts are stitched 1:1 in physical pixels. |
| One-shot full screen | From the command line (`--fullscreen`, also `--all` / `--monitor N`): capture straight to clipboard and file, no UI. |
| Active window | The foreground window, from the menu's Window mode. |
| Delay | 0 / 3 / 5 / 10 / 30 s countdown for menus and tooltips. `Esc` cancels. The countdown chip never appears in the image. |
| Capture editor | Shows a recent capture from the tray menu (or the one just taken), its metadata and capture details, and edits it: arrow, line, rectangle, ellipse, text and numbered steps as separate objects, plus privacy tools (blur, mosaic) that bake in. **Click any annotation to select it, drag to move, drag a handle to resize, Delete to remove, double-click a label to retype it**, nudge with the arrow keys and step through objects with Tab. `Ctrl`+wheel or `Ctrl`+`+`/`-` zooms (10–800%) around the pointer, middle-drag pans, `Ctrl+0` fits and `Ctrl+1` shows 100%; captures larger than the window scroll. Bounded undo/redo (`Ctrl+Z`/`Ctrl+Y`). Copy and Save flatten the objects into pixels off the UI thread; pin keeps the result on screen. |
| Auto-effect | Optional Border or Grayscale applied to every still capture (baked in, at capture time). |
| Copy text | Optional: recognise the text in a capture with the built-in Windows OCR and copy it to the clipboard alongside the image. |
| Redact | Optional: scan the capture's text for emails, cards, IPs, phone numbers and key-shaped tokens, and cover every match with a black box before it is saved. |
| Pin to screen | Editor → **Pin**: the capture floats above every window; drag to move, mouse wheel to resize, ✕ or Esc to unpin. |
| Combine to PDF | Tray → **Combine images into a PDF…**: pick several images, get one multi-page PDF in the output folder. |
| Webcam overlay | Recorder options add **Mirror webcam** (natural self-view) and **Round webcam** (circular bubble). |

Paste a capture into an image-aware app as PNG or bitmap, or paste into a File Explorer folder to copy a JPEG file. JPEGs staged for the clipboard live in the `clipboard` subfolder of Snipit's data directory. Snipit checks for retired files on later clipboard writes and keeps them for at least 24 hours after it first sees that the clipboard no longer references them. The image saved to your output folder uses the format selected in Settings. Successful still captures are silent. If copying fails, Snipit still saves the image.

## Use

| Action | Default |
|---|---|
| Open capture toolbox | **Capture** in the tray panel (left-click the tray icon), or press Print Screen with Quick Mode off |
| Cancel the toolbox | Press Print Screen again while it is open (it cancels the capture session; Esc backs out one step) |
| Full screen | `D` for the current monitor, `F` for all monitors, or `1`–`9` for a numbered monitor in the mode bar |
| Active window | Window mode in the mode bar |
| Repeat last capture | Tray menu |
| Fixed-size region | `S` in the menu |
| Interval capture | tray menu, or `--interval N --count M` (in GIF format the run becomes one looping `animation.gif`) |
| Tray panel | left-click the tray icon (right-click keeps the short menu) |
| Quit Snipit | **Exit** at the bottom of the tray menu |
| Select an annotation | click it — a dash outline and grips appear |
| Move / resize / delete an annotation | drag the object, drag a grip, `Delete` (arrow keys nudge, `Tab` steps through objects) |
| Zoom / pan the editor canvas | `Ctrl`+wheel or `Ctrl` `+`/`-`, middle-drag; `Ctrl+0` fits, `Ctrl+1` is 100% |
| Retype a text label | double-click it |

**Click the tray icon once** to open the tray panel: a column of cards holding every action (Capture, Record, Library, App), with Quick Mode and the compact menu on its header row. The tray menu itself is now short — the four most-used actions, Stop recording, Quick Mode and Recent captures, with **Exit** as its last row — and stays on a right-click. Choose **Show capture launcher** from that menu (or the panel) to open the half-honeycomb panel at the top of your screen. It gives you shortcuts to the capture toolbox, all-screen capture, recording, on-screen drawing, opening an image in the editor, and Settings.

The capture toolbox is a bar that slides down from the top of the screen. Click a mode, or use its key: `E` element, `R` region, `W` window, `S` fixed-size region, `H` freehand, `T` text, `F` all monitors, `D` this monitor, `1`..`9` monitor N, `Space` cycles delay, `Esc` cancels. Right-click acts as `Esc`. A preset region can be captured from the tray menu.

Output folder, format (PNG/JPEG/BMP/GIF/TIFF/PDF/APNG/TGA), delay and more are in tray → Settings. Print Screen is Snipit's only global hotkey. It opens the capture toolbox by default. Enable **Quick Mode** in the tray menu to capture the target selected under **Settings → Full-screen target** immediately, with no countdown. Snipit copies and saves the capture and runs its configured capture workflow. Quitting Snipit restores the Windows Print Screen setting. Captures land in your Pictures folder unless you pick another, its windows follow the TesselGUI revision 3 (Carmine) design standard, and the tray icon can be hidden from its own menu — running Snipit again brings it back. Settings and logs use an existing `%APPDATA%\SharpSnip` directory, including any saved Print Screen recovery record. Fresh profiles use `%APPDATA%\Snipit`. A `data` folder beside `Snipit.exe` takes precedence for portable copies. Keep that folder alongside the new executable when switching a portable copy.

**Portable copies.** The portable download is a PortableApps.com package, `SnipitPortable_<version>.paf.exe`. Run it once and it unpacks Snipit into a folder you pick. Settings and logs live in that folder's `Data` folder. Run a newer package over the same folder to upgrade: the app is replaced, your `Data` is kept. A portable copy writes nothing to Windows: no registry entries, no Start-at-login entry, and quitting it hands the Print Screen switch back, same as an installed copy.

### Switching from SharpSnip

Close SharpSnip before opening Snipit. The Snipit installer installs Snipit as a separate app, so remove the old entry separately when you are ready. Before uninstalling an old copy with an outstanding Print Screen override, use its `--restore-printscreen` option. Update scripts and shortcuts to use `Snipit.exe`. Historical tags and downloads through v0.15.0 keep the SharpSnip name.

`Snipit.exe --clean` deletes settings and logs in the selected data directory. That includes the old `%APPDATA%\SharpSnip` directory when Snipit uses it.

### Command line

```
Snipit.exe --list-monitors
Snipit.exe --fullscreen [--all | --monitor N] [--delay N] [--out FILE] [--no-clipboard]
Snipit.exe --record N [--monitor K] [--fps F] [--quality Q] [--region X,Y,W,H] [--mic] [--no-audio] [--webcam] [--gif] [--max-mb M] [--at HH:MM] [--out FILE]
Snipit.exe --restore-printscreen   # hand the Print Screen key back to Windows (after a crash, or before uninstalling)
Snipit.exe --clean        # delete settings and logs
Snipit.exe --verbose | --version | --help
```

Use `--list-monitors` to pick a monitor number in a script. It returns JSON with
each monitor's number, physical pixel position and size, DPI and primary-display
flag. It does not capture pixels or use the clipboard. A one-shot capture that
names a missing monitor stops instead of capturing another one. Use
`--no-clipboard` and an explicit `--out` path when you only want a screenshot file.


## Build

Needs the .NET 10 SDK on Windows 10 1809 or later (x64).

```
dotnet build src/Snipit.App -c Release
dotnet run --project tests/Snipit.SelfTest     # logic tests, runs anywhere
pwsh -File tests/Test-Cli.ps1                  # Windows Release build, no screenshots
```

No third-party packages are used in Snipit's code (WPF, Windows Forms for the tray icon, UI Automation and Win32/WinRT only). Release builds bundle an LGPL build of FFmpeg for the export feature — a separate program you may replace or remove; see [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).

## Documents

[CHANGELOG](CHANGELOG.md) · [DESCRIPTION](DESCRIPTION.md) · [AUDIT](AUDIT.md) · [REVIEW](docs/REVIEW.md) · [ARCHITECTURE](docs/ARCHITECTURE.md) · [CREDITS](CREDITS.md) · [ROADMAP](docs/ROADMAP.md) · [TEST-PLAN](docs/TEST-PLAN.md) · [BLUEPRINT](docs/BLUEPRINT.md)

## Screenshots

None yet. They must come from real runs on Windows; the exact capture list is in [docs/TEST-PLAN.md](docs/TEST-PLAN.md#screenshots-to-capture).

## License

MIT. See [LICENSE](LICENSE).
