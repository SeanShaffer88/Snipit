"""Read Win32 MSI tables only. This does not invoke any installer action."""
import argparse
import ctypes as c
from ctypes import wintypes as w
import hashlib
import json
from pathlib import Path
import re
import stat

api = c.WinDLL("msi.dll", use_last_error=True)
HANDLE = w.UINT
P_HANDLE = c.POINTER(HANDLE)


def function(name, *args):
    fn = getattr(api, name)
    fn.argtypes = list(args)
    fn.restype = w.UINT
    return fn


open_database = function("MsiOpenDatabaseW", w.LPCWSTR, w.LPCWSTR, P_HANDLE)
open_view = function("MsiDatabaseOpenViewW", HANDLE, w.LPCWSTR, P_HANDLE)
execute = function("MsiViewExecute", HANDLE, HANDLE)
fetch = function("MsiViewFetch", HANDLE, P_HANDLE)
count = function("MsiRecordGetFieldCount", HANDLE)
get_text = function("MsiRecordGetStringW", HANDLE, w.UINT, w.LPWSTR, c.POINTER(w.DWORD))
close = function("MsiCloseHandle", HANDLE)
get_summary = function("MsiGetSummaryInformationW", HANDLE, w.LPCWSTR, w.UINT, P_HANDLE)
get_summary_property = function(
    "MsiSummaryInfoGetPropertyW", HANDLE, w.UINT, c.POINTER(w.UINT),
    c.POINTER(c.c_int), c.POINTER(w.FILETIME), w.LPWSTR, c.POINTER(w.DWORD)
)
NO_MORE_ITEMS = 259


def require(satisfied, detail):
    if not satisfied:
        raise ValueError(detail)


def checked(result, op):
    if result:
        raise OSError(result, op)


def read(database, query):
    view = HANDLE()
    checked(open_view(database, query, c.byref(view)), query)
    try:
        checked(execute(view, 0), query)
        rows = []
        while True:
            record = HANDLE()
            status = fetch(view, c.byref(record))
            if status == NO_MORE_ITEMS:
                return rows
            checked(status, query)
            try:
                row = []
                for index in range(1, count(record) + 1):
                    text = c.create_unicode_buffer(8192)
                    size = w.DWORD(len(text))
                    checked(get_text(record, index, text, c.byref(size)), query)
                    row.append(text.value)
                rows.append(row)
            finally:
                close(record)
    finally:
        close(view)

def select(database, table, *columns):
    fields = ", ".join(f"`{name}`" for name in columns)
    return read(database, f"SELECT {fields} FROM `{table}`")

def summary(database, *properties):
    values = []
    handle = HANDLE()
    checked(get_summary(database, None, 0, c.byref(handle)), "open MSI summary read-only")
    try:
        for property_id in properties:
            kind, number, time = w.UINT(), c.c_int(), w.FILETIME()
            text = c.create_unicode_buffer(8192)
            size = w.DWORD(len(text))
            checked(get_summary_property(
                handle, property_id, c.byref(kind), c.byref(number), c.byref(time),
                text, c.byref(size),
            ), f"MSI summary property {property_id}")
            values.append(number.value if kind.value in (2, 3) else text.value)
    finally:
        close(handle)
    return values


def verify_readback(root, items):
    all_entries = list(root.iterdir())
    names = {item["file_id"]: item for item in items}
    require(len(names) == len(items) and {path.name for path in all_entries} == set(names),
            "Unpacked cabinet file IDs do not match the inventory.")
    for item in items:
        name = item["file_id"]
        require(re.fullmatch(r"[a-zA-Z][a-zA-Z0-9_]*", name), "Unsafe MSI file ID.")
        path = root / name
        meta = path.lstat()
        require(stat.S_ISREG(meta.st_mode) and not (meta.st_file_attributes & 0x400),
                f"Cabinet readback is not a regular file: {name}")
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        require(meta.st_size == item["bytes"] and item["sha256"] == digest,
                f"Cabinet bytes did not match: {item['path']}")
    return len(items)


