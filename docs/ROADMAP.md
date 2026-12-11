# Roadmap

Snipit captures and records on Windows, edits screenshots, and keeps files on the device. The latest [release](https://github.com/SeanShaffer88/Snipit/releases/latest) and the work on `main` are not necessarily the same build. This plan records what is still needed and how to check it. An old release or an unused helper is not evidence that the current app offers a feature.

## Delivered and verified

| Goal | Current entry point and evidence |
|---|---|
| Ordinary captures | Print Screen or the tray opens Region, Window, Element, Full screen, and Scrolling. The tray also offers repeat, preset, timed interval, delayed, polygon, and freehand captures. Delay handles a menu that closes when you click it. See [README](../README.md) and [capture workflow code](../src/Snipit.App/Core/ModeRouter.cs). Physical multi-monitor checks are below. |
| Capture editor | The editor places and edits shapes, lines, arrows, labels and steps; Save and Copy flatten them. Standalone line endpoints are in [ShapeTransform](../src/Snipit.Core/ShapeTransform.cs). Undo and zoom are bounded. Color controls and keyboard navigation passed the [real editor test](../tests/Test-EditorA11y.ps1). |
| Capture and editor privacy | Auto-redaction prevents copy, save, and workflows if text could not be checked ([#108](https://github.com/SeanShaffer88/Snipit/pull/108), released in 0.41.1). Manual Redact covers what you see, including annotations. Saving and reopening must not reveal the old pixels, underlying annotation text, or undo. The [Windows editor test](../tests/Snipit.WindowsEditorTest/Program.cs) covers this on `main` ([#110](https://github.com/SeanShaffer88/Snipit/pull/110), not yet released). |
| Editable projects | Editor → Save editable project; tray → Open image. The project keeps the current image and editable annotations. The [Windows editor test](../tests/Snipit.WindowsEditorTest/Program.cs) verifies edits after reopen, redaction, and no replacement if the old project is locked. No upload or new package. [#110](https://github.com/SeanShaffer88/Snipit/pull/110), not yet released. |
| Still export and workflow | PNG, JPEG, BMP, TIFF, GIF, PDF, and TGA; supported commands, folder selection and format options are in `--help`. [Encoder proof](../tests/Test-ExportFormats.ps1) checks five formats against independent decoders. The [Clipboard proof](../tests/Test-ClipboardFormats.ps1) checks Explorer JPG paste and image formats. A workflow may run an external program only after local approval. |
| Text | Text mode and optional capture-time text copy use local OCR. Windows OCR is the default. LensText is optional and falls back to Windows OCR; it is not included in the installer. See [OCR proof](../tests/Test-OcrEngines.ps1). |
| Recording | Tray → Record screen or `--record`: monitor/region, MP4 or GIF, pause/resume, duration/size limits, optional microphone/system audio/webcam, and one-shot scheduling. Files can be converted with FFmpeg presets. That does not mean a video-editing timeline exists. See [recorder](../src/Snipit.App/Core/RecorderWindow.cs) and checks below. |
| Print Screen and Windows packages | Windows CI verifies exit, crash recovery, logoff, uninstall and closing the old installed copy on upgrade. The published PortableApps 0.41.0 → 0.41.1 wizards were also run in one disposable Windows 11 x64 guest folder. The old Data marker and trust key were unchanged and the **new root launcher** started version 0.41.1, which could read the same key. This does not prove physical-display or audio behavior. |

## Recent work, with gates

| Goal | Status | Pass condition |
|---|---|---|
| Auto-redaction on every still route | Implemented in [#114](https://github.com/SeanShaffer88/Snipit/pull/114); see its checks for merge status. Earlier CLI still and interval paths did not apply the setting. | One-time and interval images (including frames sent to GIF and APNG) contain the masked pixels, never unreviewed frames. A failed text check keeps the original private. Screen recording is not subject to still OCR. |
| Capture Library and automatic names | On main: [#111](https://github.com/SeanShaffer88/Snipit/pull/111). Existing release has Recent. The real Library search and OCR passed in [Windows CI](https://github.com/SeanShaffer88/Snipit/actions/runs/48720990579). | Find a synthetic capture by filename, tag and a word visible only inside the image. Keep no OCR text on disk. A new capture follows the chosen file and dated-folder patterns; old names still work and no capture is overwritten. |
| Pen, rectangle highlighter and callout | On main: [#112](https://github.com/SeanShaffer88/Snipit/pull/112). The real editor exposes the tools. The offscreen test checks pen resizing, translucency, callout movement and exported pixels. | Draw over a blank image; the pen shows bends and resizes with its path; the highlight remains translucent; the callout label can be moved without moving the arrow target. Verify undo and exported pixels. |
| Crop and basic adjustments | On main: [#113](https://github.com/SeanShaffer88/Snipit/pull/113) restores crop, rotate, flips, grayscale and invert. The Windows test verifies exact cropped/transformed pixels and undo dimensions. | Select a rectangle, save only that region, rotate or flip without changing other pixels, then undo to the exact original image and editable annotations. |
| Blank whiteboard | Implemented in [#116](https://github.com/SeanShaffer88/Snipit/pull/116). The headless test decodes the actual 320 × 200 project and checks no replacement. | Open a blank canvas from the tray without taking a screenshot; draw, undo, save, then reopen and edit. |
| Screen ruler | Implemented in [#117](https://github.com/SeanShaffer88/Snipit/pull/117); offscreen picker replay passed. | Measure a rectangle in physical pixels without recording image data. The overlay stays open until Enter, and Escape leaves no result. Repeat live across physical 100% and 150% displays. |

## Open roadmap work

| Goal | Status | Pass condition |
|---|---|---|
| Former editor actions | Open. Earlier versions had resize, watermark, detailed color adjustments, frames/shadow/torn/wave, cut-out strips, stamps/connectors, spotlight/magnify, and OCR text replace; do not assume all are still reachable. | For each action, a batch/helper method alone is not enough: verify that a user can reach it, see its effect, undo it, and export matching pixels. Restore only actions still part of the supported editor. |
| Fill, eraser and retouch | Planned. Blur/Redact are not substitutes. | Fill only the contiguous region from the clicked pixel with a bounded algorithm. Define eraser and retouch behavior before adding them; prove edits and Undo do not destroy unrelated pixels or reveal redacted content. |
| Color palette, quick styles and editor options | Partial. Color picker supports HEX, RGB, HTML, C++ and Delphi; the editor has a named fixed palette. | Open an optional palette or style picker, choose and persist a custom color/preset without recoloring older annotations. New options must fit at the minimum editor width and remain accessible by keyboard. |
| Capture a menu | Partial. Countdown works; a distinct shortcut was never finished. | Invoke a menu-specific command from the existing launcher without binding another global key by default, open a menu, capture only the intended area, and cancel without saving. |
| Hover launcher | Proposed, not a default. | When explicitly enabled, the selected monitor edge reveals it without taking focus, recording or capturing. It must not activate from a drag or during full-screen use. Disable it from Settings. |
| Editable on-screen drawing | Proposed. The v0.29 scope change removed Live Draw; editor objects returned later. | If restored, show/edit a local overlay on the intended monitor, switch to click-through without losing drawing, stop reliably, and keep recording overlay behavior explicit. Do not count ordinary image editing as Live Draw. |
| Scheduled still | One-shot schedule: right-click the tray icon or open `--schedule-still`. It is separate from interval capture. | The Windows test drives the real schedule window for cancel and one output. Replay covers late and interrupted work without saving. A live sleep/lock/logoff pass remains a physical Windows check. |
| Window recording | Planned. Region recording is not a window target. | Move the selected window and cover it with another window during recording. Only the chosen window may be captured; closing it stops or fails safely, never switching to a monitor. |
| Recording webcam blur/switch and cursor effects | Planned. Plain picture-in-picture and pointer capture do not satisfy the extras. | Deliberately switch named cameras with visible status. If blur is promised, prove no unblurred frames escape when it fails. Optional click emphasis aligns with captured cursor/time and marks presses only when enabled. |
| FFmpeg clip and frame utilities | Unverified scope. Earlier plans mention trimming, joining, extracting frames and combining image sequences; [current product parity](../PARITY.md) explicitly excludes a video editor. | Confirm which bounded file utilities are intended before changing the app. Each adopted command must preserve the input, give a readable error on unsupported media, and produce a file that plays back with the expected duration, audio and ordering. |

## Separate Windows checks

- **Mixed DPI and displays:** repeat capture on two physical displays at 100%/150% or 200%, including negative coordinates; drag the editor between both, remove a monitor, and check the capture bounds and overlay geometry.
- **Accessible interaction:** Narrator reads the picker, countdown, editor controls, selection changes, and failure messages without needing a mouse. UI Automation names or offscreen tests do not substitute for this.
- **Recording devices:** test real system audio, microphone, webcam, cancellation and device unplug. Play back each known sound and image and verify pause/resume sync. Test ordinary recording without webcam or microphone as well.
- **Operating systems:** separately verify supported Windows desktop versions on clean installs; a hosted runner or one Windows 11 guest does not cover every version or physical device.

## Decisions needed before work

- **Offline remains the default and current scope:** networking, accounts, telemetry, cloud upload, sharing links, and enterprise features are not roadmapped work. No local model runtime, background removal or auto-captioning is implied by OCR.
- **Not a video timeline or a plugin host:** the current conversion presets and controlled CLI/workflows are the supported interfaces.
- **Webcam stills, virtual printer, PSD, Office insertion, noise removal, and new dependencies** need an explicit design decision and clear ownership of drivers, formats, licenses, or hardware. TGA does not imply PSD. Do not expand setup privileges to deliver an optional tool.
