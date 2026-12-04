"""Exercise the real discovery CLI against a temporary same-entity seed branch."""
import json
import subprocess
from pathlib import Path


def main():
    root = Path(__file__).resolve().parents[1]
    target = root / "backend/src/HostPlatform.Infrastructure/Persistence/SeedData.cs"
    original = target.read_bytes()
    # A syntax-only mutation of the real producer, restored even when a check fails.
    # No database, runtime seed command, or edited application is executed here.
    marker = b"        var hadCustomers = await db.Customers.AnyAsync(ct);"
    addition = b"        if (enableDemoData && db.Customers.Any()) db.Customers.Add(new Customer());\n"
    if original.count(marker) != 1:
        raise RuntimeError("The real seed mutation location needs review.")
    command = [
        "dotnet", "run", "--project", "backend/tools/HostPlatform.Tools.SeedDiscovery",
        "-c", "Release", "--no-build", "--", "verify", ".",
        "fixtures/seed-discovery/v1.lock.json",
    ]

    def verify():
        return subprocess.run(command, cwd=root, capture_output=True, text=True, check=False)

    clean = verify()
    if clean.returncode != 0:
        raise RuntimeError("Clean discovery check must pass before the negative control.")
    try:
        target.write_bytes(original.replace(marker, addition + marker, 1))
        mutated = verify()
        if mutated.returncode != 1:
            raise RuntimeError("The same-entity producer mutation did not fail discovery.")
        report = json.loads(mutated.stdout)
        changes = report["changes"]
        if not any(
            change["path"] == target.relative_to(root).as_posix()
            and change["status"] == "changed"
            and any(method.startswith("HostPlatform.Infrastructure.Persistence.SeedData.EnsureSeedAsync(") for method in change["methods"])
            for change in changes
        ):
            raise RuntimeError("Discovery failed without identifying the changed existing producer.")
        if report["sourceFiles"] != json.loads(clean.stdout)["sourceFiles"]:
            raise RuntimeError("The negative control must not depend on adding a new source file.")
        print(json.dumps({"negativeControlRejected": True, "changes": changes}, indent=2))
    finally:
        target.write_bytes(original)
    if verify().returncode != 0 or target.read_bytes() != original:
        raise RuntimeError("The exact original source did not verify after restoration.")
    print("Restored source verified; no database or application seed was run.")


if __name__ == "__main__":
    main()