def verify(msi, inventory, expected_version):
    db = HANDLE()
    # MSIDBOPEN_READONLY is NULL. Queries do not apply MSI transactions.
    checked(open_database(str(msi.resolve(strict=True)), None, c.byref(db)), "open MSI read-only")
    try:
        tables = {r[0] for r in select(db, "_Tables", "Name")}
        prop = dict(select(db, "Property", "Property", "Value"))
        action = select(db, "CustomAction", "Action", "Type", "Source", "Target")
        binary = select(db, "Binary", "Name") if "Binary" in tables else []
        seq = {name: (condition, int(no)) for name, condition, no in select(
            db, "InstallExecuteSequence", "Action", "Condition", "Sequence")}
        ui = {name: (condition, int(no)) for name, condition, no in select(
            db, "InstallUISequence", "Action", "Condition", "Sequence")}
        other_sequences = {table: {row[0] for row in select(db, table, "Action")}
                           for table in ("AdminUISequence", "AdminExecuteSequence", "AdvtExecuteSequence")
                           if table in tables}
        launch = select(db, "LaunchCondition", "Condition", "Description")
        register = select(db, "Registry", "Root", "Key", "Name")
        remove = select(db, "RemoveFile", "FileName", "DirProperty", "InstallMode")
        file_rows = select(db, "File", "File", "FileName", "FileSize")
        search = dict(select(db, "AppSearch", "Property", "Signature_"))
        loc = {r[0]: (int(r[1]), r[2], r[3], int(r[4])) for r in select(
            db, "RegLocator", "Signature_", "Root", "Key", "Name", "Type")}
        directories = select(db, "Directory", "Directory", "Directory_Parent", "DefaultDir")
        aliases = {r[0]: (r[1], int(r[2])) for r in select(db, "DrLocator", "Signature_", "Path", "Depth")}
        signatures = dict(select(db, "Signature", "Signature", "FileName"))
        media = select(db, "Media", "Cabinet")
        platform, word_count = summary(db, 7, 15)
    finally:
        close(db)

    require(prop.get("ProductName") == "Snipit" and prop.get("ProductVersion") == expected_version,
            "Not the expected Snipit package.")
    require(not prop.get("ALLUSERS"), "The authored package is not per-user.")
    require(platform.split(";")[0].lower() == "x64" and word_count & 8,
            "The MSI summary is not x64 without required elevation.")
    require(prop.get("MSIRESTARTMANAGERCONTROL") == "DisableShutdown",
            "The package must not request automatic application shutdown.")
    require(not ({"ServiceInstall", "ServiceControl", "RemoveRegistry", "MoveFile",
                  "DuplicateFile", "MsiEmbeddedChainer"} & tables),
            "Unexpected machine changes, file moves, or chained removal in the MSI.")
    # Removal remains a checked impersonated Type 18 + InScript (0x400).
    # Optional startup is exactly Type 18 + Async (0x80) + Continue (0x40),
    # no InScript or NoImpersonate flag. It must not wait on the tray process.
    require(sorted(action) == sorted([
        ["PrepareSnipitRemoval", "1042", "SnipitExe", "--prepare-msi-removal"],
        ["PrepareRunningUpgrade", "1", "SnipitUpgradeGate", "PrepareRunningUpgrade"],
        ["RequireStoppedUpgrade", "1", "SnipitUpgradeGate", "RequireStoppedUpgrade"],
        ["LaunchSnipitAfterInstall", "210", "SnipitExe", "--post-install"],
        ["SetSnipitExpectedRoot", "51", "SnipitExpectedRoot", "[LocalAppDataFolder]Snipit-Installed\\"],
        ["RejectSnipitTargetOverride", "19", "", "This MSI can use only the fixed Snipit-Installed folder in your Windows local app data."],
    ]),
            f"Unexpected MSI custom action: {action}")
    launch_condition = ('UILevel = 5 AND NOT Installed AND NOT REMOVE AND NOT REINSTALL '
                        'AND NOT MsiRunningElevated AND NOT MsiSystemRebootPending '
                        'AND NOT SnipitStructureFixture AND SNIPIT_LAUNCH_AFTER_INSTALL = "1"')
    require(prop.get("SNIPIT_LAUNCH_AFTER_INSTALL") == "1" and
            ui.get("LaunchSnipitAfterInstall") == (launch_condition, -1) and
            "LaunchSnipitAfterInstall" not in seq and
            all("LaunchSnipitAfterInstall" not in rows for rows in other_sequences.values()),
            "Optional startup must be limited to full-UI success; no execute, failure or maintenance launch.")
    preclose_condition = ("UILevel = 5 AND WIX_UPGRADE_DETECTED AND NOT Installed AND NOT REMOVE "
                          "AND NOT REINSTALL AND NOT MsiRunningElevated AND NOT SnipitStructureFixture")
    guard_condition = ("WIX_UPGRADE_DETECTED AND NOT Installed AND NOT REMOVE AND NOT REINSTALL "
                       "AND NOT SnipitStructureFixture")
    require(binary == [["SnipitUpgradeGate"]] and
            ui.get("PrepareRunningUpgrade", (None, 0))[0] == preclose_condition and
            ui["LaunchConditions"][1] < ui["CostFinalize"][1] < ui["PrepareRunningUpgrade"][1] < ui["ExecuteAction"][1] and
            seq.get("RequireStoppedUpgrade", (None, 0))[0] == guard_condition and
            seq["RejectSnipitTargetOverride"][1] < seq["RequireStoppedUpgrade"][1] < seq["InstallValidate"][1] and
            "PrepareRunningUpgrade" not in seq and "RequireStoppedUpgrade" not in ui and
            all(not ({"PrepareRunningUpgrade", "RequireStoppedUpgrade"} & rows) for rows in other_sequences.values()),
            "Running upgrade gate must close only after full-UI validation and independently check before file validation.")
    require(
        seq["CostFinalize"][1] < seq["SetSnipitExpectedRoot"][1]
        < seq["RejectSnipitTargetOverride"][1] < seq["InstallValidate"][1],
        "The authored target constraint is not run after costing and before validation.",
    )
    require(seq["RejectSnipitTargetOverride"][0] ==
            "NOT LocalAppDataFolder OR NOT SnipitMsiRoot OR SnipitMsiRoot ~<> SnipitExpectedRoot",
            "The costed target is not compared against the private expected path.")
    cond, before_removal = seq["PrepareSnipitRemoval"]
    require(cond == 'Installed AND REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE',
            f"Unexpected removal condition: {cond}")
    require(seq["InstallValidate"][1] < seq["InstallInitialize"][1] < before_removal < min(
        seq[action][1] for action in ("ProcessComponents", "RemoveRegistryValues", "RemoveShortcuts", "RemoveFiles")),
        "The checked action is not first, before removing any owned item.")
    require(seq["InstallExecute"][1] < seq["RemoveExistingProducts"][1] < seq["InstallFinalize"][1],
            "Prior MSI removal moved outside the expected replacement transaction.")

    conditions = [condition for condition, _ in launch]
    require("Installed OR (Msix64 AND MsiNTProductType = 1 AND SNIPIT_WINBUILD >= 22000)" in conditions,
            "The installer is not limited to Windows 11 x64 desktop.")
    require(loc[search["SNIPIT_WINBUILD"]] ==
            (2, r"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", 18),
            "The Windows version check is not the native 64-bit build lookup.")
    # Check the actual package text in every old EXE refusal, not just the source.
    legacy = [description for condition, description in launch if "OLD_" in condition]
    backup_first_message = (
        "Older Snipit EXE found. In its shortcut properties, use Open File Location. "
        "Uninstall may delete files there. Copy your files, captures and settings outside that folder. "
        "Check the copies open. Only then uninstall in Windows Settings and reopen this MSI."
    )
    require(len(legacy) == 7 and all(description == backup_first_message for description in legacy),
            "Every old EXE refusal must tell users how to copy and check files before uninstall.")
    old_keys = ("Snipit", "{3114132b-886c-4c1f-9e39-8d9cd4fa970d}_is1",
                "{3114132b-886c-4c1f-9e39-8d9cd4fa970d}}_is1")
    prefix = r"Software\Microsoft\Windows\CurrentVersion\Uninstall" + "\\"
    for kind, key in zip(("CRIMSON", "INNO1", "INNO2"), old_keys):
        for root, root_value in (("HKCU", 1), ("HKLM", 2)):
            for bits, flags in ((32, 2), (64, 18)):
                for suffix, value in (("NAME", "DisplayName"), ("REMOVE", "UninstallString")):
                    name = f"OLD_{kind}_{root}_{bits}_{suffix}"
                    require(loc[search[name]] == (root_value, prefix + key, value, flags),
                            f"Missing the exact legacy registry search: {name}")
                    require(any(name in condition for condition in conditions),
                            f"The legacy result does not gate install: {name}")
    for name, path in (
        ("OLD_DEFAULT_USER", r"[LocalAppDataFolder]Programs\Snipit"),
        ("OLD_DEFAULT_MACHINE64", r"[ProgramFiles64Folder]Snipit"),
        ("OLD_DEFAULT_MACHINE32", r"[ProgramFilesFolder]Snipit"),
        ("SNIPIT_MSI_TARGET_EXISTS", r"[LocalAppDataFolder]Snipit-Installed"),
        ("SNIPIT_MSI_TARGET_DATA", r"[LocalAppDataFolder]Snipit-Installed\data"),
    ):
        require(aliases[search[name]] == (path, 0), f"Unexpected path lookup: {name}")
        if name.startswith("OLD_DEFAULT_"):
            require(signatures[search[name]].split("|")[-1] == "Snipit.exe",
                    f"Legacy path check does not distinguish a live product: {name}")
        require(any(name in condition for condition in conditions), f"Path lookup is unused: {name}")
    require(any(row[:2] == ["SnipitMsiRoot", "LocalAppDataFolder"]
                and row[2].split("|")[-1] == "Snipit-Installed" for row in directories),
            "The target is not a distinct current-user directory.")
    require(all(root == "1" and key in (
        r"Software\Snipit\WindowsInstaller", r"Software\Snipit\WindowsInstaller\Payload")
        for root, key, _ in register), "Registry writes escape the MSI's own HKCU marker keys.")
    require(remove == [["", "SnipitMsiRoot", "2"]],
            "Only the empty MSI-owned directory may be removed as an extra entry.")
    require(media and all(row[0].startswith("#") for row in media), "The payload is not embedded.")

    rows = {file_id: (file_name.split("|")[-1], int(size)) for file_id, file_name, size in file_rows}
    expected = {item["file_id"]: (Path(item["path"]).name, item["bytes"])
                for item in inventory["files"]}
    require(rows == expected, "The MSI files do not match the reviewed payload inventory.")
    require(not any(path.lower() == "uninstall.exe" for path, _ in rows.values()),
            "The MSI has a private executable uninstaller.")
    require(("NOT SnipitStructureFixture" in conditions) == inventory["structure_fixture"],
            "The synthetic package is not tagged and blocked as expected.")
    _, owned, _, _ = ownership(msi)
    shortcut_remainder(owned, renamed=True)
    return {"custom_action_type": 1042, "action_sequence": before_removal,
            "remove_files_sequence": seq["RemoveFiles"][1],
            "legacy_registrations": 24, "protected_path_searches": 5,
            "architecture": platform, "word_count_flags": word_count,
            "windows_minimum_native_build": 22000, "fixed_target_guard": True,
            "remove_existing_products_sequence": seq["RemoveExistingProducts"][1],
            "install_finalize_sequence": seq["InstallFinalize"][1],
            "verified_file_table_rows": len(rows), "fixture_install_blocked": inventory["structure_fixture"],
            "launch_custom_action_type": 210, "launch_ui_success_sequence": -1,
            "running_upgrade_ui_sequence": ui["PrepareRunningUpgrade"][1],
            "running_upgrade_execute_guard_sequence": seq["RequireStoppedUpgrade"][1]}


