"""Verify and unpack the complete bundled configuration input without database access."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import stat
import uuid
import zipfile


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def checked_relative(value):
    if not isinstance(value, str) or "\\" in value or ":" in value or any(
        part in ("", ".", "..") for part in value.split("/")
    ):
        raise ValueError("Invalid bundle file path.")
    return value


def linked(path):
    return path.is_symlink() or (hasattr(path, "is_junction") and path.is_junction())


def files_in(root):
    if not root.is_dir() or linked(root):
        raise ValueError("The bundle directory is missing or linked.")
    output = {}
    for path in sorted(root.rglob("*")):
        if linked(path):
            raise ValueError("Linked bundle files are not supported.")
        if path.is_file():
            relative = checked_relative(path.relative_to(root).as_posix())
            if path.stat().st_size > 16 * 1024 * 1024:
                raise ValueError("A bundle file exceeds the supported size.")
            output[relative] = path
    if len({name.casefold() for name in output}) != len(output):
        raise ValueError("Bundle paths collide on a case-insensitive filesystem.")
    return output


def write_once(path, raw, scratch):
    if path.exists():
        if path.read_bytes() != raw:
            raise ValueError("An input file has drift; existing data was preserved.")
        return
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    scratch.mkdir(parents=True, exist_ok=True, mode=0o700)
    if linked(scratch):
        raise ValueError("Input staging cannot be linked.")
    staged = scratch / (uuid.uuid4().hex + ".pending")
    with staged.open("xb") as stream:
        stream.write(raw)
        stream.flush()
        os.fsync(stream.fileno())
    # Linking is atomic and refuses replacement, including competing retries.
    # Keep staging data outside the accepted input for interrupted-run diagnosis.
    try:
        os.link(staged, path)
    except FileExistsError:
        if path.read_bytes() != raw:
            raise ValueError("A competing input write differed; existing data was preserved.") from None


def bundled_demo(repository, cache, staging_directory=None):
    directory = repository / "fixtures/seeds/bundles"
    descriptor = json.loads((directory / "expanded-demo-v2.json").read_text(encoding="utf-8"))
    if descriptor.get("schemaVersion") != 1 or descriptor.get("bundleId") != "coinline-demo-tables-v2-public.1":
        raise ValueError("Unsupported bundled input descriptor.")
    name = checked_relative(descriptor["file"])
    if "/" in name:
        raise ValueError("The archive must be in its declared directory.")
    raw = (directory / name).read_bytes()
    if len(raw) != descriptor["length"] or digest(raw) != descriptor["sha256"]:
        raise ValueError("The bundled archive digest is incorrect.")
    with zipfile.ZipFile(directory / name) as archive:
        members = archive.infolist()
        names = [checked_relative(member.filename) for member in members]
        if len(members) > 1000 or len(set(name.casefold() for name in names)) != len(names) or any(
            member.is_dir() or member.file_size > 16 * 1024 * 1024 or stat.S_ISLNK(member.external_attr >> 16)
            for member in members
        ) or sum(member.file_size for member in members) > 32 * 1024 * 1024:
            raise ValueError("The archive has unsupported entries.")
        scratch = staging_directory if staging_directory is not None else cache.parent.with_name(cache.parent.name + ".pending-files")
        if cache.exists():
            existing = files_in(cache)
            if not set(existing).issubset(names) or any(path.read_bytes() != archive.read(name) for name, path in existing.items()):
                raise ValueError("The expanded bundle has drift; existing files were preserved.")
        else:
            cache.mkdir(parents=True, mode=0o700)
        for member in members:
            write_once(cache / member.filename, archive.read(member), scratch)
    manifest_name = checked_relative(descriptor["contentManifest"])
    if manifest_name != "delivery-manifest.json":
        raise ValueError("Unsupported delivery manifest path.")
    delivery = json.loads((cache / manifest_name).read_text(encoding="utf-8"))
    paths = files_in(cache)
    declared = delivery.get("files", [])
    if delivery.get("schemaVersion") != 1 or delivery.get("recordCount") != 70 or len(declared) != len(paths) - 1 or set(paths) != {row["file"] for row in declared} | {manifest_name}:
        raise ValueError("The delivery inventory is inconsistent.")
    for row in declared:
        actual = paths[checked_relative(row["file"])].read_bytes()
        if len(actual) != row["length"] or digest(actual) != row["sha256"]:
            raise ValueError("A delivered file digest is incorrect.")
    return cache


def prepare(repository, destination, owner_uid=None, owner_gid=None):
    if owner_uid is not None or owner_gid is not None:
        if os.name != "posix" or owner_uid is None or owner_gid is None or owner_uid < 1 or owner_gid < 1:
            raise ValueError("Choose both non-root POSIX input owners.")
    if destination.exists() and (linked(destination) or set(path.name for path in destination.iterdir()) - {"manifest.json", "demo-bundle"}):
        raise ValueError("The input destination contains unrelated data.")
    expanded = bundled_demo(repository, destination / "demo-bundle")
    manifest = json.loads((repository / "fixtures/seeds/coinline-v1/manifest.json").read_text(encoding="utf-8"))
    manifest["demoBundleDirectory"] = "demo-bundle"
    encoded = (json.dumps(manifest, sort_keys=True, indent=2) + "\n").encode()
    write_once(destination / "manifest.json", encoded, destination.with_name(destination.name + ".pending-files"))
    if owner_uid is not None or owner_gid is not None:
        for path in [destination, *destination.rglob("*")]:
            if linked(path):
                raise ValueError("Linked input paths cannot change ownership.")
            os.chown(path, owner_uid, owner_gid)
    return {"schemaVersion": 1, "bundleId": "coinline-demo-tables-v2-public.1", "files": len(files_in(expanded)),
            "recordCount": 70, "result": "verified"}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--owner-uid", type=int)
    parser.add_argument("--owner-gid", type=int)
    args = parser.parse_args()
    os.umask(0o077)
    try:
        result = prepare(Path(__file__).resolve().parents[1], args.output.absolute(), args.owner_uid, args.owner_gid)
    except (ValueError, KeyError, OSError, json.JSONDecodeError, zipfile.BadZipFile):
        parser.exit(1, "Bundle input refused; verify the descriptor, archive and new destination. Existing data was preserved.\n")
    print(json.dumps(result, sort_keys=True))


if __name__ == "__main__":
    main()
