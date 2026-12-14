# Hosted recording diagnostic

The workflow builds the exact `e89bc063a0f4f4372da8c0b60b4b41171b30e693` recording repair. The diagnostic commit changes only the workflow and this fixture folder. It does not publish packages, install a program, change display settings, or run on a personal computer or native test VM.

The test must run on the named GitHub-hosted Windows Server 2025 x64 push workflow and use its one interactive display. It verifies the approved fixture file hashes before opening the synthetic window. The harness checks the chosen window covers the entire region or display before, during, and after capture. If coverage or access fails, the test stops instead of changing the target or relaxing the checks.

The exact recorder records three seconds per case: 640 × 360 MP4, the same region as GIF, and an uncropped monitor MP4 with the full display covered. Audio is off. The harness reports the real process exit, file byte count and SHA-256. When the preinstalled decoder is present, it also checks codec, dimensions, silence, and both colors from the moving marker. It does not download a decoder. Stage counters and error codes explain failures before media exists.

Do not run this script locally. No image, recording, or raw color file is uploaded. This diagnostic cannot replace proof on an approved Windows 11 x64 machine.
