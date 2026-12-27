# Parity — Snipit vs. the category

How Snipit compares with the leading Windows capture tools (Snipping Tool,
ShareX, Greenshot) on the capabilities users expect from the category.
States: **Yes** (shipped), **Partial** (shipped with limits), **No**
(deliberate — with the reason). Last updated for v0.37.0.

| Capability | Snipit | Notes |
|---|---|---|
| Region / window / fullscreen / scrolling capture | Yes | Scrolling capture covers wheel-driven windows; overlap search is fingerprint-probed. |
| Multi-monitor, mixed DPI | Yes | Per-Monitor V2; monitor list and targeting exposed on the CLI too. |
| Built-in editor with editable annotations | Yes | Object model: select, move, resize, delete, undo with a byte budget. Returned in v0.33.0. |
| Screen recording (MP4 + GIF) | Yes | Region/full monitor, optional MP4 system sound and microphone (WASAPI, event-driven), silent GIF, size/time limits. |
| OCR | Yes | In-box Windows OCR; the engine is released when idle. |
| Full CLI parity | Yes | Every capture/record/export path is scriptable (`--fullscreen`, `--record`, `--interval`, `--export`, `--run-workflow`, `--list-monitors`); usage is built into `--help`. |
| Workflows / post-capture actions | Yes | Named workflows over captured files; program-launching steps are HMAC-authenticated and fail closed on tampering. |
| PortableApps.com portable | Yes | Real `.paf.exe`; data travels in the package `Data` folder; upgrades keep it. |
| Offline only, no accounts, no telemetry | Yes | By design; there is no network code in the app at all. |
| Cloud upload / sharing links | No | Deliberate: offline-only is the product's privacy stance. |
| Image hosting, URL shortening, social posting | No | Deliberate, same reason. |
| Video editing beyond export presets | No | Deliberate scope: capture and convert (bundled FFmpeg presets), not an editor timeline. |
| Plugins / scripting host | No | The CLI + workflows are the automation surface; no plugin API is planned. |
| Cross-platform | No | Windows only, by design (deep shell and capture integration). |

## Where Snipit goes past the category baseline

- **Print Screen stewardship:** the override is recorded before it is taken and handed back on exit, crash, logoff, from the CLI, and at uninstall — the key is never left stolen.
- **Trust-checked automation:** settings that can launch programs are authenticated; a planted settings file cannot run anything until the user re-saves Settings.
- **Log hygiene:** timestamped log with structural secret redaction, and a local-only crash minidump — diagnostics that never leave the machine.
