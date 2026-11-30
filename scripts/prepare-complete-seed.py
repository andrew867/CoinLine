"""Prepare an exact, private complete-starter input with no host SDK or database access."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import zipfile
import seed_bundle


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def checked_relative(value):
    if not isinstance(value, str) or "\\" in value or ":" in value:
        raise ValueError("Invalid input file path.")
    if any(part in ("", ".", "..") for part in value.split("/")) or value.startswith("/"):
        raise ValueError("Invalid input file path.")
    return value


def linked(path):
    return path.is_symlink() or (hasattr(path, "is_junction") and path.is_junction())


def files_in(root):
    if not root.is_dir() or linked(root):
        raise ValueError("An input directory is missing or linked.")
    output = {}
    for path in sorted(root.rglob("*")):
        if linked(path):
            raise ValueError("Linked input files and directories are not supported.")
        if path.is_file():
            relative = checked_relative(path.relative_to(root).as_posix())
            if path.stat().st_size > 16 * 1024 * 1024:
                raise ValueError("An input file exceeds the supported size.")
            output[relative] = path
    if len({name.casefold() for name in output}) != len(output):
        raise ValueError("Input paths collide on a case-insensitive filesystem.")
    return output


def check_records(root, schema, count):
    paths = files_in(root)
    if "manifest.json" not in paths:
        raise ValueError("An input manifest is missing.")
    manifest = json.loads(paths["manifest.json"].read_text(encoding="utf-8-sig"))
    if not isinstance(manifest, dict) or not isinstance(manifest.get("entries"), list) or any(
        not isinstance(row, dict) for row in manifest["entries"]
    ):
        raise ValueError("An input manifest has invalid entries.")
    entries = [row for row in manifest["entries"] if str(row.get("file", "")).endswith(".bin")]
    if manifest.get("schema_version") != schema or len(entries) != count:
        raise ValueError("An input tranche is incomplete or has an unsupported schema.")
    seen = set()
    for row in entries:
        name = checked_relative(row["file"])
        if name in seen or name not in paths:
            raise ValueError("A declared record is duplicate or missing.")
        seen.add(name)
        raw = paths[name].read_bytes()
        number = row.get("message_type")
        if type(number) is not int or not 0 <= number <= 255 or not raw or raw[0] != number:
            raise ValueError("An input record has the wrong message type.")
        expected = row.get("sha256", "")
        if not isinstance(expected, str) or not re.fullmatch(r"[a-fA-F0-9]{64}", expected) or digest(raw) != expected.lower():
            raise ValueError("An input record digest is incorrect.")
        if len(raw) != row.get("record_length") or row.get("payload_length", len(raw) - 1) != len(raw) - 1:
            raise ValueError("An input record length is incorrect.")
    return paths


def prepare(repository, demo_bundle, destination):
    sources = {}
    groups = [
        ("demo-bundle", demo_bundle, 1, 70),
        ("gpm103-lab", repository / "fixtures/tables/gpm103-lab", 1, 5),
        ("card-carrier-templates", repository / "fixtures/tables/card-carrier-inactive", 2, 6),
        ("gpm103-lab-packed-v2", repository / "fixtures/tables/gpm103-lab-packed-v2", 2, 6),
    ]
    for group, root, schema, count in groups:
        for name, path in check_records(root, schema, count).items():
            sources[group + "/" + name] = path
    sources["manifest.json"] = repository / "fixtures/seeds/complete-starters-v1/manifest.json"
    # Preserve every auxiliary asset and reference file, not just the 70 record entries.
    inventory = [{"file": name, "length": path.stat().st_size, "sha256": digest(path.read_bytes())}
                 for name, path in sorted(sources.items())]
    if sum(row["length"] for row in inventory) > 32 * 1024 * 1024:
        raise ValueError("The complete input exceeds the supported size.")
    expected = {"schemaVersion": 1, "recipeId": "coinline-complete-starters-v1", "files": inventory}
    encoded = (json.dumps(expected, sort_keys=True, indent=2) + "\n").encode()
    marker = "seed-input.inventory.json"
    if destination.exists():
        existing = files_in(destination)
        if set(existing) != set(sources) | {marker} or existing[marker].read_bytes() != encoded:
            raise ValueError("The destination is different or incomplete; existing files were preserved.")
        for row in inventory:
            raw = existing[row["file"]].read_bytes()
            if len(raw) != row["length"] or digest(raw) != row["sha256"]:
                raise ValueError("The destination has drift; existing files were preserved.")
    else:
        destination.mkdir(parents=True, mode=0o700)
        for row in inventory:
            target = destination / row["file"]
            target.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
            with target.open("xb") as stream:
                with sources[row["file"]].open("rb") as source:
                    shutil.copyfileobj(source, stream)
            if digest(target.read_bytes()) != row["sha256"]:
                raise ValueError("An input changed while copying; the partial destination was preserved.")
        with (destination / marker).open("xb") as stream:
            stream.write(encoded)
    return {"schemaVersion": 1, "recipeId": expected["recipeId"], "files": len(inventory),
            "inventorySha256": digest(encoded), "result": "verified"}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--demo-bundle", type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--owner-uid", type=int)
    parser.add_argument("--owner-gid", type=int)
    args = parser.parse_args()
    os.umask(0o077)
    try:
        repository = Path(__file__).resolve().parents[1]
        destination = args.output.absolute()
        if args.owner_uid is not None or args.owner_gid is not None:
            if os.name != "posix" or args.owner_uid is None or args.owner_gid is None or args.owner_uid < 1 or args.owner_gid < 1:
                raise ValueError("Choose both non-root POSIX input owners.")
        demo = args.demo_bundle.absolute() if args.demo_bundle else seed_bundle.bundled_demo(repository,
            destination.with_name(destination.name + ".expanded-input"), destination.with_name(destination.name + ".archive-pending-files"))
        result = prepare(repository, demo, destination)
        if args.owner_uid is not None:
            for path in [destination, *destination.rglob("*")]:
                if linked(path): raise ValueError("Linked input paths cannot change ownership.")
                os.chown(path,args.owner_uid,args.owner_gid)
    except (ValueError, KeyError, OSError, json.JSONDecodeError, zipfile.BadZipFile):
        parser.exit(1, "Complete seed input refused; check manifests, digests and the new destination. No existing files were replaced.\n")
    print(json.dumps(result, sort_keys=True))


if __name__ == "__main__":
    main()
