# Window recording draft

This prototype is outside the application and release build. It does not capture pixels, show a window, or change any Recorder control. It accepts test frames and checks what must happen before Snipit can offer window recording. The independent capture proof is [draft #133](https://github.com/SeanShaffer88/Snipit/pull/133).

```powershell
dotnet run -c Release --project prototypes/WindowRecordingDraft
```

## What the draft checks

- One reservation for monitor or region, interval, scheduled recording, or one selected window. Do not start if the selected handle, process, or thread no longer matches. A window reservation never selects a monitor.
- One capture token and fixed dimensions. Reject frames from another token, a different size, or an invalid buffer. The draft keeps at most one pending frame. The bounds are 960 × 540 pixels, 8 frames per second, 10 seconds, and 16 MiB per clip.
- Cancel and empty close leave no final file. Normal Stop, window close, or a limit can save completed frames. Simultaneous stop signals return one result. Write the GIF trailer and flush it before the no-overwrite move. A late name collision returns a failure, not a Saved message. This prototype does not run any workflows.

## Integration gates

1. Add one non-default **Record a window (silent GIF)** action, with an empty initial selection, a keyboard list of visible application windows, explicit Start, Cancel, and a visible Stop. Exclude Snipit itself and give duplicate titles an application label. Do not use a picker that can choose a display for this action. Leave the Windows recording border active.
2. Use one admission instance in all recorder paths. A scheduled start transfers its lease. Exit, startup cancellation, and asynchronous stop must not release an early lease or run finalization twice. The host must link the token once to a single authenticated capture item and perform live window validation at binding, not trust a cached title against a reused HWND. Do not accept external frame or title input. If the item cannot start or closes before a frame, show that result instead of Saved.
3. Downstream work must use the explicit saved result. Do not call the normal post-recording workflows. Set a wall-clock deadline even when Windows sends no frames. Keep a single outstanding WinRT surface copy and one pending frame; do not use the monitor GIF or MP4 paths to recover. Do not copy undefined pixels if frame dimensions change.
4. Keep this option out of distributed builds until the isolated Windows 11 x64 VM passes the native checklist in [the capture proof](https://github.com/SeanShaffer88/Snipit/pull/133). Test a real mixed-DPI move, full occlusion, resize, minimize, unavailable/protected windows, quick close, Cancel, file collision, and simultaneous Stop/close. Measure 8 FPS and CPU at the tested cap; adjust the cap to the result. No claim for MP4, sound, FFmpeg, camera, or higher frame rates.
