# Scrolling capture and portable output qualification

## Behavior

- Scrolling uses the selected UI Automation pane. If the selected child belongs to a larger scroll pane, Snipit shows the new pane and requires confirmation.
- UIA reports the full vertical extent, not a clamped height. Each capture must agree with measured movement, a visible overlapping seam, and the provider's stable bounds. Scroll position restoration is attempted on both success and cancellation.
- At most 40 strips, 32,767 rows and 128 MiB of final BGRA pixels. A target which jumps or changes, has an unverifiable seam (for example an occluding or sticky element), or exceeds the limits fails without saving a misleading image. Horizontal scrolling is not stitched.
- The wheel-only fallback verifies visible overlap from the starting scroll position. It cannot certify the beginning or end of the underlying document, nor restore an unknown wheel scroll position; Snipit says so when it saves. No automatic file is saved when the target never moves or a seam is unverified.
- Portable output settings store an absolute path for old readers and explicit Data-relative metadata for relocated readers. A regular launch in the old location records previously configured internal paths; an external path or the Pictures default remains unchanged. If an old release was moved before recording metadata, Snipit does not guess; select the intended folder again. The app never moves or deletes actual captures.

## Test commands

- `dotnet run --project tests/Snipit.SelfTest -c Release`: path migration, stale or invalid path marker, external paths, repeated relocations, scroll limits, seam checks, and the full existing pure regression suite.
- `dotnet build tests/Snipit.WindowsEditorTest -c Release`: Windows UIA and editor regressions. Run the self-contained executable with no arguments for offscreen tests.
- **Isolated interactive Windows VM only:** run `Snipit.WindowsEditorTest.exe --scrolling-visible` from the published self-contained harness. It creates a separate synthetic WPF target with a non-repeating reference bitmap at 100% DPI. The test compares all pixels, checks native UIA restoration, and cancels a second capture. It uses no private screen data. Never run it on an occupied desktop.
- **Isolated interactive Windows VM only:** `powershell -File tests/Test-PortableOutputRelocation.ps1 -Executable PATH\Snipit.exe`. Copies the app into scratch directories for both plain and PortableApps payload layouts, starts it normally, checks metadata, uses the real no-clipboard fullscreen and library CLI before/after relocation while leaving the original copy intact, and verifies explicit external output. Requires no other Snipit instance. Run package-root launcher, installer upgrade and actual removal separately for release qualification.

These tests do not certify arbitrary webpages, sticky headers, all UIA providers, mixed-DPI physical displays, Narrator, or the exact MSI/PortableApps artifacts. A failed native gate remains a release blocker.
