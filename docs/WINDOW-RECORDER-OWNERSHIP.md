# Recorder ownership before Window GIF

Window GIF is not available in this draft. The normal build uses the
existing recorder. A Windows 11 x64 test build can use shared video
ownership for the existing manual and scheduled video paths. The test
build adds no window selection control. It does not change the video
encoders, still screenshots, scheduled stills, or interval capture.

Two separate proofs inform this work:

- [#133](https://github.com/SeanShaffer88/Snipit/pull/133) records a generated target by its Windows handle. Moving and covering that window does not change the source. Closing it finishes the synthetic GIF.
- [#134](https://github.com/SeanShaffer88/Snipit/pull/134) checks bounded GIF output and atomic file commit without overwriting. It does not record a native window.

## Race conditions in the normal host

The current host checks for an active or finishing recording, then awaits encoder initialization before it sets the active recorder. The scheduled timer uses its own mutable request and stop time. The interval loop keeps a separate cancellation token. Exit currently waits on an active recorder from the dispatcher thread. Adding a Window picker to these paths would not prove safe start, shutdown or finalization.

Use one coordinator only for tasks that share the Recorder and capture resources:

| Existing path | Future lease use |
|---|---|
| Manual MP4/GIF, including a region | Reserve before an asynchronous start. Attach only after it completes. A cancelled or stale result must dispose its own resources instead. |
| Scheduled recording | Carry the original armed lease in every timer callback. Transfer it to starting without opening an admission gap. A stale timer must not stop a later recording. |
| Interval capture | Hold admission until the interval loop finishes its cleanup. Confirm the product policy for intentional coexistence before wiring this path. |
| Window GIF | Acquire only after an explicit selection and a fresh visibility and identity check. Bind one capture item to that lease. Do not choose another window or a monitor on failure. |

The host must validate the live handle immediately at binding. The draft does not identify protected surfaces, prove a native handle never gets reused, or inspect a desktop. Reject invalid dimensions, hidden or cloaked windows, and the application's own windows before capture. The Windows adapter must stop without probing other surfaces if the selected target becomes invalid, closes, is minimized or resized out of scope. Moving the same handle without a size change is not a new selection.

## Test build: existing video only

Build a separate Windows 11 x64 copy with the pilot flag. Do not use an
installed Snipit folder as its output.

~~~powershell
dotnet build src/Snipit.App -c Release -p:SnipitRecorderAdmissionPilot=true -o $pilotFolder
~~~

The build flag writes an app configuration switch. Normal builds do not
set it. Do not turn this flag on in release builds.

1. Manual Start reserves the recorder before it calls the backend. The
   same reservation stays in use while a cancelled start cleans up.
   An abandoned backend does not save a video or invoke a workflow.
2. Scheduled video reserves when armed. The timer starts and stops under
   that same reservation. While a schedule is armed, manual Start is
   blocked in this test build. Cancel disarms an unstarted or starting
   schedule. It does not stop a video that already started.
3. The window, tray Stop, recording limit, and scheduled stop share one
   final operation for the selected session. Stale callbacks do not stop
   a newer session. Save notices and workflows stay on the successful
   normal stop path. No cleanup failure makes room for another session.
4. Only explicit tray Exit waits asynchronously for the active operation
   while the dispatcher is still available. It does not run post-recording
   workflows. On forced OS or installer shutdown the test bridge stops
   accepting new work; it does not add a wait. The original teardown,
   installer close signal, and Print Screen restore paths remain.

**Do not enable this in a release.** An external shutdown can interrupt a
backend that is still initializing on the dispatcher. An already created
late session can be discarded without a dispatcher, but that is not proof
of cancellation during each native initialization phase. Verify shutdown
timing and scratch-file cleanup in the Windows guest before enabling.

Required Windows 11 x64 checks before this test build can ship:

- At the actual product Recorder entry point, start/stop the existing monitor and region MP4 and GIF routes; run one scheduled case. Confirm real process exit, decoded media, exactly one output and Saved notification, and the expected workflow only after save. Compare with the released v0.42.0 behavior.
- Cancel while start is pending, including after the backend creates a session. No final or partial output may remain, and no new recording may begin until that session finishes cleanup. Repeat Stop from separate paths, then Start immediately. An old scheduled timer or limit notification must not stop the new session.
- Exit from the tray while starting, recording, and finalizing. Check that the UI still pumps, the process exits, Print Screen returns, and no misleading success or leftover partial exists. Rerun the existing installer close/upgrade, logoff, and Print Screen proof scripts. Compare the previous close time and keep the existing installer budget.
- Verify ordinary stills, scheduled still, and interval capture still start as before. Check the normal Recorder shows no Window control in the shipped build.

## Verification and next gate

```powershell
dotnet run -c Release --project tests/Snipit.RecorderAdmissionTest
```

The test uses fake sessions only. It exercises the same host bridge
that the test build calls. It checks manual and scheduled reservations,
duplicate Start, stale timer and limit callbacks, a late backend result,
one finalizer, explicit Exit, and cleanup when a queued host callback
loses its dispatcher. It does not prove native capture or shutdown.

Before any Window GIF control is enabled:

1. Verify the existing manual and scheduled recorder paths in an isolated Windows 11 x64 session. Check both the normal and test builds. Prove installer and OS shutdown without a new wait. Keep still screenshots and unrelated workflows separate.
2. Add a keyboard window list with no preselected item and explicit Start and Cancel. Keep the native recording indicator. Record a short silent GIF only, not MP4, audio, webcam, pause or a global hotkey.
3. Bind the existing capture proof and the separate atomic GIF writer to the same checked target. Report Saved only after verified output is committed. Do not run a window clip through the ordinary post-capture workflows.
4. Start no higher than the draft's small bounds of 960 × 540, eight frames per second, ten seconds, and a bounded one-frame queue. Validate those bounds, byte limits, normal product behavior and privacy in the native UI before enabling anything. The prior synthetic fixture alone does not establish these performance limits.

### Windows 11 exit check for 6bf6563

The admission pilot and the standalone replay ran from verified optical media
in an offline Windows 11 x64 guest. The replay reserves a manual start, holds
back the factory, and asks the host bridge to shut down. The same test timed
out before the fix. With the fix, shutdown completed, the stale factory
never ran, and the lease completed as cancelled.

In a separate live run, Tray > Record screen opened the normal Recorder.
With audio off, Start recording began a monitor MP4. The Recorder already
showed Stop recording and an output path when the tester selected tray Exit.
The watched app process exited with code 0. Pictures contained one new file,
an 890,478-byte MP4 with a Windows-reported duration of 6.557 seconds.
The test did not decode its frames or interrupt an initializing encoder.

The guest run verifies active-recording Exit. Native cancellation during
encoder or camera initialization, forced installer/OS shutdown, and Window
GIF selection and capture still need separate checks. Keep the pilot opt-in.
