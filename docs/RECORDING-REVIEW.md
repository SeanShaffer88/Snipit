# Recording Review

Stop a manual MP4 recording to review it. Snipit saves the original first. Move the playhead, select **Set start** and **Set end**, then select **Export trimmed MP4**. Export creates a separate file and does not replace an existing file. **Review last clip** in the Recorder reopens the preview. **Convert original** sends the original, not the current selection, to the existing format converter.

The preview uses Windows media playback. Trim export uses the existing FFmpeg bundle. The screen capture settings, scheduled and command-line recording, and GIF conversion do not change. The original may still contain sensitive material removed from the exported copy.

## Windows check

Run `tests/Test-RecordingReview.ps1 -FfmpegDirectory <bundle-bin> -EvidenceDirectory <new-folder>` with the bundle pinned in `tools/ffmpeg.json`. It creates synthetic red, green, and blue frames. It loads the actual review window, sets the trim from 1 to 2 seconds, and verifies that all 30 output frames are green. It also checks audio retention, silent output, cancellation before export, refusal to replace an existing file, and the original's hash.

The test does not start Windows Graphics Capture, run an installer, exercise a hardware display transition, or certify screen-reader speech. Check those separately when the release changes those paths.
