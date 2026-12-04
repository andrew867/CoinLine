"""Remove a real observation emitter, review its lock, and require runtime refusal."""
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import secrets
import selectors
import signal
import subprocess
import tempfile
import time
import uuid


ROOT = Path(__file__).resolve().parents[1]


def main():
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT, text=True).strip():
        raise RuntimeError("Use a clean committed qualification checkout")
    identity = uuid.uuid4().hex[:12]
    temporary = Path(os.environ.get("RUNNER_TEMP", tempfile.gettempdir()))
    output = temporary / "coinline-seed-event-removal" / identity
    output.mkdir(parents=True)
    workspace = temporary / ("coinline-seed-event-removal-source-" + identity)
    project = "coinline-event-removal-" + identity
    names = []
    body_deadline = time.monotonic() + 780
    total_deadline = body_deadline + 120
    console_bytes = 0
    commands = []
    result = {"schemaVersion": 1, "producerId": "DlogMessageTypes", "complete": False}
    env = dict(os.environ)
    env.update(POSTGRES_PASSWORD=secrets.token_urlsafe(32), POSTGRES_USER="coinline", POSTGRES_DB="coinline",
               COINLINE_OPERATOR_TOKEN_KEY=secrets.token_urlsafe(48), COINLINE_API_KEYS=secrets.token_urlsafe(40),
               COINLINE_NCC_LISTEN="0", ASPNETCORE_ENVIRONMENT="Production", SipModem__Enabled="false",
               Logging__LogLevel__Default="Warning", Platform__Seed__EnableDemoData="true")
    env["ConnectionStrings__Default"] = "Host=postgres;Database=coinline;Username=coinline;Password=" + env["POSTGRES_PASSWORD"]

    def run(command, label, timeout=120, check=True, cwd=ROOT, cleanup=False):
        nonlocal console_bytes
        deadline = min(total_deadline if cleanup else body_deadline, time.monotonic() + timeout)
        if time.monotonic() >= deadline:
            raise RuntimeError("The event-removal control reached its fixed deadline")
        path = output / (label + ".log")
        process = subprocess.Popen(command, cwd=cwd, env=env, stdout=subprocess.PIPE,
                                   stderr=subprocess.PIPE, start_new_session=True)
        chunks = []
        try:
            with path.open("xb") as stream, selectors.DefaultSelector() as selector:
                selector.register(process.stdout, selectors.EVENT_READ, True)
                selector.register(process.stderr, selectors.EVENT_READ, False)
                while selector.get_map():
                    if time.monotonic() >= deadline:
                        raise RuntimeError("A bounded event-removal command exceeded its deadline")
                    for key, _ in selector.select(0.2):
                        data = os.read(key.fd, 65536)
                        if not data:
                            selector.unregister(key.fileobj)
                            continue
                        console_bytes += len(data)
                        if console_bytes > (2 * 1024 * 1024 if cleanup else 1792 * 1024):
                            raise RuntimeError("The event-removal control exceeded its aggregate 2 MiB console cap")
                        stream.write(data)
                        if key.data:
                            chunks.append(data)
                code = process.wait(timeout=max(0.1, deadline - time.monotonic()))
        finally:
            if process.poll() is None:
                os.killpg(process.pid, signal.SIGTERM)
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    os.killpg(process.pid, signal.SIGKILL)
                    process.wait(timeout=5)
            process.stdout.close()
            process.stderr.close()
        raw = b"".join(chunks)
        combined = path.read_bytes()
        commands.append({"label": label, "exitCode": code, "bytes": len(combined), "sha256": hashlib.sha256(combined).hexdigest(),
                         "stdoutBytes": len(raw), "stdoutSha256": hashlib.sha256(raw).hexdigest()})
        if check and code != 0:
            raise RuntimeError("The event-removal command failed: " + label)
        return code, raw

    try:
        _, source = run(["git", "rev-parse", "HEAD"], "parent-source")
        result["parentSourceCommit"] = source.decode().strip()
        run(["git", "worktree", "add", "--detach", str(workspace), "HEAD"], "isolated-checkout")
        target = workspace / "backend/src/HostPlatform.Infrastructure/Persistence/SeedData.cs"
        original = target.read_bytes()
        marker = b'        await Observe("DlogMessageTypes", () => EnsureDlogMessageTypesAsync(db, ct, evidence));'
        replacement = b"        await EnsureDlogMessageTypesAsync(db, ct, null);"
        if original.count(marker) != 1:
            raise RuntimeError("Review the real observation-call mutation location")
        target.write_bytes(original.replace(marker, replacement, 1))
        tool = ["dotnet", "run", "--project", str(ROOT / "backend/tools/HostPlatform.Tools.SeedDiscovery"),
                "-c", "Release", "--no-build", "--"]
        lock = workspace / "fixtures/seed-discovery/v1.lock.json"
        run(tool + ["write", str(workspace), str(lock)], "regenerated-lock")
        _, verified = run(tool + ["verify", str(workspace), str(lock)], "verified-regenerated-lock")
        if not json.loads(verified)["verified"]:
            raise RuntimeError("The isolated mutation's regenerated lock did not verify")
        result["regeneratedLockVerified"] = True
        result["mutationInventorySha256"] = hashlib.sha256(lock.read_bytes()).hexdigest()
        (output / "mutation-inventory.json").write_bytes(lock.read_bytes())
        run(["git", "add", "backend/src/HostPlatform.Infrastructure/Persistence/SeedData.cs",
             "fixtures/seed-discovery/v1.lock.json"], "stage-isolated-mutation", cwd=workspace)
        run(["git", "-c", "user.name=Seed execution sentinel", "-c", "user.email=seed-sentinel@example.invalid",
             "commit", "-m", "Test fixture: omit one seed observation while retaining its action"], "commit-isolated-mutation", cwd=workspace)
        _, mutation = run(["git", "rev-parse", "HEAD"], "mutation-source", cwd=workspace)
        revision = mutation.decode().strip()
        result["mutationSourceCommit"] = revision
        run(["git", "diff", "HEAD~1", "HEAD", "--", "backend/src/HostPlatform.Infrastructure/Persistence/SeedData.cs"], "mutation-source-diff", cwd=workspace)
        image = project + ":mutation"
        run(["docker", "build", "-f", "docker/Dockerfile.api", "--build-arg", "COINLINE_SOURCE_COMMIT=" + revision,
             "-t", image, "."], "build-actual-mutated-source", timeout=360, cwd=workspace)
        _, image_id = run(["docker", "image", "inspect", image, "--format", "{{.Id}}"], "mutation-image-id")
        result["mutationImageId"] = image_id.decode().strip()
        verifier = project + "-source-verifier"
        names.append(verifier)
        _, source_check = run(["docker", "run", "--name", verifier, "--network", "none",
                               "--env", "COINLINE_OPERATOR_TOKEN_KEY", "--env", "COINLINE_API_KEYS", "--env", "COINLINE_NCC_LISTEN",
                               image, "--seed-command", "verify-source",
                               "--seed-expected-source-commit", revision, "--seed-expected-inventory-sha256", result["mutationInventorySha256"]],
                              "verify-actual-mutated-image")
        if json.loads(source_check).get("verification") != "matched-release-inputs":
            raise RuntimeError("The actual isolated image did not verify its own exact source and inventory")
        result["actualMutationImageSourceMatched"] = True
        run(["docker", "network", "create", "--internal", project], "private-network")
        postgres = project + "-postgres"
        names.append(postgres)
        run(["docker", "run", "--name", postgres, "-d", "--network", project, "--network-alias", "postgres",
             "--cpus", "0.25", "--memory", "256m", "--log-opt", "max-size=1m", "--log-opt", "max-file=2",
             "--env", "POSTGRES_PASSWORD", "--env", "POSTGRES_USER", "--env", "POSTGRES_DB", "postgres:16-alpine"], "start-fresh-postgres")
        ready_by = time.monotonic() + 45
        attempt = 0
        while True:
            attempt += 1
            code, _ = run(["docker", "exec", postgres, "pg_isready", "-U", "coinline", "-d", "coinline"], "postgres-ready-" + str(attempt), check=False)
            if code == 0:
                break
            if time.monotonic() >= ready_by:
                raise RuntimeError("The isolated fresh PostgreSQL service did not become ready")
            time.sleep(0.5)
        seed = project + "-seed"
        names.append(seed)
        variables = ["COINLINE_OPERATOR_TOKEN_KEY", "COINLINE_API_KEYS", "COINLINE_NCC_LISTEN", "ASPNETCORE_ENVIRONMENT",
                     "SipModem__Enabled", "Logging__LogLevel__Default", "Platform__Seed__EnableDemoData", "ConnectionStrings__Default"]
        command = ["docker", "run", "--name", seed, "--network", project, "--cpus", "1.5", "--memory", "1536m",
                   "--log-opt", "max-size=1m", "--log-opt", "max-file=2",
                   "--mount", "type=bind,src=" + str(workspace / "fixtures/seeds/coinline-v1") + ",dst=/input,readonly",
                   "--mount", "type=volume,src=" + project + "-state,dst=/var/coinline/payloads"]
        for variable in variables:
            command += ["--env", variable]
        code, raw = run(command + [image, "--seed-command", "apply", "--seed-directory", "/input", "--seed-receipts", "/var/coinline/payloads/seed/receipts",
                                  "--seed-require-verified-source", "true", "--seed-expected-source-commit", revision,
                                  "--seed-expected-inventory-sha256", result["mutationInventorySha256"]], "actual-missing-emitter-apply", timeout=120, check=False)
        result["actualMissingEmitterApplyExitCode"] = code
        if code == 0:
            reader = project + "-accepted-reader"
            names.append(reader)
            _, report = run(["docker", "run", "--name", reader, "--network", "none", "--mount", "type=volume,src=" + project + "-state,dst=/state,readonly",
                             "python:3.12-slim", "python", "-c", "from pathlib import Path;print(Path('/state/seed/receipts/seed-report.json').read_text())"], "accepted-report")
            observed = json.loads(report)
            receipt = observed["executionReceipts"][0]
            result["acceptedMissingProducerEvent"] = not any(row["id"] == "DlogMessageTypes" for row in receipt["observations"])
            result["ownedRowsDespiteMissingEvent"] = len(observed["mappings"])
            _, inserted = run(["docker", "exec", postgres, "psql", "-XAtq", "-U", "coinline", "-d", "coinline", "-c",
                               "SELECT count(*) FROM \"DlogMessageTypes\";"], "accepted-producer-membership")
            result["actualDlogCatalogueRowsWithoutEvent"] = int(inserted.strip())
            if not result["acceptedMissingProducerEvent"] or result["actualDlogCatalogueRowsWithoutEvent"] <= 0:
                raise RuntimeError("The isolated fixture did not exercise the intended missing-event boundary")
            raise RuntimeError("The actual seed workflow accepted a missing producer event after lock regeneration")
        if b"Missing required seed producer observation: DlogMessageTypes" not in (output / "actual-missing-emitter-apply.log").read_bytes():
            raise RuntimeError("The negative workflow refused for a different reason")
        _, counts = run(["docker", "exec", postgres, "psql", "-XAtq", "-U", "coinline", "-d", "coinline", "-c",
                         "SELECT (SELECT count(*) FROM \"Customers\"),(SELECT count(*) FROM \"DlogMessageTypes\"),(SELECT count(*) FROM \"OperatorAccounts\"),(SELECT count(*) FROM \"AuditEvents\" WHERE \"Category\" IN ('seed-contract','seed-execution'));"], "persisted-business-counts")
        if counts.strip() != b"0|0|0|0":
            raise RuntimeError("The missing-event refusal committed business rows or ownership evidence")
        result["missingEventRefusedForExpectedReason"] = True
        result["businessAndOwnershipChangesRolledBack"] = True
        result["complete"] = True
    except Exception as error:
        result["failure"] = str(error)
        raise
    finally:
        states = []
        for name in reversed(names):
            try:
                code, raw = run(["docker", "inspect", name, "--format", "{{json .State}}"], "before-stop-" + name, check=False, timeout=10, cleanup=True)
                if code != 0:
                    states.append({"name": name, "inspectExitCode": code})
                    continue
                if json.loads(raw)["Running"]:
                    run(["docker", "stop", "--time", "10", name], "stop-" + name, timeout=20, cleanup=True)
                _, raw = run(["docker", "inspect", name, "--format", "{{json .State}}"], "final-state-" + name, timeout=10, cleanup=True)
                state = json.loads(raw)
                states.append({"name": name, "running": state["Running"], "exitCode": state["ExitCode"], "oomKilled": state["OOMKilled"], "finishedAt": state["FinishedAt"]})
            except Exception as error:
                states.append({"name": name, "cleanupFailure": str(error)})
                result["complete"] = False
        result.update(commands=commands, finalStates=states, consoleBytes=console_bytes,
                      finishedAtUtc=datetime.now(timezone.utc).isoformat(), parentFilesUntouched=True,
                      retainedWorkspace=workspace.name, noFilesOrVolumesDeleted=True)
        (output / "result.json").write_text(json.dumps(result, indent=2) + "\n")
        print(json.dumps(result))
        if any(row.get("running") is not False or row.get("oomKilled") is not False for row in states):
            raise RuntimeError("The event-removal control did not establish all owned stopped states")


if __name__ == "__main__":
    main()
