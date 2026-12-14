# Window recording proof

This test is not a Recorder feature. It opens only the windows that the test creates. It does not start Snipit's tray process, read other windows, use the clipboard, or register Print Screen. It uses the Windows capture API and the current GIF writer. It does not use FFmpeg, audio, a camera, or a network service.

## Design

- **Monitor recording is separate.** The current region recorder crops a monitor capture. This test uses [CreateForWindow](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createforwindow) with the exact window handle. Once the item opens, it stays bound to that window. The test does not retry with a monitor.
- **Close ends the recording.** Use the [capture item's Closed event](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscaptureitem.closed). Do not close the capture session on the native callback thread. Let the owner stop and finish the file. A successful close writes the final GIF. A failure or an empty recording does not make a final file.
- **Resize is not supported in this proof.** Stop without a final file if the frame size changes. A larger product must handle this before it copies pixels from a surface of the wrong size. See the Windows [frame content-size guidance](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/screen-capture).

## Checks you can run

Run the first command on Windows to check the input guards without showing a window or making a capture. Run the second command **only** on an isolated interactive Windows 11 x64 desktop. It shows two synthetic windows. Do not run it on a normal desktop with other work open.

```powershell
dotnet run -c Release --project tests/Snipit.WindowRecordingProbe
dotnet run -c Release --project tests/Snipit.WindowRecordingProbe -- --synthetic-fixtures
```

Save the Windows build, exact commit, and log. The isolated test must show all of these results:

1. The selected window starts red. Move that window completely out of its first rectangle. Confirm the green frame is from the same handle.
2. Put a magenta window over the entire target. Check the desktop hit at the target center to confirm the cover is on top. Change the covered target to blue and confirm the recording sees blue, not magenta.
3. Close the blue window while the cover stays open. Require the closed-item event within 5 seconds. Decode the final GIF. Verify its window dimensions and red, green, and blue marker order, without frames from the cover.
4. Check that an empty handle and a hidden window never start a capture or create any files.

## Gate before adding this to Recorder

Keep the **Window recording** control unavailable until normal Windows 11 x64 sessions pass the same checks. Test an ordinary window on each monitor, including different display scales. Test a window that resizes, minimizes, moves to another virtual desktop, closes quickly, or has no capture surface. If the source stops, show a clear reason. Never ask for broader privileges or switch to a monitor automatically. Only enter monitor mode when a user selects it. Test the actual output mode again before offering MP4, audio, or any other option that this proof did not check. Use the same explicit single-window selection, with keyboard focus, a visible recording indicator, and an ordinary Stop control.
