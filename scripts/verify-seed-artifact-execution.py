"""Verify source-stamped execution receipts on fresh PostgreSQL and retained storage."""
import hashlib
import json
import os
from pathlib import Path
import secrets
import subprocess
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]


def main():
    source = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT, text=True).strip():
        raise RuntimeError("Use the committed qualification checkout")
    inventory = hashlib.sha256((ROOT / "fixtures/seed-discovery/v1.lock.json").read_bytes()).hexdigest()
    image = "coinline-seed-artifact-source:" + source[:12]
    image_id = subprocess.check_output(["docker", "image", "inspect", image, "--format", "{{.Id}}"], text=True).strip()
    project = "coinline-source-execution-" + uuid.uuid4().hex[:12]
    network, database, state, inputs = (project + suffix for suffix in ("-network", "-postgres", "-state", "-inputs"))
    environment = dict(os.environ)
    environment.update(POSTGRES_PASSWORD=secrets.token_urlsafe(32), POSTGRES_USER="coinline", POSTGRES_DB="coinline", COINLINE_OPERATOR_TOKEN_KEY=secrets.token_urlsafe(48),
                       COINLINE_API_KEYS=secrets.token_urlsafe(40), COINLINE_NCC_LISTEN="0",
                       ASPNETCORE_ENVIRONMENT="Production", ASPNETCORE_URLS="http://0.0.0.0:5006",
                       Platform__Seed__EnableDemoData="true", SipModem__Enabled="false", Logging__LogLevel__Default="Warning")
    environment["COINLINE_SEED_API_KEY"] = environment["COINLINE_API_KEYS"]
    environment["ConnectionStrings__Default"] = "Host=postgres;Port=5432;Database=coinline;Username=coinline;Password=" + environment["POSTGRES_PASSWORD"]
    names = []

    def run(command, **kwargs):
        return subprocess.run(command, cwd=ROOT, env=environment, check=True, **kwargs)

    def container(name, selected_image, arguments, mounts=(), detached=False, variables=(), alias=None, refusal=None):
        command = ["docker", "run", "--name", name, "--label", "coinline.qualification=source-execution", "--network", network]
        if detached:
            command.append("-d")
        if alias:
            command += ["--network-alias", alias]
        for value in mounts:
            command += ["--mount", value]
        for key in variables:
            command += ["--env", key]
        names.append(name)
        result = subprocess.run(command + [selected_image] + arguments, cwd=ROOT, env=environment, capture_output=True, text=True)
        if refusal is not None:
            if result.returncode == 0 or refusal not in result.stdout + result.stderr:
                raise RuntimeError("The actual apply source-mismatch control did not refuse for its expected reason")
        else:
            result.check_returncode()
        return result

    run(["docker", "network", "create", network], stdout=subprocess.DEVNULL)
    common_env = ["COINLINE_OPERATOR_TOKEN_KEY", "COINLINE_API_KEYS", "COINLINE_NCC_LISTEN", "ASPNETCORE_ENVIRONMENT",
                  "ASPNETCORE_URLS", "Platform__Seed__EnableDemoData", "SipModem__Enabled", "Logging__LogLevel__Default", "ConnectionStrings__Default"]
    mounts = ["type=volume,src=" + state + ",dst=/var/coinline/payloads", "type=volume,src=" + inputs + ",dst=/prepared,readonly"]
    required = ["--seed-require-verified-source", "true", "--seed-expected-source-commit", source,
                "--seed-expected-inventory-sha256", inventory]
    apply = ["--seed-command", "apply", "--seed-directory", "/prepared/input", "--seed-receipts", "/var/coinline/payloads/seed/receipts"] + required

    def receipt(label):
        program = """import hashlib,json,pathlib,stat
r=pathlib.Path('/state/seed/receipts'); report=json.loads((r/'seed-report.json').read_text())
assert stat.S_IMODE(r.stat().st_mode)==0o700
assert stat.S_IMODE((r/'login.json').stat().st_mode)==0o600
for item in report['executionReceipts']:
 p=r/'executions'/(item['runId']+'.json'); assert json.loads(p.read_text())==item
 assert stat.S_IMODE(p.stat().st_mode)==0o600
print(json.dumps(report))
"""
        output = container(project + "-read-" + label, "python:3.12-slim", ["python", "-c", program],
                           mounts=["type=volume,src=" + state + ",dst=/state,readonly"])
        return json.loads(output.stdout)

    try:
        container(project + "-prepare", "python:3.12-slim", ["python", "/repo/scripts/prepare-complete-seed.py", "--output", "/prepared/input", "--owner-uid", "10001", "--owner-gid", "10001"],
                  mounts=["type=bind,src=" + str(ROOT) + ",dst=/repo,readonly", "type=volume,src=" + inputs + ",dst=/prepared"])
        container(database, "postgres:16-alpine", [], detached=True, alias="postgres",
                  variables=["POSTGRES_PASSWORD", "POSTGRES_USER", "POSTGRES_DB"], mounts=["type=volume,src=" + project + "-database,dst=/var/lib/postgresql/data"])
        # The role/database are created by the normal PostgreSQL entry point.
        deadline = time.monotonic() + 45
        while subprocess.run(["docker", "exec", database, "pg_isready", "-h", "127.0.0.1", "-U", "coinline", "-d", "coinline"], capture_output=True).returncode:
            if time.monotonic() >= deadline:
                raise RuntimeError("The fresh PostgreSQL service did not become ready")
            time.sleep(0.5)
        container(project + "-apply", image, apply, mounts, variables=common_env)
        initial = receipt("apply")
        executions = initial["executionReceipts"]
        if len(executions) != 1 or executions[0]["entryPoint"] != "console-apply":
            raise RuntimeError("Fresh apply did not persist its actual execution receipt")
        container(project + "-repeat", image, apply, mounts, variables=common_env)
        repeated = receipt("repeat")
        if initial["mappings"] != repeated["mappings"] or initial["payloads"] != repeated["payloads"] or repeated["drift"]:
            raise RuntimeError("Repeat changed the operational graph or payloads")
        if len(repeated["executionReceipts"]) != 2 or {row["entryPoint"] for row in repeated["executionReceipts"]} != {"console-apply", "console-repeat"}:
            raise RuntimeError("Repeat did not preserve the apply receipt and append its own")
        if executions[0] not in repeated["executionReceipts"]:
            raise RuntimeError("The original execution receipt changed")
        for row in repeated["executionReceipts"]:
            if row["sourceCommit"] != source or row["sourceInventorySha256"] != inventory or row["graphIdentityVersion"] != 2:
                raise RuntimeError("A stored receipt differs from the assembled source and inventory")
        bad_apply = list(apply)
        bad_apply[bad_apply.index("--seed-expected-source-commit") + 1] = ("0" if source[0] != "0" else "1") + source[1:]
        container(project + "-refused-apply", image, bad_apply, mounts, variables=common_env,
                  refusal="differs from the expected release source")
        if receipt("refused") != repeated:
            raise RuntimeError("A refused apply changed the retained report or execution receipts")
        container(project + "-api", image, required, mounts, detached=True, variables=common_env, alias="api")
        environment["COINLINE_SEED_API_URL"] = "http://api:5006"
        container(project + "-login", "python:3.12-slim", ["python", "/verify/verify-seed-contract.py"],
                  mounts=["type=volume,src=" + state + ",dst=/var/coinline/payloads", "type=bind,src=" + str(ROOT / "scripts") + ",dst=/verify,readonly"],
                  variables=["COINLINE_SEED_API_KEY", "COINLINE_SEED_API_URL"])
        container(project + "-startup-report", image,
                  ["--seed-command", "report", "--seed-directory", "/prepared/input", "--seed-receipts", "/var/coinline/payloads/seed/receipts"] + required,
                  mounts, variables=common_env)
        ordinary = receipt("startup")
        startup = [row for row in ordinary["executionReceipts"] if row["entryPoint"] == "api-startup"]
        if len(startup) != 1 or startup[0]["schemaVersion"] != 3 or startup[0]["sourceCommit"] != source or startup[0]["sourceInventorySha256"] != inventory:
            raise RuntimeError("Ordinary API startup did not persist the checked source identity")
        if startup[0]["credentialEffects"] != {"createdAccounts": 0, "changedCredentials": 0, "invalidatedSessionGenerations": 0,
                                               "disabledAccounts": 0, "noCredentialRotation": True}:
            raise RuntimeError("Ordinary API startup changed the declared interactive credential")
        if len(ordinary["executionReceipts"]) != 3 or any(row not in ordinary["executionReceipts"] for row in repeated["executionReceipts"]):
            raise RuntimeError("Startup did not retain both original console receipts")
        if ordinary["mappings"] != repeated["mappings"] or ordinary["payloads"] != repeated["payloads"] or ordinary["drift"]:
            raise RuntimeError("Ordinary startup changed the owned graph or payloads")
        print(json.dumps({"sourceCommit": source, "inventorySha256": inventory, "imageId": image_id,
                          "freshCompleteRecipe": "passed", "applyAndRepeatReceipts": "source-matched-and-preserved",
                          "conflictingApplyRefusedWithoutReceiptChange": True,
                          "ordinaryApiStartupReceipt": "source-matched-no-credential-rotation",
                          "ownedRows": len(repeated["mappings"]), "payloads": len(repeated["payloads"]), "drift": len(repeated["drift"]),
                          "detachedLogin": "passed", "coverage": "partial-producer-observations", "retainedProject": project}))
    finally:
        for name in names:
            running = subprocess.run(["docker", "inspect", name, "--format", "{{.State.Running}}"], capture_output=True, text=True)
            if running.returncode == 0 and running.stdout.strip() == "true":
                run(["docker", "stop", name], stdout=subprocess.DEVNULL)


if __name__ == "__main__":
    main()
