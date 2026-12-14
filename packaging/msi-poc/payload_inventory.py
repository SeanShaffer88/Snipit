"""Render only audited, isolated publish files into a per-user WiX fragment."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import stat
import uuid
import xml.etree.ElementTree as et

NAMESPACE = uuid.UUID("7846F65D-C1D5-42F6-B956-B2F2AE8C216E")
REPARSE = 0x400
BASE = {"Snipit.exe": "SnipitExe", "THIRD-PARTY-NOTICES.md": "SnipitNotices"}


def no_reparse(path):
    metadata = path.lstat()
    if metadata.st_file_attributes & REPARSE:
        raise ValueError(f"Reparse points cannot enter the MSI payload: {path.name}")
    return metadata


def identifier(kind, name):
    return kind + hashlib.sha256(name.casefold().encode("utf-8")).hexdigest()[:24]


def generate(payload, output, inventory, fixture=False):
    # The caller supplies a dedicated, newly built publish directory. Do not
    # follow a link supplied as the source or any link below it.
    if not payload.is_absolute() or not stat.S_ISDIR(no_reparse(payload).st_mode):
        raise ValueError("The payload must be an absolute, regular directory.")
    files = {}
    size = 0
    for directory, dirs, names in os.walk(payload, followlinks=False):
        for name in dirs:
            if name.casefold() == "data":
                raise ValueError("A portable data directory cannot enter this per-user MSI.")
            no_reparse(Path(directory) / name)
        for name in names:
            source = Path(directory) / name
            metadata = no_reparse(source)
            if not stat.S_ISREG(metadata.st_mode):
                raise ValueError(f"Not a regular file: {name}")
            if source.suffix.casefold() == ".pdb":
                continue  # Build symbols are not part of an installed app.
            relative = source.relative_to(payload).as_posix()
            if relative.casefold() in files:
                raise ValueError(f"Two case-insensitive MSI payload paths: {name}")
            if name.casefold() in {"uninstall.exe", "settings.json", "install.json"}:
                raise ValueError(f"Install or user state is not a payload file: {name}")
            if any(c in relative for c in '"[]$\\'):
                raise ValueError(f"Unsupported MSI path: {name}")
            files[relative.casefold()] = (relative, source, metadata.st_size)
            size += metadata.st_size
            if len(files) > 1000 or size > 512 * 1024 * 1024:
                raise ValueError("The payload exceeds the proof-of-concept bounds.")

    names = {relative for relative, _, _ in files.values()}
    required = set(BASE)
    if not fixture:
        required.update({"Snipit.dll", "Snipit.runtimeconfig.json", "hostfxr.dll"})
    if not required <= names or (fixture and names != set(BASE)):
        raise ValueError("The payload does not have the required files for this mode.")

    wix = et.Element("Wix", {"xmlns": "http://wixtoolset.org/schemas/v4/wxs"})
    fragment = et.SubElement(wix, "Fragment")
    root = et.SubElement(fragment, "DirectoryRef", {"Id": "SnipitMsiRoot"})
    group = et.SubElement(fragment, "ComponentGroup", {"Id": "SnipitPublishedPayload"})
    locations = {"": root}
    items = []
    for relative, source, length in sorted(files.values()):
        if relative in BASE:
            file_id = BASE[relative]
        else:
            parts = relative.split("/")
            for i, part in enumerate(parts[:-1], 1):
                key = "/".join(parts[:i])
                if key not in locations:
                    parent = "/".join(parts[:i - 1])
                    locations[key] = et.SubElement(locations[parent], "Directory", {
                        "Id": identifier("D", key), "Name": part,
                    })
            directory = locations["/".join(parts[:-1])]
            component_id = identifier("C", relative)
            cmp = et.SubElement(directory, "Component", {
                "Id": component_id,
                "Guid": "{" + str(uuid.uuid5(NAMESPACE, relative.casefold())).upper() + "}",
                "Bitness": "always64",
            })
            file_id = identifier("F", relative)
            et.SubElement(cmp, "File", {
                "Id": file_id, "Source": "$(var.PayloadDir)\\" + relative.replace("/", "\\"),
            })
            et.SubElement(cmp, "RegistryValue", {
                "Root": "HKCU", "Key": "Software\\Snipit\\WindowsInstaller\\Payload",
                "Name": component_id, "Type": "integer", "Value": "1", "KeyPath": "yes",
            })
            et.SubElement(group, "ComponentRef", {"Id": component_id})
        with source.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        items.append({"path": relative, "file_id": file_id, "bytes": length, "sha256": digest})

    if not fixture:
        et.indent(wix)
        with output.open("xb") as stream:
            et.ElementTree(wix).write(stream, encoding="utf-8", xml_declaration=True)
    with inventory.open("x", encoding="utf-8") as stream:
        json.dump({"structure_fixture": fixture, "files": items}, stream, indent=2)
        stream.write("\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--payload", type=Path, required=True)
    parser.add_argument("--fragment", type=Path, required=True)
    parser.add_argument("--inventory", type=Path, required=True)
    parser.add_argument("--fixture", action="store_true")
    args = parser.parse_args()
    generate(args.payload, args.fragment, args.inventory, args.fixture)
