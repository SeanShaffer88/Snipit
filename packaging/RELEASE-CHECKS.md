# Windows release checks

The **Release** workflow also runs as a rehearsal on packaging pull requests or when run manually. Those runs cannot publish. Only a successful version tag run can publish the checked Setup and PortableApps installer.

- The standard Setup and PortableApps staging tool use the same pinned CrimsonInstall release. Update `packaging/crimsoninstall.json` and `packaging/build-setup.ps1` together. The JSON contains the full source commit, size, and SHA-256. The release check requires the latest stable asset, a tag that points to the exact current CrimsonInstall main, and successful CI on that commit. Unavailable evidence fails the check. If current main has not shipped, qualify and publish CrimsonInstall first. A docs-only change on its main also requires a new verified pin under this strict policy.
- The Windows test uses the hash-pinned Snipit 0.29.1 Inno Setup and the actual candidate Setup. It checks that the all-users preview refuses a second install. It then requires a safe direct upgrade or clear uninstall-first guidance and a proven reinstall. One registered copy must remain, the installed executable must match the staged payload, and settings and the test capture must not change. The test only runs on fresh GitHub-hosted Windows runners. It never uses `--force` or installs the fixture for all users.
- PortableApps remains an independent package using its official compiler, with the existing root launcher proof. The publish job receives the checked files only after both release checks pass and verifies their hashes before uploading.

CrimsonInstall v0.17.0 refuses a second install beside the 0.29.1 copy, which `packaging/installer.toml` names in `legacy_uninstall_keys`. A release stays blocked until both tests pass.
