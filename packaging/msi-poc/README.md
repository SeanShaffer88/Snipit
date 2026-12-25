# Snipit MSI proof of concept

This is an engineering package for a disposable test machine. It is not a
release. It does not replace the published Setup or the PortableApps package.
This source is the Windows 11 x64 engineering successor to the separate
native proof package. Do not use a receipt for one package as proof for
the other.

## What this package changes

- It installs for the current user, in %LOCALAPPDATA%\Snipit-Installed. Start
  has a shortcut. The desktop shortcut is a separate MSI feature. The package
  does not set startup options or request elevation. Successful full-UI
  clean installations and major upgrades start Snipit in the tray once.
  Quiet/basic/reduced UI, repair, uninstall, failure, and elevated cases do
  not start a new tray instance. Another running copy is never activated. To opt out of
  a full-UI install, use `msiexec /i <path-to-msi> SNIPIT_LAUNCH_AFTER_INSTALL=0`.
  The automatic launch is a client-side success action, never part of the
  rollback transaction. Snipit checks its current user/session, elevation,
  installed path and own marker before opening any settings; a running
  copy is left alone rather than asked to open Settings.
- Start at login in Settings recognizes the MSI-owned fixed current-user path
  and `AppFiles` marker, rather than requiring an older EXE uninstall entry.
  The exact running executable and app directory must match; portable Data,
  foreign copies and linked root/executable are refused. Older supported
  registrations still require their exact running path. The option is not
  automatically enabled by installation. It writes only the ordinary quoted
  executable command to the current user's Run key; a different command or
  registry type under the same value name is never overwritten or deleted.
  Windows retains control of startup-app policy, so the registered preference
  is not a guarantee if Windows itself disables that entry. Major upgrades do
  not remove it. Turn the option off before final removal: the MSI's existing
  pre-removal hook does not transactionally restore a startup value if a later
  removal fails, so automatic Run-value cleanup on uninstall is not added in
  this change. This is a separate cleanup/rollback follow-up, not automatic
  startup enablement.
- A full interactive MSI major upgrade uses an embedded checked native gate
  after launch conditions and costing, before file validation. It requires
  an exact installed target, current-user registration, same session and
  ordinary user token, one process, and the identifiable hidden shutdown
  window. New builds refuse busy commands, captures, recordings, schedules,
  background workflows and open windows through a synchronous cooperative
  message. The gate waits on the actual process handle and requires exit 0.
  Quiet/basic or elevated upgrades refuse a still-running installed instance;
  the execute gate is read-only and never kills or restarts a process.
  Windows Restart Manager automatic shutdown stays disabled.
- The released 0.45.0 and 0.46.0 builds lack a cooperative busy query. Only
  their exact known MSI EXE/DLL hashes qualify for a conservative old-tray
  check: no visible windows, exactly one hidden close window, intact current
  same-day startup log with launch timestamp matching process creation, and
  no post-launch activity except known WGC warm-up messages. Recheck immediately
  before sending WM_CLOSE to that window only. This does not mathematically
  prove atomic idle state in an older application; old log writes may be lost
  and UI state may change. Any uncertain observation, rolled/stale log or
  post-launch activity refuses the upgrade and asks the user to exit normally.
  No force termination, broad PID kill or externally opened log contents.
- It refuses known old Snipit EXE registrations in HKCU and HKLM, in both
  registry views. It also refuses a Snipit.exe at a known old default path.
  It does not run an old uninstaller, edit an old key, or clean an old folder.
  An old Uninstall.exe by itself is not a reason to block the new, separate
  directory. An unknown custom path with no registration is not detectable
  by this declarative check. Do not use this package for that case.
- The MSI owns only the declared publish files, its shortcuts, and its own
  HKCU marker keys. It removes the new program directory only if empty.
  It does not manage captures or the %APPDATA%\Snipit and SharpSnip settings
  folders. An existing new target folder blocks a first install; a portable
  data marker also blocks a new MSI upgrade into that folder.
- A new installation requires Windows 11 x64 desktop (build 22000 or later).
  The package gets the build number from the native 64-bit registry. The
  execute sequence compares the costed target path with the fixed current-user
  path before it validates the installation. This is a path-string check. It
  does not prove that Windows resolves the folder without a link.

## Back up before you remove an older EXE

