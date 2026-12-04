"""Select the pinned adapter modules from an identified portable archive."""
import argparse
import hashlib
import json
import subprocess
import tarfile
from pathlib import Path

SOURCE_HEAD = "b2939f033247654a8817f8ad5257701ad408e69b"
ARCHIVE_SHA256 = "c77b588cce411df889231331aa8e46a6d9f84361991ae302fb467c852b8b1fa9"
ARCHIVE_BYTES = 18783206
MODULES = (
    "modem_bridge.py", "modem_minimodem.py", "modem_protocol.py", "modem_serial.py",
    "modem_sip.py", "modem_environment.py", "serial_ports.py",
)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.archive.stat().st_size != ARCHIVE_BYTES:
        raise RuntimeError("Portable archive length differs from the pinned input")
    with args.archive.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    if digest != ARCHIVE_SHA256:
        raise RuntimeError("Portable archive digest differs from the pinned input")
    head = subprocess.check_output(["git", "-C", str(args.source), "rev-parse", "HEAD"]).decode().strip()
    if head != SOURCE_HEAD:
        raise RuntimeError("Adapter source checkout differs from the pinned input")
    selected = {}
    with tarfile.open(args.archive, "r:gz") as archive:
        for name in MODULES:
            path = "CoinLine Emulator/app/" + name
            matches = [member for member in archive.getmembers() if member.name == path]
            if len(matches) != 1 or not matches[0].isfile() or not 0 < matches[0].size <= 65536:
                raise RuntimeError("Missing, duplicate or unsupported packaged adapter member: " + name)
            with archive.extractfile(matches[0]) as stream:
                data = stream.read(65537)
            source = subprocess.check_output(["git", "-C", str(args.source), "show", SOURCE_HEAD + ":tools/modem-bridge/" + name])
            if data != source:
                raise RuntimeError("Packaged adapter differs from its pinned source: " + name)
            selected[name] = data
    args.output.mkdir(parents=True, exist_ok=False)
    evidence = []
    for name, data in selected.items():
        with (args.output / name).open("xb") as stream:
            stream.write(data)
        evidence.append({"name": name, "length": len(data), "sha256": hashlib.sha256(data).hexdigest()})
    report = {"sourceHead": SOURCE_HEAD, "archiveSha256": digest, "archiveLength": ARCHIVE_BYTES,
              "packageRun": 47430520453, "artifactId": 15894355077, "modules": evidence,
              "role": "Only these seven packaged Python modules are selected; native application and launcher are not executed."}
    (args.output / "package-origin.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report))


if __name__ == "__main__":
    main()