OWNERSHIP_TABLES = {
    "Directory": ("Directory", "Directory_Parent", "DefaultDir"),
    "Component": ("Component", "ComponentId", "Directory_", "Attributes", "Condition", "KeyPath"),
    "File": ("File", "Component_", "FileName", "Attributes"),
    "Registry": ("Registry", "Root", "Key", "Name", "Value", "Component_"),
    "FeatureComponents": ("Feature_", "Component_"),
    "Shortcut": ("Shortcut", "Directory_", "Name", "Component_", "Target"),
    "RemoveFile": ("FileKey", "Component_", "FileName", "DirProperty", "InstallMode"),
}


def ownership(msi):
    db = HANDLE()
    checked(open_database(str(msi.resolve(strict=True)), None, c.byref(db)), "open MSI ownership read-only")
    try:
        prop = dict(select(db, "Property", "Property", "Value"))
        keys = {name: sorted(select(db, name, *fields)) for name, fields in OWNERSHIP_TABLES.items()}
        sequence = {action: (condition, int(order)) for action, condition, order in
                    select(db, "InstallExecuteSequence", "Action", "Condition", "Sequence")}
        upgrade = select(db, "Upgrade", "UpgradeCode", "VersionMin", "VersionMax",
                         "Language", "Attributes", "Remove", "ActionProperty")
        return prop, keys, sequence, upgrade
    finally:
        close(db)


