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


def verify(msi, inventory):
    db = HANDLE()
    # MSIDBOPEN_READONLY is NULL. Queries do not apply MSI transactions.
    checked(open_database(str(msi.resolve(strict=True)), None, c.byref(db)), "open MSI read-only")
    try:
        tables = {r[0] for r in select(db, "_Tables", "Name")}
        prop = dict(select(db, "Property", "Property", "Value"))
        action = select(db, "CustomAction", "Action", "Type", "Source", "Target")
        seq = {name: (condition, int(no)) for name, condition, no in select(
            db, "InstallExecuteSequence", "Action", "Condition", "Sequence")}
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

    require(prop.get("ProductName") == "Snipit" and prop.get("ProductVersion") == "0.42.0",
            "Not the expected Snipit package.")
    require(not prop.get("ALLUSERS"), "The authored package is not per-user.")
    require(platform.split(";")[0].lower() == "x64" and word_count & 8,
            "The MSI summary is not x64 without required elevation.")
    require(prop.get("MSIRESTARTMANAGERCONTROL") == "DisableShutdown",
            "The package must not request automatic application shutdown.")
    require(not ({"ServiceInstall", "ServiceControl", "RemoveRegistry", "MoveFile",
                  "DuplicateFile", "MsiEmbeddedChainer"} & tables),
            "Unexpected machine changes, file moves, or chained removal in the MSI.")
    # See MSI Type 18 (installed EXE) + msidbCustomActionTypeInScript
    # (0x400). There is no NoImpersonate, Async, Continue, or script flag.
    require(action == [["PrepareSnipitRemoval", "1042", "SnipitExe", "--prepare-msi-removal"]],
            f"Changed uninstall action: {action}")
    cond, before_removal = seq["PrepareSnipitRemoval"]
    require(cond == 'Installed AND REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE',
            f"Unexpected removal condition: {cond}")
    require(seq["InstallValidate"][1] < seq["InstallInitialize"][1] < before_removal < min(
        seq[action][1] for action in ("ProcessComponents", "RemoveRegistryValues", "RemoveShortcuts", "RemoveFiles")),
        "The checked action is not first, before removing any owned item.")
    require(seq["InstallExecute"][1] < seq["RemoveExistingProducts"][1] < seq["InstallFinalize"][1],
            "Prior MSI removal moved outside the expected replacement transaction.")

    conditions = [condition for condition, _ in launch]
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
    return {"custom_action_type": int(action[0][1]), "action_sequence": before_removal,
            "remove_files_sequence": seq["RemoveFiles"][1],
            "legacy_registrations": 24, "protected_path_searches": 5,
            "architecture": platform, "word_count_flags": word_count,
            "verified_file_table_rows": len(rows), "fixture_install_blocked": inventory["structure_fixture"]}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--msi", type=Path, required=True)
    parser.add_argument("--inventory", type=Path, required=True)
    parser.add_argument("--extracted-files", type=Path,
                        help="The File directory from read-only WiX decompile -x")
    args = parser.parse_args()
    with args.inventory.open(encoding="utf-8") as stream:
        inventory = json.load(stream)
    proof = verify(args.msi, inventory)
    if args.extracted_files:
        proof["verified_cabinet_files"] = verify_readback(args.extracted_files, inventory["files"])
    with args.msi.open("rb") as stream:
        proof["msi_sha256"] = hashlib.file_digest(stream, "sha256").hexdigest()
    print(json.dumps(proof, indent=2))
