# Recording Review

Stop a manual MP4 recording to review it. Snipit saves the original first. Move the playhead, select **Set start** and **Set end**, then select **Export trimmed MP4**. Export creates a separate file and does not replace an existing file. **Review last clip** in the Recorder reopens the preview. **Convert original** sends the original, not the current selection, to the existing format converter.

Pause on the frame you want, then select **Edit this frame**. The screenshot editor opens the full-size frame, not the smaller preview. Use its normal tools to annotate, redact, copy, or save the still. This does not save an image automatically or change the video. If sensitive-text redaction is on, the frame must pass that text check before it opens in the editor. Review the still before sharing it. Redacting a still does not redact the video.

Any assigned Recording workflow still receives the full original when recording stops. It does not receive the trimmed copy or still image.

The preview uses Windows media playback. Trim export uses the existing FFmpeg bundle. The screen capture settings, scheduled and command-line recording, and GIF conversion do not change. The original may still contain sensitive material removed from the exported copy.

## Windows check

Run `tests/Test-RecordingReview.ps1 -FfmpegDirectory <bundle-bin> -EvidenceDirectory <new-folder>` with the bundle pinned in `tools/ffmpeg.json`. It creates synthetic red, green, and blue frames with separate tones for each segment. It loads the actual review window, sets the trim from 1 to 2 seconds, and verifies that all 30 output frames are green. It also opens the 960 x 540 frame in the real screenshot editor, compares it with the 640 x 360 preview, and checks that opening it writes no image. The test checks audio boundaries, silent output, cancellation before export and with an active FFmpeg writer, refusal to replace an existing file, and the original's hash. For a disposable Windows VM without the SDK, supply a self-contained WindowsEditorTest executable with `-TestExecutable` in a writable scratch folder. The separate WindowsOcrTest exercises failure of the recording-frame redaction check.

The test does not start Windows Graphics Capture, run an installer, exercise a hardware display transition, or certify screen-reader speech. Check those separately when the release changes those paths.
