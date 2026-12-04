"""Verify detached Manager login using only the protected local receipt.

The result contains aggregate counts only. No login credentials or tokens
are printed or passed to a subprocess.
"""
import json
import argparse
import os
import stat
import time
import urllib.error
import urllib.request
from pathlib import Path


def request(base, path, data=None, token=None):
    headers = {"Content-Type": "application/json"}
    headers["X-API-Key"] = os.environ["COINLINE_SEED_API_KEY"]
    if token:
        headers["Authorization"] = "Bearer " + token
    request = urllib.request.Request(
        base + path, data=None if data is None else json.dumps(data).encode(), headers=headers)
    try:
        with urllib.request.urlopen(request, timeout=10) as response:
            body = response.read()
            return response.status, json.loads(body) if body else None
    except urllib.error.HTTPError as error:
        return error.code, None


def verify():
    parser = argparse.ArgumentParser()
    parser.add_argument("--capture-session", action="store_true")
    parser.add_argument("--verify-reset", action="store_true")
    parser.add_argument("--stage-execution-recovery", action="store_true")
    parser.add_argument("--verify-execution-recovery", action="store_true")
    args = parser.parse_args()
    base = os.environ.get("COINLINE_SEED_API_URL", "http://127.0.0.1:15006")
    root = Path(os.environ.get("COINLINE_SEED_RECEIPTS", "/var/coinline/payloads/seed/receipts"))
    if os.name == "posix" and (stat.S_IMODE(root.stat().st_mode) != 0o700 or
                              stat.S_IMODE((root / "login.json").stat().st_mode) != 0o600):
        raise RuntimeError("Interactive login receipt permissions are not private")
    receipt = json.loads((root / "login.json").read_text())
    report = json.loads((root / "seed-report.json").read_text())
    if args.stage_execution_recovery or args.verify_execution_recovery:
        execution_receipt = report["executionReceipts"][0]
        import uuid
        identity = str(uuid.UUID(execution_receipt["runId"]))
        current = root / "executions" / (identity + ".json")
        retained = current.with_suffix(".json.retained")
        if args.stage_execution_recovery:
            if retained.exists():
                raise RuntimeError("Recovery acceptance evidence already exists; it was preserved")
            current.rename(retained)
        elif not current.exists() or current.read_bytes() != retained.read_bytes():
            raise RuntimeError("Committed execution receipt was not recovered byte-for-byte")
    for attempt in range(60):
        try:
            status, _ = request(base, "/health")
            if status == 200:
                break
        except (OSError, urllib.error.URLError):
            pass
        time.sleep(1)
    else:
        raise RuntimeError("Detached Manager did not become healthy")
    credentials = {"username": receipt["username"], "password": receipt["password"]}
    status, login = request(base, "/api/auth/login", credentials)
    if status != 200 or login["role"] != "Admin":
        raise RuntimeError("Declared interactive login failed")
    token = login["token"]
    status, identity = request(base, "/api/auth/me", token=token)
    if status != 200 or identity["username"] != receipt["username"]:
        raise RuntimeError("Detached identity verification failed")
    previous_path = root / "private-acceptance-session.json"
    if args.capture_session:
        fd = os.open(previous_path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
        with os.fdopen(fd, "w") as output:
            json.dump({"credentials": credentials, "token":token, "user_id":identity["id"],
                       "mappings":report["mappings"], "payloads":report["payloads"]}, output)
    if args.verify_reset:
        previous = json.loads(previous_path.read_text())
        old_status, _ = request(base,"/api/auth/login",previous["credentials"])
        old_session, _ = request(base,"/api/auth/me",token=previous["token"])
        if old_status != 401 or old_session != 401 or identity["id"] != previous["user_id"]:
            raise RuntimeError("Old credential/session revocation or identity preservation failed")
        if previous["mappings"] != report["mappings"] or previous["payloads"] != report["payloads"]:
            raise RuntimeError("Login recovery changed seed identities or payloads")
    status, phones = request(base, "/api/terminals", token=token)
    if status != 200 or not phones:
        raise RuntimeError("Seeded phone inventory is unavailable")
    if report["drift"] or report["unownedRows"]:
        raise RuntimeError("Seed ownership has unexpected drift")
    if report["bank"]["commit"] != "4fb8fc3f78c2ae60e5cd8ffec0a097ee1feed910":
        raise RuntimeError("Bank contract binding differs")
    print(json.dumps({"verified": True, "login": "passed", "phones_present": True,
                      "owned_rows": len(report["mappings"]), "payloads": len(report["payloads"]),
                      "drift": 0, "schema_version": report["schemaVersion"]}))


if __name__ == "__main__":
    verify()
