<p align="center"><img src="assets/icon.png" width="96" alt="Snipit icon"></p>

<h1 align="center">Snipit</h1>
<p align="center"><strong>Capture, annotate, record and copy text locally.</strong></p>
<p align="center">An offline Windows capture tool with a customizable radial launcher, an editor and a capture library.</p>

<div align="center">

[English](README.md) · [Español](docs/i18n/README.es.md) · [Français](docs/i18n/README.fr.md) · [Deutsch](docs/i18n/README.de.md) · [Italiano](docs/i18n/README.it.md) · [Português (Brasil)](docs/i18n/README.pt-BR.md) · [Polski](docs/i18n/README.pl.md) · [日本語](docs/i18n/README.ja.md) · [简体中文](docs/i18n/README.zh-Hans.md)

[![Release](https://img.shields.io/github/v/release/SeanShaffer88/Snipit?label=release)](https://github.com/SeanShaffer88/Snipit/releases/latest) · [![CI](https://github.com/SeanShaffer88/Snipit/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/SeanShaffer88/Snipit/actions/workflows/ci.yml) · [![Windows](https://img.shields.io/badge/Windows-11%20x64-blue)](#start-here) · [![License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

[Setup MSI](https://github.com/SeanShaffer88/Snipit/releases/download/v0.48.0/Snipit-v0.48.0-x64-Setup.msi) · [PortableApps](https://github.com/SeanShaffer88/Snipit/releases/download/v0.48.0/SnipitPortable_0.48.0.paf.exe) · [SHA-256](https://github.com/SeanShaffer88/Snipit/releases/download/v0.48.0/SHA256SUMS.txt) · [Release notes](https://github.com/SeanShaffer88/Snipit/releases/tag/v0.48.0)

[Quick start](#start-here) · [Troubleshooting](#help-and-reference) · [Changelog](CHANGELOG.md)

</div>

**Current stable release: 0.48.0.** Settings now shows shortcut registration and provides an eight-second test without capture. A timeout does not prove another app intercepted the key; WinRust guidance is advisory and Snipit does not change third-party settings. Capture from the tray remains available. See the [release notes](https://github.com/SeanShaffer88/Snipit/releases/tag/v0.48.0).

The linked localized quick guides are machine-assisted and await native-language review. The English README remains the detailed reference; translated documentation does not promise a localized application interface.

**On this page:** [Start here](#start-here) · [Screenshots](#screenshots) · [Guide](#help-and-reference) · [Changelog](CHANGELOG.md)

## Start here

[**Download for Windows (x64)**](https://github.com/SeanShaffer88/Snipit/releases/latest). Choose **Setup** for a clean Windows 11 x64 installation. If you used an earlier EXE installer, [back up your files before you uninstall](#move-from-an-older-exe-installation). Choose **PortableApps** for a copy you can move. After you unpack it, run `SnipitPortable.exe`.
>
> A successful interactive MSI installation or major upgrade opens Snipit
> in the tray. Quiet installs, repairs and removals do not launch it.
> For an MSI upgrade, Setup closes a verified idle installed tray process gracefully
> and starts the new version after success. Save open work and stop active recordings
> first; if Setup cannot confirm a safe close it stops without force. Older versions
> with uncertain activity may require exiting Snipit from its tray before retrying.
> Portable/other-user copies are never closed. To skip launch on a standard
> interactive MSI install, use `msiexec /i "path-to-setup.msi" SNIPIT_LAUNCH_AFTER_INSTALL=0`.

Press **Print Screen** or choose **Capture** in the tray panel. Print Screen is the default shortcut; you can choose an alternative under **Settings > Hotkeys**. See [how to restore the key](#uninstalling-and-print-screen) if Windows does not get it back when Snipit closes.

**In v0.42.0:** Use the Capture Library to find captures or reopen editable projects. The release also adds the screen ruler, a blank whiteboard, and one-time scheduled screenshots. Find saved projects under **Capture Library > Projects**.

See the [current release notes](https://github.com/SeanShaffer88/Snipit/releases/tag/v0.48.0) and the [Unreleased changelog](CHANGELOG.md#unreleased) for changes that are not in the current download.

## Move from an older EXE installation

**Back up your files before you uninstall.** In a test of the published
Snipit 0.41.1 EXE, Windows Settings removed another file from the old program
folder. The new MSI does not remove the old copy.

1. Find the shortcut for your old installed copy. Right-click it, select
   **Properties**, then select **Open File Location** on the **Shortcut** tab.
   This opens the actual program folder, including a custom folder. If Start
   opens a folder with a shortcut, open that shortcut's **Properties** and
   check the **Target**. Do not guess the path.
2. Check your capture output folder in Snipit Settings, then close Snipit.
   Copy files you want to keep from the old program folder. Also copy your
   captures and your settings folder (`%APPDATA%\Snipit` or, if in use,
   `%APPDATA%\SharpSnip`). Put all copies in a separate folder **outside the
   old program folder**.
3. Open the backup folder in File Explorer. Open copied captures and other
   files to check them. Compare any files you cannot open with the originals.
   If you cannot find the old program folder or verify the copies, stop.
4. In **Windows Settings > Apps > Installed apps**, remove the old Snipit.
   When removal finishes, open the MSI. Keep your backup.

A clean MSI install does not need these steps. They do not apply to
PortableApps. Use the `.paf.exe` for a portable copy.

## Screenshots

![Snipit editor showing a sample image and the capture details panel](docs/screenshots/snipit-0.41.1-windows.png)

Historical native screenshot: Snipit 0.41.1 on Windows, with a sample image; not a screenshot of the 0.48.0 interface.

## Help and reference

<details>
<summary>Usage and troubleshooting</summary>

**Text recognition:** Snipit uses Windows to read text by default. To use LensText instead, [download the separate bundle](https://github.com/SeanShaffer88/LensText/releases/tag/v1.2.0), select LensText in Settings, and point Snipit to the extracted folder.

**Portable command line:** Run `App\Snipit\Snipit.exe` from the portable folder.

**Find captures:** Open **Find captures** in the tray panel to search by file name or tag, sort, filter, or preview images. **Search image text** checks the 100 newest images on this PC. Snipit does not keep the text it finds.


Capture apps, individual controls, or an area of your screen.

Windows capture tool with an **element picker**: hover any button, toolbar, pane or window, click, and capture exactly that rectangle. Region, window and full-screen (single monitor or all monitors, mixed DPI) are built in, plus a capture delay, optional capture-time redaction and text copy, and a recording feature. Captures open in a built-in editor: annotate with pen, arrows, lines, shapes, a highlighter, text, numbered steps and callouts, blur or pixelate sensitive areas, undo and redo, then save, copy or pin the result to the screen. Anything deeper belongs in an external editor you point Settings at.

Offline only. No telemetry, no accounts, no network code.

## Uninstalling and Print Screen

While Snipit uses Print Screen it switches off Windows' "Print Screen opens Snipping Tool" setting, and it hands the setting back when it exits, crashes or you log off. If Snipit was killed hard (power loss, Task Manager) the setting can stay off. **The uninstaller now runs `Snipit.exe --restore-printscreen` before it removes anything, so a leftover setting is handed back as part of uninstalling.** If that step ever fails, the manual path still works before you uninstall: exit Snipit from its tray menu; if it was killed, run `Snipit.exe --restore-printscreen` first.

**Windows field test (v0.16.0).** Sean tested the installer and portable build, verified the live UI and Print Screen behavior, and confirmed that SharpSnip settings carried over and uninstall cleaned up the installed build. [Full test results](CHANGELOG.md#windows-field-verification)

## Features

The installer enables **Start at login** by default. To turn it off, clear **Start at login** in tray → **Settings** and select **Save**.

| Mode | What it does |
|---|---|
| Element | UI Automation hit-test under the cursor. `Tab` next sibling, `PgUp`/`PgDn` parent/child, `Ctrl+Wheel` expand to container. Falls back to region when an app exposes no UIA. |
| Scrolling | Pick a scrollable pane (tray or launcher → Scrolling capture, or `C` in the mode menu). Snipit verifies overlapping strips; pages that cannot be stitched safely do not save a misleading image. The wheel fallback starts at the current scroll position and cannot certify the full page. Press Esc to stop. |
| Region | Drag and release to capture. To adjust or combine areas, hold Shift when starting the first drag. Move or resize the staged selection, or press A to keep it and draw another. Click inside the current selection or press Enter to capture. |
| Freehand | Drag an outline, or click corners for a polygon (click the first point, double-click the last point or press Enter to finish; Backspace undoes) (`H` in the menu); the bounding box is captured. Save as PNG to preserve transparency outside the outline. |
| Text | Drag a box around on-screen text (`T` in the menu, or tray → **Copy text from screen…**): Windows text recognition, or the optional LensText engine, reads it, the whole text lands on the clipboard, and a themed panel over the box opens the text for selecting — copy the selection or everything. No image is saved. |
| Recording | Stop an MP4 recording to review, trim, and export a separate copy. The original stays saved. Record a monitor or region to MP4 — system sound and microphone mixed in, quality presets, time/size limits, one-shot scheduling — or straight to animated GIF. Tray → Record screen…, or `--record`. |
| Window | Window under cursor, full frame or client area only (`C`). |
| Full screen | One monitor, all monitors, or a chosen monitor (`1`..`9`). Mixed DPI and L-shaped layouts are stitched 1:1 in physical pixels. |
| One-shot full screen | From the command line (`--fullscreen`, also `--all` / `--monitor N`): capture straight to clipboard and file, no UI. |
| Active window | The foreground window, from the menu's Window mode. |
| Delay | 0 / 3 / 5 / 10 / 30 s countdown for menus and tooltips. `Esc` cancels. The countdown chip never appears in the image. |
| Capture a menu | Click the tray icon once. Search for **Capture a menu**, then press Enter or click its row. The classic capture bar (selectable in Settings) also retains this action. Drag around the area where the menu will open. Open the menu during the countdown. Snipit uses your delay, or 5 seconds if it is off. Press `Esc` to cancel. |
| Capture editor | Shows a recent capture from the tray menu (or the one just taken), its metadata and capture details, and edits it: arrow, line, rectangle, ellipse, pen, highlight, text, callouts, and numbered steps as separate objects. Crop, Adjust, Fill, Blur, Mosaic, and Redact change the image. **Click any annotation to select it, drag to move, drag a handle to resize, Delete to remove, double-click a label to retype it.** Use `Tab` to move between controls, `Space` to select a color, and `F6` or `Shift+F6` to move between annotations. Arrow keys move the selected annotation when the canvas has focus. `Ctrl`+wheel or `Ctrl`+`+`/`-` zooms (10–800%) around the pointer, middle-drag pans, `Ctrl+0` fits and `Ctrl+1` shows 100%; captures larger than the window scroll. Bounded undo/redo (`Ctrl+Z`/`Ctrl+Y`). Copy and Save flatten the objects into pixels off the UI thread; pin keeps the result on screen. |
| Auto-effect | Optional Border or Grayscale applied to every still capture (baked in, at capture time). |
| Copy text | Optional: recognise the text in a capture with the selected text reader and copy it to the clipboard alongside the image. |
| Redact | Covers detected emails, card numbers, IP addresses, phone numbers, and keys. If the text check fails, Snipit does not save or copy the capture. This option also checks one-time command-line captures and interval frames. It does not apply to video recording. Review the result before sharing. |
| Schedule still capture | Right-click the tray icon and select **Schedule still capture**, or run `Snipit.exe --schedule-still`. Choose one monitor and a delay from 5 to 3600 seconds, then select **Schedule capture**. Keep the window open. Cancel or close it to stop. If Windows sleeps, locks, signs out, or misses the time, Snipit does not save a screenshot. The screenshot goes to the output folder. Snipit does not copy it or run a workflow. |
| Screen ruler | Right-click the Snipit tray icon and select **Measure area**. Drag to read the dimensions in pixels. Nothing is captured. `Snipit.exe --measure` returns the chosen bounds as JSON after you press Enter. |
| Whiteboard | Right-click the Snipit tray icon and select **New whiteboard** to draw on a blank image. Use **Save editable project** to continue later. To create a blank project without opening a window, run `Snipit.exe --new-whiteboard board.snipit --size 1280x720`. |
| Pin to screen | Editor → **Pin**: the capture floats above every window; drag to move, mouse wheel to resize, ✕ or Esc to unpin. |
| Combine to PDF | Tray → **Combine images into a PDF…**: pick several images, get one multi-page PDF in the output folder. |
| Recording in the 0.49.0 candidate | Screen capture only, with no camera access. If MP4 preparation fails, choose **MP4 (software encoding)** and start again. |

Paste a capture into an image-aware app as PNG or bitmap, or paste into a File Explorer folder to copy a JPEG file. JPEGs staged for the clipboard live in the `clipboard` subfolder of Snipit's data directory. Snipit checks for retired files on later clipboard writes and keeps them for at least 24 hours after it first sees that the clipboard no longer references them. The image saved to your output folder uses the format selected in Settings. Successful still captures are silent. If copying fails, Snipit still saves the image.

To use a color that is not in the palette, select **Custom...** beside the color buttons. Enter a hex color such as `#2D9CFF`, then select **Apply colour** or press Enter. Use Tab and Space to open the chooser, and Esc to cancel. If an annotation is selected, Apply changes only that annotation. Otherwise, the color applies to new annotations. Snipit keeps the last color you apply in **Custom...** in its local settings. The chooser shows this color when you open it again. It does not change the default red swatch in a new editor.

In the editor, use **Redact** to drag a black box over sensitive information. This turns existing annotations into pixels before covering the area. Undo is available while the editor is open. Use **Save editable project** to keep any remaining editable annotations in a `.snipit` file. Open it from **Open image** in the tray. The project keeps no undo history. Use **Save** to share a normal image. To change the open image size, select **Adjust > Resize image**. Enter the new width and height. Clear **Keep proportions** to set the dimensions independently. Annotation positions and paths move with the image. Their stroke widths and text sizes do not change. The new image can have at most 16 million pixels. Press Ctrl+Z to restore the previous image. To save a smaller PNG without changing the open image, use **Adjust > Save smaller copy**.

## Use

**Add a watermark:** Select **Watermark** in the editor. Enter one line of text. Select a corner mark or diagonal tiles, then select a color and opacity. Check the preview and select **Apply watermark**. The mark becomes part of the image pixels. It is not an editable annotation. Other annotations stay editable. Press **Ctrl+Z** to remove the mark.

**Cut a strip:** Select **Cut strip** in the editor. Select **Rows** or **Columns**, then enter the first and last number to remove. Numbering starts at 1. Snipit joins the remaining parts of the image and moves any annotations beyond the strip. If the strip touches an annotation, the image does not change. Press Ctrl+Z to restore the strip. Cut strip works on images with up to 16 million pixels.

**Fill an area:** Select a color, then select **Fill**. Click a pixel to fill the connected area of the same color. For keyboard use, move the marker with the arrow keys, then press Enter. Hold Shift to move ten pixels at a time. Press Esc to leave Fill, or Ctrl+Z to undo the last fill. Fill matches the base pixels exactly, including transparency. It does not use annotations as boundaries. Annotations stay editable. Fill works on images up to 16,777,216 pixels, including 4K images.

| Action | Default |
|---|---|
| Open the selected capture launcher | **Capture** in the tray panel (left-click the tray icon), the right-click tray **Capture…** item, or Print Screen with Quick Mode off |
| Cancel the launcher or active capture | Press Print Screen again to close the launcher or cancel the session; Esc backs out one step |
| Full screen | `D` for the current monitor, `F` for all monitors, or `1`–`9` for a numbered monitor in the mode bar |
| Active window | Window mode in the mode bar |
| Repeat last capture | Tray menu |
| Fixed-size region | `S` in the menu |
| Interval capture | tray menu, or `--interval N --count M` (in GIF format the run becomes one looping `animation.gif`) |
| Tray panel | left-click the tray icon (right-click keeps the short menu) |
| Quit Snipit | **Exit** at the bottom of the tray menu |
| Select an annotation | click it — a dash outline and grips appear |
| Move / resize / delete an annotation | drag the object, drag a grip, `Delete` (arrow keys move the selected annotation, `F6` / `Shift+F6` moves between annotations) |
| Zoom / pan the editor canvas | `Ctrl`+wheel or `Ctrl` `+`/`-`, middle-drag; `Ctrl+0` fits, `Ctrl+1` is 100% |
| Retype a text label | double-click it |

**Click the tray icon once** to open the searchable command palette. Type part of a command, use Up/Down and Enter or click a row. Ctrl+K focuses search; Ctrl+1 through Ctrl+7 run the seven primary rows while visible. Scroll or search for additional actions, including Quick Mode, scrolling capture, the library and Exit. The compact tray context menu stays on a right-click.

Choose **Capture** or **Show capture launcher**, or press Print Screen with Quick Mode off, to open a circular menu centered on your pointer, clamped to the monitor's work area. By default, the center opens the normal capture toolbox and the five surrounding sectors clockwise from the top open recording controls, configured full-screen capture, Text Capture (offline OCR), window selection, and region selection. In **Settings > Radial menu**, choose five, six or seven outer tools (five by default), plus the independent center, using the position selectors and matching preview. Expanding keeps the current clockwise tool order and adds Scrolling and Repeat last when those tools are not already assigned; reducing removes the last outer slots. On displays too small to show the radial at a readable size, the same tools appear in a compact keyboard-accessible list. Selecting an already-assigned tool swaps its position; Reset restores the default. Audio options remains available as an optional tool and in the tray palette: it opens the recorder's existing audio controls without starting a recording or changing device settings. The Settings button stays fixed. Settings → Capture → Capture launcher switches back to the classic top capture bar. Esc or clicking away closes either launcher before it can appear in a capture. Esc from a direct capture picker or its countdown returns to the originating launcher at its saved pointer position; the advanced capture toolbox remains its own intermediate step. Esc during an already-confirmed scrolling capture stops that capture without reopening the launcher. Record and Audio options open the independent Recorder window, and canceling its region picker returns to Recorder without changing the region. Scheduled capture and Settings also have their own windows. Pressing the global shortcut again cancels the entire active capture rather than reopening it. Print Screen respects the chosen launcher (or captures directly in Quick Mode).

The advanced capture toolbox (center Capture, or search **Advanced capture toolbox** in the tray palette) is a distinct bar that slides down from the top of the screen. Click a mode, or use its key: `E` element, `R` region, `W` window, `S` fixed-size region, `H` freehand, `T` text, `F` all monitors, `D` this monitor, `1`..`9` monitor N, `Space` cycles delay, `Esc` cancels. Right-click acts as `Esc`. A preset region can be captured from the tray menu.

After you stop an MP4 yourself, **Review Recording** opens with a local preview. Move the playhead and select **Set Start** or **Set End**, then choose **Export trimmed MP4**. The trim uses the bundled FFmpeg and does not upload the recording. Use **Review Last Clip** in the Recorder to return to it. GIF, scheduled recordings, and command-line recording keep their existing behavior.

Output folder, format (PNG/JPEG/BMP/GIF/TIFF/PDF/APNG/TGA), delay and more are in tray → Settings. Snipit uses one capture shortcut at a time: Print Screen by default, or a Ctrl+Shift+F8/F9/F10/F11 alternative selected in **Settings > Hotkeys**. It opens the selected capture launcher by default. Enable **Quick Mode** in the tray menu to capture the target selected under **Settings → Full-screen target** immediately, with no countdown. Snipit copies and saves the capture and runs its configured capture workflow. Quitting Snipit restores the Windows Print Screen setting. Captures land in your Pictures folder unless you pick another, its editor and capture windows retain the TesselGUI design standard, while Settings > Appearance controls the Dark, Light or System theme and accent for the radial, classic launcher, tray command palette and Settings, and the tray icon can be hidden from its own menu — running Snipit again brings it back. Settings and logs use an existing `%APPDATA%\SharpSnip` directory, including any saved Print Screen recovery record. Fresh profiles use `%APPDATA%\Snipit`. A `data` folder beside `Snipit.exe` takes precedence for portable copies. Keep that folder alongside the new executable when switching a portable copy. A configured capture output inside portable Data follows the package after a normal launch or Settings save in its original location. External absolute folders and the default Pictures folder do not move. If you already moved an older portable copy before it could remember its output location, select the intended folder again in Settings.

**Shortcut not working?** Open **Settings > Hotkeys**. Registration errors show a persistent tray hint; a failed alternative does not replace the previous shortcut. **Test current shortcut** waits up to eight seconds for Snipit's own registered hotkey notification without capturing. A focus interruption, explicit cancellation, receipt and timeout are distinct results. While a test result is shown, finish the test, retest, or deliberately leave the Hotkeys page or close Settings to resume capture. Registration success does not prove delivery; a timeout or focus interruption cannot identify another app or establish you pressed a key. If using WinRust, check its Bar settings > Screenshots > Intercept Win+Shift+S / PrtSc; other capture tools may offer similar options. Snipit does not change these settings. The tray Capture action remains available.

**Portable copies.** The portable download is a PortableApps.com package, `SnipitPortable_<version>.paf.exe`. Run it once and it unpacks Snipit into a folder you pick. Settings and logs live in that folder's `Data` folder. Run a newer package over the same folder to upgrade: the app is replaced, your `Data` is kept. A portable copy does not add a Start-at-login entry. Like the installed app, it returns the Windows Print Screen setting when it closes.

### Switching from SharpSnip

Close SharpSnip before opening Snipit. The Snipit installer installs Snipit as a separate app, so remove the old entry separately when you are ready. Before uninstalling an old copy with an outstanding Print Screen override, use its `--restore-printscreen` option. Update scripts and shortcuts to use `Snipit.exe`. Historical tags and downloads through v0.15.0 keep the SharpSnip name.

`Snipit.exe --clean` deletes settings and logs in the selected data directory. That includes the old `%APPDATA%\SharpSnip` directory when Snipit uses it.

### Command line

```
Snipit.exe --list-monitors
Snipit.exe --list-captures
Snipit.exe --fullscreen [--all | --monitor N] [--delay N] [--out FILE] [--no-clipboard]
Snipit.exe --record N [--monitor K] [--fps F] [--quality Q] [--region X,Y,W,H] [--mic] [--no-audio] [--software-encoder | --gif] [--max-mb M] [--at HH:MM] [--out FILE]
Snipit.exe --restore-printscreen   # hand the Print Screen key back to Windows (after a crash, or before uninstalling)
Snipit.exe --clean        # delete settings and logs
Snipit.exe --verbose | --version | --help
```

The 0.49.0 candidate adds `--software-encoder` for a single MP4 recording. It leaves the saved Recorder preference unchanged. Remove legacy webcam flags from scripts before upgrading.

Use `--list-monitors` to pick a monitor number in a script. It returns JSON with
each monitor's number, physical pixel position and size, DPI and primary-display
flag. It does not capture pixels or use the clipboard. A one-shot capture that
names a missing monitor stops instead of capturing another one. Use
`--no-clipboard` and an explicit `--out` path when you only want a screenshot file.

Under **Settings → Output**, enter a file name pattern such as `Shot-{date}-{n}` and a subfolder pattern such as `{yyyy}/{MM}`. Leave either field blank to keep its usual behavior. Snipit adds the file extension; an explicit `--out` path takes precedence. `--list-captures` reads locally saved capture paths and tags without taking a screenshot or reading text in images.

## Documents

[CHANGELOG](CHANGELOG.md) · [DESCRIPTION](DESCRIPTION.md) · [AUDIT](AUDIT.md) · [REVIEW](docs/REVIEW.md) · [ARCHITECTURE](docs/ARCHITECTURE.md) · [DEVELOPER NOTES](docs/DEVELOPER-NOTES.md) · [CREDITS](CREDITS.md) · [ROADMAP](docs/ROADMAP.md) · [TEST-PLAN](docs/TEST-PLAN.md) · [BLUEPRINT](docs/BLUEPRINT.md)

## License

MIT. See [LICENSE](LICENSE).

</details>

<details>
<summary>Build, tests and automation</summary>

## Build

Needs the .NET 10 SDK on Windows 10 1809 or later (x64).

```
dotnet build src/Snipit.App -c Release
dotnet run --project tests/Snipit.SelfTest     # logic tests, runs anywhere
pwsh -File tests/Test-Cli.ps1                  # Windows Release build, no screenshots
```

No third-party packages are used in Snipit's code (WPF, Windows Forms for the tray icon, UI Automation and Win32/WinRT only). Release builds bundle an LGPL build of FFmpeg for the export feature — a separate program you may replace or remove; see [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).

</details>