# Exact, reviewed shortcut component migration. Distinct HKCU marker key paths
# let the prior product remove its old links during late major upgrade.
SHORTCUT_COMPONENTS = (
    ("Start", "ProgramMenuFolder", "Snipit", "{CF71AE16-5B66-419A-945E-5A2497693DC4}",
     "{F97ADA50-24E8-4492-9B56-37BF78FC5157}"),
    ("Desktop", "DesktopFolder", "DesktopShortcut", "{D71CF10A-B4E1-4414-A39E-F7351FA64D04}",
     "{7C424018-B3A9-49C4-A841-890C209B485D}"),
)


def shortcut_remainder(owned, *, renamed):
    """Validate both exact owned links, then exclude only their reviewed rows."""
    suffix = "Named" if renamed else ""
    display = "Snipit" if renamed else "Snipit (Installed)"
    remainder = {table: list(rows) for table, rows in owned.items()}
    for name, directory, feature, legacy_guid, renamed_guid in SHORTCUT_COMPONENTS:
        component = f"Snipit{name}Link{suffix}"
        guid = renamed_guid if renamed else legacy_guid
        rows = [r for r in owned["Component"] if r[0] == component]
        require(len(rows) == 1 and rows[0][:5] == [component, guid, directory, "260", ""],
                f"Unexpected shortcut component: {component}")
        keypath = rows[0][5]
        require(bool(keypath), f"Missing shortcut key path: {component}")
        registry = [keypath, "1", r"Software\Snipit\WindowsInstaller", f"{name}Shortcut{suffix}", "#1", component]
        require([r for r in owned["Registry"] if r[-1] == component] == [registry],
                f"Unexpected shortcut marker: {component}")
        feature_row = [feature, component]
        require([r for r in owned["FeatureComponents"] if r[1] == component] == [feature_row],
                f"Unexpected shortcut feature: {component}")
        links = [r for r in owned["Shortcut"] if r[3] == component]
        require(len(links) == 1 and links[0][:2] == [f"Snipit{name}", directory]
                and links[0][2].split("|")[-1] == display
                and links[0][4] == "[SnipitMsiRoot]Snipit.exe", f"Unexpected shortcut: {component}")
        require(not any(r[1] == component for table in ("File", "RemoveFile") for r in owned[table]),
                f"Unexpected additional shortcut-owned files: {component}")
        for table, row in (("Component", rows[0]), ("Registry", registry),
                           ("FeatureComponents", feature_row), ("Shortcut", links[0])):
            remainder[table].remove(row)
    require(not remainder["Shortcut"], "Unexpected additional MSI shortcuts.")
    return remainder


