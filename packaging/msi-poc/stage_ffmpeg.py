"""Stage only the files shipped by the existing pinned Snipit FFmpeg overlay."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import stat
import zipfile

PIN = Path(__file__).resolve().parents[2] / "tools" / "ffmpeg.json"
REPARSE = 0x400
OVERLAY_LIMIT = 512 * 1024 * 1024


def stage(bundle, payload):
    with PIN.open(encoding="utf-8") as stream:
        pin = json.load(stream)
    digest = pin["sha256"].lower()
    if bundle.name != pin["name"] or not re.fullmatch(r"[0-9a-f]{64}", digest):
        raise ValueError("The archive name or repository hash pin is not valid.")
    if bundle.lstat().st_file_attributes & REPARSE:
        raise ValueError("The archive must not be a link.")
    if not payload.is_absolute():
        raise ValueError("Use the absolute path of a separate publish folder.")
    meta = payload.lstat()
    if not stat.S_ISDIR(meta.st_mode) or meta.st_file_attributes & REPARSE:
        raise ValueError("The publish folder must be a regular directory.")
    if not (payload / "Snipit.exe").is_file():
        raise ValueError("The publish folder does not contain the Snipit runtime.")
    output = payload / "ffmpeg"
    if output.exists() or output.is_symlink():
        raise ValueError("The FFmpeg overlay destination must not exist.")

    # Verify the exact source before reading any archive metadata. Keep the
    # same file handle when opening the ZIP, not a second pathname lookup.
    with bundle.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != digest:
            raise ValueError("The archive does not match the approved SHA-256.")
        stream.seek(0)
        with zipfile.ZipFile(stream) as archive:
            chosen = {}
            for member in archive.infolist():
                parts = PurePosixPath(member.filename).parts
                if len(parts) < 2 or parts[0] != bundle.stem:
                    continue
                name = parts[-1]
                allow = parts[1:] == ("LICENSE.txt",) or (
                    len(parts) == 3 and parts[1] == "bin"
                    and (name == "ffmpeg.exe" or re.fullmatch(r"[a-zA-Z0-9._-]+\.dll", name))
                )
                if not allow:
                    continue
                if (not re.fullmatch(r"[a-zA-Z0-9._-]+", name) or name.casefold() in chosen
                        or member.is_dir() or stat.S_ISLNK(member.external_attr >> 16)
                        or member.external_attr & REPARSE or member.flag_bits & 1):
                    raise ValueError(f"Ambiguous or unsafe FFmpeg archive entry: {name}")
                chosen[name.casefold()] = (name, member)
            if not {"ffmpeg.exe", "license.txt"} <= chosen.keys() or not any(
                key.endswith(".dll") for key in chosen
            ):
                raise ValueError("Expected FFmpeg binary, shared libraries, and license are missing.")
            if len(chosen) > 40 or sum(member.file_size for _, member in chosen.values()) > OVERLAY_LIMIT:
                raise ValueError("The FFmpeg overlay exceeds the staging bounds.")
            # No archive member controls a directory or an absolute path.
            output.mkdir()
            files = []
            for name, member in sorted(chosen.values()):
                file_hash = hashlib.sha256()
                length = 0
                target = output / name
                with archive.open(member) as incoming, target.open("xb") as outgoing:
                    for chunk in iter(lambda: incoming.read(1024 * 1024), b""):
                        outgoing.write(chunk)
                        file_hash.update(chunk)
                        length += len(chunk)
                if length != member.file_size:
                    raise ValueError(f"Incomplete archive member: {name}")
                files.append({"path": "ffmpeg/" + name, "bytes": length, "sha256": file_hash.hexdigest()})
    return {"archive": pin["name"], "archive_sha256": digest, "license": pin["license"], "files": files}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bundle", type=Path, required=True)
    parser.add_argument("--payload", type=Path, required=True)
    parser.add_argument("--receipt", type=Path, required=True)
    args = parser.parse_args()
    if args.receipt.exists():
        parser.error("Use a new receipt file.")
    result = stage(args.bundle, args.payload)
    with args.receipt.open("x", encoding="utf-8") as stream:
        json.dump(result, stream, indent=2)
        stream.write("\n")
