# Recorder ownership before Window GIF

Window GIF is not available in this draft. The Recorder UI, current recording behavior, still screenshots, scheduled stills, and post-capture workflows do not change. The draft adds and tests the shared ownership boundary before any host path adopts it.

Two separate proofs inform this work:

- [#133](https://github.com/SeanShaffer88/Snipit/pull/133) records a generated target by its Windows handle. Moving and covering that window does not change the source. Closing it finishes the synthetic GIF.
- [#134](https://github.com/SeanShaffer88/Snipit/pull/134) checks bounded GIF output and atomic file commit without overwriting. It does not record a native window.

## Why the host does not use the new coordinator yet

The current host checks for an active or finishing recording, then awaits encoder initialization before it sets the active recorder. The scheduled timer uses its own mutable request and stop time. The interval loop keeps a separate cancellation token. Exit currently waits on an active recorder from the dispatcher thread. Adding a Window picker to these paths would not prove safe start, shutdown or finalization.

Use one coordinator only for tasks that share the Recorder and capture resources:

| Existing path | Future lease use |
|---|---|
| Manual MP4/GIF, including a region | Reserve before an asynchronous start. Attach only after it completes. A cancelled or stale result must dispose its own resources instead. |
| Scheduled recording | Carry the original armed lease in every timer callback. Transfer it to starting without opening an admission gap. A stale timer must not stop a later recording. |
| Interval capture | Hold admission until the interval loop finishes its cleanup. Confirm the product policy for intentional coexistence before wiring this path. |
| Window GIF | Acquire only after an explicit selection and a fresh visibility and identity check. Bind one capture item to that lease. Do not choose another window or a monitor on failure. |

The host must validate the live handle immediately at binding. The draft does not identify protected surfaces, prove a native handle never gets reused, or inspect a desktop. Reject invalid dimensions, hidden or cloaked windows, and the application's own windows before capture. The Windows adapter must stop without probing other surfaces if the selected target becomes invalid, closes, is minimized or resized out of scope. Moving the same handle without a size change is not a new selection.

## Verification and next gate

```powershell
dotnet run -c Release --project tests/Snipit.RecorderAdmissionTest
```

The test uses fake sessions only. It covers an old schedule callback, cancellation after resource creation but before attaching it, an immediate Start after Stop completes, concurrent Stop/close/limit ownership, and pure completion while an artificial dispatcher is unavailable. It does not prove that the current app or a native encoder can stop without posting to the dispatcher.

Before any Window GIF control is enabled:

1. Wire the existing recorder start, stop, timer and shutdown paths to this boundary and verify the normal app in an isolated Windows 11 x64 session. Keep still screenshots and unrelated workflows separate. Use truly asynchronous cleanup on exit.
2. Add a keyboard window list with no preselected item and explicit Start and Cancel. Keep the native recording indicator. Record a short silent GIF only, not MP4, audio, webcam, pause or a global hotkey.
3. Bind the existing capture proof and the separate atomic GIF writer to the same checked target. Report Saved only after verified output is committed. Do not run a window clip through the ordinary post-capture workflows.
4. Start no higher than the draft's small bounds of 960 × 540, eight frames per second, ten seconds, and a bounded one-frame queue. Validate those bounds, byte limits, normal product behavior and privacy in the native UI before enabling anything. The prior synthetic fixture alone does not establish these performance limits.