def version_tuple(version):
    require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version), f"Invalid MSI version: {version}")
    fields = tuple(map(int, version.split(".")))
    require(all(field <= limit for field, limit in zip(fields, (255, 255, 65535))),
            f"MSI version exceeds the Windows Installer limits: {version}")
    return fields


def verifying_upgrade(candidate, prior, prior_digest):
    with prior.open("rb") as stream:
        require(hashlib.file_digest(stream, "sha256").hexdigest() == prior_digest,
                "Prior MSI does not match the reviewed hash.")
    old_prop, old, old_seq, old_upgrade = ownership(prior)
    new_prop, new, new_seq, new_upgrade = ownership(candidate)
    require(old_prop["UpgradeCode"] == new_prop["UpgradeCode"] and
            old_prop["ProductCode"] != new_prop["ProductCode"],
            "UpgradeCode must stay the same and ProductCode must change.")
    require(version_tuple(new_prop["ProductVersion"]) > version_tuple(old_prop["ProductVersion"]),
            "The candidate must use a new MSI product version.")
    require(old_prop.get("SnipitStructureFixture") == new_prop.get("SnipitStructureFixture"),
            "Never compare a fixture as the predecessor of a real MSI.")
    require(not old_prop.get("ALLUSERS") and not new_prop.get("ALLUSERS"),
            "This upgrade check is only for per-user packages.")
    for prop, sequence, upgrade in ((old_prop, old_seq, old_upgrade), (new_prop, new_seq, new_upgrade)):
        require(sequence["FindRelatedProducts"][0] == "" and
                sequence["FindRelatedProducts"][1] < sequence["InstallValidate"][1],
                "FindRelatedProducts must run before install validation.")
        require(sequence["RemoveExistingProducts"][0] == "" and sequence["InstallExecute"][1]
                < sequence["RemoveExistingProducts"][1] < sequence["InstallFinalize"][1],
                "RemoveExistingProducts must stay within the replacement transaction.")
        code, product_version = prop["UpgradeCode"], prop["ProductVersion"]
        # Compare exact WiX MajorUpgrade ranges, excluding the same version
        # and limiting newer products to detection without removal.
        require(sorted(upgrade) == sorted([
            [code, "", product_version, "", "1", "", "WIX_UPGRADE_DETECTED"],
            [code, product_version, "", "", "2", "", "WIX_DOWNGRADE_DETECTED"],
        ]), "The package upgrade ranges or replacement flags changed.")
    renamed = old != new
    if renamed:
        old_remainder = shortcut_remainder(old, renamed=False)
        new_remainder = shortcut_remainder(new, renamed=True)
    else:
        old_remainder, new_remainder = old, new
    for table in OWNERSHIP_TABLES:
        require(old_remainder[table] == new_remainder[table],
                f"{table} ownership changed outside the reviewed shortcut migration; do not assume rollback.")
    return {"prior_sha256": prior_digest, "prior_version": old_prop["ProductVersion"],
            "candidate_version": new_prop["ProductVersion"], "compared_ownership_tables": len(OWNERSHIP_TABLES), "unchanged_ownership_tables": sum(old[t] == new[t] for t in OWNERSHIP_TABLES),
            "reviewed_shortcut_rename": renamed, "native_rollback_qualified": False}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--msi", type=Path, required=True)
    parser.add_argument("--inventory", type=Path, required=True)
    parser.add_argument("--product-version", required=True)
    parser.add_argument("--extracted-files", type=Path,
                        help="The File directory from read-only WiX decompile -x")
    parser.add_argument("--upgrade-gate", type=Path,
                        help="Expected embedded native gate DLL; requires --extracted-files")
    parser.add_argument("--prior-msi", type=Path)
    parser.add_argument("--prior-sha256")
    args = parser.parse_args()
    version_tuple(args.product_version)
    if bool(args.prior_msi) != bool(args.prior_sha256):
        parser.error("--prior-msi and --prior-sha256 must be supplied together")
    with args.inventory.open(encoding="utf-8") as stream:
        inventory = json.load(stream)
    proof = verify(args.msi, inventory, args.product_version)
    if args.prior_msi:
        proof["authored_upgrade"] = verifying_upgrade(args.msi, args.prior_msi, args.prior_sha256.lower())
    if args.extracted_files:
        proof["verified_cabinet_files"] = verify_readback(args.extracted_files, inventory["files"])
    if args.upgrade_gate:
        require(args.extracted_files is not None, "Embedded binary readback needs the extracted File directory.")
        embedded = args.extracted_files.parent / "Binary" / "SnipitUpgradeGate"
        require(embedded.is_file() and not embedded.is_symlink(), "Expected native gate stream missing.")
        with embedded.open("rb") as stream:
            embedded_hash = hashlib.file_digest(stream, "sha256").hexdigest()
        with args.upgrade_gate.open("rb") as stream:
            compiled_hash = hashlib.file_digest(stream, "sha256").hexdigest()
        require(embedded_hash == compiled_hash, "MSI native gate bytes do not match the compiled DLL.")
        proof["embedded_upgrade_gate_sha256"] = embedded_hash
    with args.msi.open("rb") as stream:
        proof["msi_sha256"] = hashlib.file_digest(stream, "sha256").hexdigest()
    print(json.dumps(proof, indent=2))
