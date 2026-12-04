"""Exercise the assembled source guard in isolated containers without a database."""
import hashlib
import json
import os
from pathlib import Path
import secrets
import subprocess

ROOT = Path(__file__).resolve().parents[1]


def run(command, **kwargs):
    return subprocess.run(command, cwd=ROOT, check=True, **kwargs)


def main():
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT, text=True).strip():
        raise RuntimeError("Use the committed clean qualification checkout")
    inventory = hashlib.sha256((ROOT / "fixtures/seed-discovery/v1.lock.json").read_bytes()).hexdigest()
    identified = "coinline-seed-artifact-source:" + commit[:12]
    unidentified = identified + "-unidentified"
    run(["docker", "build", "-f", "docker/Dockerfile.api", "--build-arg", "COINLINE_SOURCE_COMMIT=" + commit,
         "-t", identified, "."])
    run(["docker", "build", "-f", "docker/Dockerfile.api", "--build-arg", "COINLINE_SOURCE_COMMIT=",
         "-t", unidentified, "."])
    environment = dict(os.environ)
    environment.update(COINLINE_OPERATOR_TOKEN_KEY=secrets.token_urlsafe(48),
                       COINLINE_API_KEYS=secrets.token_urlsafe(40), COINLINE_NCC_LISTEN="0")

    def execute(image, expected_commit, expected_inventory):
        command = ["docker", "run", "--network", "none", "--env", "COINLINE_OPERATOR_TOKEN_KEY",
                   "--env", "COINLINE_API_KEYS", "--env", "COINLINE_NCC_LISTEN", image,
                   "--seed-command", "verify-source"]
        if expected_commit is not None:
            command += ["--seed-expected-source-commit", expected_commit]
        if expected_inventory is not None:
            command += ["--seed-expected-inventory-sha256", expected_inventory]
        return subprocess.run(command, cwd=ROOT, env=environment, text=True, capture_output=True)

    accepted = execute(identified, commit, inventory)
    if accepted.returncode != 0:
        raise RuntimeError("The identified container refused its exact release tuple")
    result = json.loads(accepted.stdout)
    if result != {"sourceCommit": commit, "sourceInventorySha256": inventory, "verification": "matched-release-inputs"}:
        raise RuntimeError("The actual container returned another artifact identity")
    wrong_commit = ("0" if commit[0] != "0" else "1") + commit[1:]
    wrong_inventory = ("0" if inventory[0] != "0" else "1") + inventory[1:]
    cases = [
        ("missing-build-source", unidentified, commit, inventory, "Verified seed execution requires"),
        ("conflicting-source", identified, wrong_commit, inventory, "differs from the expected release source"),
        ("conflicting-inventory", identified, commit, wrong_inventory, "differs from the expected release inventory"),
        ("missing-expected-source", identified, None, inventory, "Verified seed execution requires"),
        ("missing-expected-inventory", identified, commit, None, "Verified seed execution requires"),
    ]
    refused = []
    for name, image, expected_commit, expected_inventory, reason in cases:
        response = execute(image, expected_commit, expected_inventory)
        if response.returncode == 0 or reason not in response.stdout + response.stderr:
            raise RuntimeError(f"The actual source policy control {name} did not refuse for its expected reason")
        refused.append(name)
    image_id = subprocess.check_output(["docker", "image", "inspect", identified, "--format", "{{.Id}}"], cwd=ROOT, text=True).strip()
    print(json.dumps({"sourceCommit": commit, "inventorySha256": inventory, "imageId": image_id,
                      "actualContainerIdentity": "matched", "refusedControls": refused,
                      "network": "none", "databaseConfigured": False}))


if __name__ == "__main__":
    main()
