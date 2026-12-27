# Recording Review

Stop a manual MP4 recording to review it. Snipit saves the original first. Move the playhead, select **Set start** and **Set end**, then select **Export trimmed MP4**. Export creates a separate file and does not replace an existing file. **Review last clip** in the Recorder reopens the preview. **Convert original** sends the original, not the current selection, to the existing format converter.

Pause on the frame you want, then select **Edit this frame**. The screenshot editor opens the full-size frame, not the smaller preview. Use its normal tools to annotate, redact, copy, or save the still. This does not save an image automatically or change the video. If sensitive-text redaction is on, the frame must pass that text check before it opens in the editor. Review the still before sharing it. Redacting a still does not redact the video.

Any assigned Recording workflow still receives the full original when recording stops. It does not receive the trimmed copy or still image.

The preview uses Windows media playback. Trim export uses the existing FFmpeg bundle. The screen capture settings, scheduled and command-line recording, and GIF conversion do not change. The original may still contain sensitive material removed from the exported copy.

## MP4 encoder selection

For command-line recording, give each option that takes a value only once. Snipit rejects malformed or duplicate value-taking options before waiting for a scheduled start or capturing the screen. `--no-audio` disables both system sound and microphone input, even when combined with `--mic`.

The 0.49.0 candidate records only the screen, with optional MP4 audio. MP4 normally requests hardware encoding. If the hardware encoder cannot prepare a recording, choose **MP4 (software encoding)** in the Recorder's **Format** menu and start again. The software choice is remembered for successful MP4 starts; GIF does not change it. The command-line equivalent is `--software-encoder` on an MP4 `--record` command. It cannot be combined with `--gif` and does not change the saved GUI choice. This changes only the Windows MediaTranscoder hardware-acceleration request, not the region, frame rate, quality, audio or capture permission. The setting does not establish which transform or hardware actually encodes the clip. A failed attempt never automatically starts another recording. Software encoding may consume more CPU and cannot resolve every capture or codec failure.

## Windows check

Run `tests/Test-RecordingReview.ps1 -FfmpegDirectory <bundle-bin> -EvidenceDirectory <new-folder>` with the bundle pinned in `tools/ffmpeg.json`. It creates synthetic red, green, and blue frames with separate tones for each segment. It loads the actual review window, sets the trim from 1 to 2 seconds, and verifies that all 30 output frames are green. It also opens the 960 x 540 frame in the real screenshot editor, compares it with the 640 x 360 preview, and checks that opening it writes no image. The test checks audio boundaries, silent output, cancellation before export and with an active FFmpeg writer, refusal to replace an existing file, and the original's hash. For a disposable Windows VM without the SDK, supply a self-contained WindowsEditorTest executable with `-TestExecutable` in a writable scratch folder. The separate WindowsOcrTest exercises failure of the recording-frame redaction check.

The test does not start Windows Graphics Capture, run an installer, exercise a hardware display transition, or certify screen-reader speech. Check those separately when the release changes those paths.

## Real recording orientation and duration

In an explicitly offline VirtualBox desktop at 100% scaling, run
`tests/Test-RecordingOrientation.ps1 -ConfirmSyntheticDesktop -Executable <self-contained Snipit.exe> -Ffmpeg <pinned-bundle-bin/ffmpeg.exe> -EvidenceDirectory <new-folder>`.
It shows an asymmetric four-color card, records three seconds with both a region and a whole monitor, then verifies duration and all four RGB samples in decoded MP4s. The approved FFmpeg bundle also provides ffprobe to the test (Snipit itself does not require ffprobe). The test records silent video.

The region path supplies packed top-down BGRA. The media type explicitly sets the [positive default stride](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-mt-default-stride-attribute); the D3D11 surface path keeps its own layout. A static desktop can produce only one real frame: the last frame covers the remaining recorded time instead of being assigned a single nominal frame interval. A duration mismatch refuses publication. Physical monitor configurations and device audio are not covered by this synthetic fixture.
