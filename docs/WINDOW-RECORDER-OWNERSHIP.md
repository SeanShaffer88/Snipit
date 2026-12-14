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

## Smallest host patch after review

Make this an independent, disabled-by-default experiment first. Do not enable Window capture or change WM_CLOSE, logoff, Print Screen restoration, the installer's close budget, still capture, scheduled still, or the released encoder paths.

1. In `AppHost.Recording.StartRecordingAsync`, reserve after input validation and before awaiting `GifRecorder.StartAsync` or `ScreenRecorder.StartAsync`. Attach the actual session under that original lease. If Cancel arrived first, dispose the late result without calling Save or its workflow. Publish the cancellation outcome only after cleanup. Do not use a global Cancel flag.
2. In `ScheduleRecording` and `OnScheduleTick`, keep the original lease beside the schedule. At the scheduled time use `TryBeginScheduled` on that lease; never open a second reservation. In `CancelSchedule`, disarm only its own pending reservation. Preserve the existing distinction between cancelling a schedule and stopping a recording already in progress.
3. In `StopRecordingAsync`, take one finalization plan for the captured lease. The Recorder button, tray stop, limit closure, and scheduled stop share that terminal result. A stale callback returns without touching the latest session. Keep the lease through `StopRecordingCoreAsync` and cleanup. Call the existing path-tracking and workflow code only at the same successful publication point as before.
4. For explicit tray Exit only, plan an awaitable pre-shutdown operation before `Application.Shutdown`. Do not join a dispatcher continuation inside `AppHost.Dispose`, which runs after `app.Run()` in `Program`. Leave the `AppHost` installer `ShutdownSignal` callback, OS logoff, and process-exit restore hooks unchanged. Avoid any native teardown that would add time to the five-second installer close contract without separate proof.

Required Windows 11 x64 checks for that patch:

- At the actual product Recorder entry point, start/stop the existing monitor and region MP4 and GIF routes; run one scheduled case. Confirm real process exit, decoded media, exactly one output and Saved notification, and the expected workflow only after save. Compare with the released v0.42.0 behavior.
- Cancel while start is pending, including after the backend creates a session. No final or partial output may remain, and no new recording may begin until that session finishes cleanup. Repeat Stop from separate paths, then Start immediately. An old scheduled timer or limit notification must not stop the new session.
- Exit from the tray while starting, recording, and finalizing. Check that the UI still pumps, the process exits, Print Screen returns, and no misleading success or leftover partial exists. Rerun the existing installer close/upgrade, logoff, and Print Screen proof scripts. Compare the previous close time and keep the existing installer budget.
- Verify ordinary stills, scheduled still, and interval capture still start as before. Check the normal Recorder shows no Window control in the shipped build.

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