A test of the published Snipit 0.41.1 EXE showed that its uninstaller can
remove another file from the old program folder. The new MSI does not run
or change that uninstaller. See [how to find the actual old folder and
verify a backup](../../README.md#move-from-an-older-exe-installation) before
uninstalling in Windows Settings.

Windows Installer does not upgrade an older EXE installation in place. Do not
try to use the MSI while the old program or its registration remains. The old
path, shortcut choices, and startup choices do not transfer. Keep the backup.
These steps do not apply to a clean MSI installation or a PortableApps copy.

## Removal check

After InstallInitialize, Windows Installer calls the installed Snipit.exe
file with --prepare-msi-removal. It waits and checks the exit code. The action
runs as the current user, not as an elevated helper. This removal action
never closes an app. It applies to a full uninstall, not to removal of an
earlier MSI by a major upgrade. Its order is before file, shortcut, and
registry removal. If the app refuses, Windows Installer stops.

The CLI validates the installed context, refuses if an active Snipit copy
could still own Print Screen, and verifies the prior value before it clears
the app's recovery record. A portable copy is not closed or modified. If it
blocks removal, exit it normally and try again.

## Build without installing

Use the reviewed Windows x64 self-contained publish from an isolated checkout.
It must contain the reviewed removal command. Copy THIRD-PARTY-NOTICES.md
from this source into a new publish directory. Do not point these tools at an
existing user install. To include recording, get the archive specified in
tools/ffmpeg.json. Stage the archive before generating the file list. The
overlay script checks the pin and copies only ffmpeg.exe, the shared DLLs,
and LICENSE.txt. It does not run FFmpeg. Keep the overlay receipt with the
MSI file hashes. Use a new publish directory if staging fails.
The inventory script lists and hashes the exact publish files
except debug symbols. It refuses linked paths, app/user state and a portable
data directory. The MSI compiles an explicit file/component list from it.

~~~~powershell
dotnet publish src/Snipit.App/Snipit.App.csproj -c Release -r win-x64 --self-contained true -o $payload
Copy-Item -LiteralPath THIRD-PARTY-NOTICES.md -Destination $payload
python packaging/msi-poc/stage_ffmpeg.py --bundle $archive --payload $payload --receipt $overlayReceipt
python packaging/msi-poc/payload_inventory.py --payload $payload --fragment $fragment --inventory $inventory
./packaging/msi-poc/Build-UpgradeGate.ps1 -OutputDir $gateBuild -RunPolicyTests
$gate = Join-Path $gateBuild "SnipitUpgradeGate.dll"
& $wix build -arch x64 -d "ProductCode=$reviewedProductCode" -d "ProductVersion=$productVersion" -d "AppIcon=$appIcon" -d "PayloadDir=$payload" -d "StructureFixture=0" -d "UpgradeGate=$gate" -out $msi packaging/msi-poc/Snipit-Standard.wxs $fragment
python packaging/msi-poc/verify_msi.py --msi $msi --inventory $inventory --product-version $productVersion
& $wix msi decompile -x $readback -o $decompiledSource $msi
python packaging/msi-poc/verify_msi.py --msi $msi --inventory $inventory --product-version $productVersion --extracted-files (Join-Path $readback 'File') --upgrade-gate $gate
~~~~

Use the approved WiX 5.0.2 binary. Its SHA-256 is
53c9b07507c5812dc78ccc9c9ad3ddf37af068ea56da08399a212958a6346909.
The read-only verifier does not run an installer. It checks the table data
and compares the MSI file inventory to the publish list. The optional
read-back checks the SHA-256 of each file from the MSI cabinet and the embedded native upgrade gate against its compiled DLL. Visual Studio x64 C++ build tools and a complete Windows SDK are required; policy tests run without an installer. For a synthetic
two-file payload, use --fixture on the inventory command, set
StructureFixture=1, and omit the generated fragment from the WiX command.
That synthetic MSI has a launch condition that blocks installation. Do not
use the overlay for a structure fixture.

## Compare two MSI versions

A major upgrade uses a new ProductCode and a higher three-part MSI
ProductVersion. Keep UpgradeCode and per-user scope the same. The engine
schedules removal of the prior MSI after InstallExecute and before
InstallFinalize. This schedule is inside the MSI transaction. It does not
by itself prove rollback.

Supply --prior-msi and --prior-sha256 to the verifier to check the reviewed
predecessor. The verifier compares seven ownership tables, including component
GUIDs, key paths, file names, shortcuts, and removal entries. Stop if the
layout changes. Review a migration design before admitting added, moved,
or removed components. The only reviewed exception for 0.49.0 is the two
old Snipit (Installed) links migrating to Snipit: each has a new component GUID
and private HKCU marker, while feature IDs and target remain unchanged. The
verifier compares all remaining ownership rows exactly. A passing static
comparison does not show that repair
or rollback works on Windows.

The native proof package includes the app and its .NET runtime. It does not
include the separate pinned FFmpeg overlay. Its tests cannot qualify
recording or replace native tests for this successor.

## Before release

- In a disposable Windows guest, test the verified v0.41.1 EXE, old Inno
  registration, both scopes, custom folders, and a stale Uninstall.exe by
  itself. Check that a blocked install does not change files or keys. Run the
  documented uninstall-first flow and compare preserved settings and captures.
- Use the exact MSI with Windows Settings and quiet Windows Installer
  removal. Confirm current-user registry access, a nonzero refusal that
  leaves the installed files and shortcuts intact, and success when no
  other copy holds Print Screen. Test the original Print Screen states
  1, 0, and missing, plus no record and malformed settings.
- Test a second Windows user, a portable copy, locked files, known folder and
  registry ownership, and MSI upgrade, cancellation, and rollback with a
  separately staged newer MSI. Verify that unrelated files and settings stay
  in place. A restart request is not a clean-removal result.
- Check that custom target overrides fail before file changes. Check the
  Windows 11 minimum-build boundary and that Windows 10 and Windows Server
  fail the new-install condition. Verify real guest path resolution,
  including a safe junction test to an unrelated sentinel directory.
- In the upgrade test, check that the earlier and newer MSI have exact
  read-back inventories and equal ownership tables except for the reviewed
  shortcut rename. On upgrade, verify exactly one Snipit.lnk in Start and, if
  selected, Desktop; old Snipit (Installed).lnk and old MSI markers are absent.
  Verify optional Desktop feature selection, repair, uninstall, and rollback.
  Test successful upgrade
  and an interrupted or failed upgrade. Check registration, file hashes,
  shortcuts, Print Screen state, and preserved data after rollback. Do not
  claim rollback if any check fails.
- Run `tests/Test-MsiLaunch.ps1` on the isolated offline Windows guest
  with the exact current and prior MSI packages, matching hashes/product
  codes in native-input.json on read-only SNIPLCH optical media. Verify
  full UI clean and upgrade startup, exact non-elevated process, duplicate
  startup no-op, ordinary repair/uninstall, quiet/basic/explicit opt-out,
  and the native legacy refusal. Never use this script on a host profile.
- Record native logs, hashes, and package identity. Test Snipit's recording
  flow and FFmpeg file ownership with the pinned overlay. Check current
  third-party notices. Do not reuse EXE or PortableApps evidence for this MSI.

## Running upgrade qualification

The former EXE installer regression Test-UpgradeClose.ps1 is **not**
MSI evidence. After staging the exact newer MSI, attach the exact released
0.46.0 MSI as prior media. In the isolated ordinary-user native guest run
Test-MsiLaunch.ps1 -Phase RunningUpgrade -ConfirmSyntheticDesktop: seed
settings and a real old-app library/project, start the exact old tray, open
the new MSI with its default UI (no forced /qf), and check real prior exit 0,
new exact ordinary-user tray startup once, and preserved settings/library.
The candidate remains installed but stopped for the subsequent UI tests.

Also run DefaultFull, QuietRunning, BusyEditor followed by BusyAttempt
and BusyCheck (make a real unsaved annotation before attempting), and
BusyRecording followed by BusyAttempt and BusyCheck (start a real
recording of the synthetic desktop first). Each busy fixture requires an
actual install refusal, intact old process and project/settings, no candidate
registration and no new launch. Confirm the visible annotation or still-active
recording manually before saving/stopping/closing it normally. Keep fixture
evidence isolated; use separate clean synthetic state between cases. No
forced termination or rerun of already-passed unaffected checks. Validate
normal full/quiet/basic/repair/removal and legacy guard on relevant exact
stage before promotion. The old-tray heuristic must not be described as an
atomic busy query. The new protocol can be tested directly against a running
new build, but actual older-to-new default MSI is the mandatory native gate.
