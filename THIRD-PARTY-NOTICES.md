# Third-party notices

Snipit's own code uses **no third-party packages** — it is written
against the .NET 10 base libraries, WPF, Windows Forms (tray icon), UI
Automation and Win32/WinRT in-box APIs only.

Release builds include these separate third-party tools:

## FFmpeg (bundled executable)

- **What:** `ffmpeg/ffmpeg.exe` and its DLLs, shipped beside
  `Snipit.exe` and used only for the *Export with FFmpeg* feature
  (WebM/AV1/H.264/MKV/GIF/audio conversions of recordings).
- **Build:** `ffmpeg-n8.1.3-41-ga8029b6528-win64-lgpl-shared-8.1` from
  the FFmpeg-Builds project — the **LGPL** variant (no GPL components
  such as libx264/libx265).
- **License:** GNU Lesser General Public License, version 2.1 or later.
  The full text ships beside the binary as `ffmpeg/LICENSE.txt` and is
  also available at <https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html>.
- **Source:** the corresponding source for the exact build is available
  at <https://github.com/FFmpeg/FFmpeg/tree/a8029b6528fecbcb5d99b331cfc76e6467b9bc77>. The build scripts are at
  <https://github.com/FFmpeg-Builds/FFmpeg-Builds>. The pinned download
  and its SHA256 are recorded in `tools/ffmpeg.json`.
- **Your rights:** FFmpeg is a separate program, not part of Snipit.
  You may replace `ffmpeg/ffmpeg.exe` with your own build — Snipit
  runs whatever is there, or the path set under *Settings → FFmpeg
  override*. Removing the `ffmpeg` folder disables only the export
  feature; everything else in Snipit is unaffected.
- **Why it is bundled:** owner-approved dependency (2026-11-13) so the
  format breadth works out of the box, offline, with nothing to install.

## PortableApps.com Launcher (portable edition only)

The portable installer contains a separate launcher built from the official
PortableApps.com Launcher 2.2.9. It starts Snipit from its packaged app folder.
The launcher uses the GNU General Public License, version 2 or later.
The license and original launcher source are included in
`Other/Source/PortableAppsLauncher`. The Snipit-specific configuration is
in `App/AppInfo/Launcher/SnipitPortable.ini`. The official generator package
and exact SHA-256 are recorded in `packaging/crimsoninstall.json`.
