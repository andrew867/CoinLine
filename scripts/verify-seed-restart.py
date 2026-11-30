"""Verify a real detached restart preserves the captured login and complete seed graph."""
import importlib.util
import json
import os
from pathlib import Path
import time
import urllib.error

SPEC = importlib.util.spec_from_file_location("seed_verifier", Path(__file__).with_name("verify-seed-contract.py"))
VERIFIER = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(VERIFIER)

root = Path(os.environ.get("COINLINE_SEED_RECEIPTS", "/var/coinline/payloads/seed/receipts"))
base = os.environ.get("COINLINE_SEED_API_URL", "http://api:5006")
previous = json.loads((root / "private-acceptance-session.json").read_text())
report = json.loads((root / "seed-report.json").read_text())
for attempt in range(60):
    try:
        status, identity = VERIFIER.request(base,"/api/auth/me",token=previous["token"])
        if status != 200 or identity["id"] != previous["user_id"]:
            raise RuntimeError("Detached restart changed or rejected the captured operator session")
        break
    except (OSError, urllib.error.URLError):
        time.sleep(1)
else:
    raise RuntimeError("Detached API did not resume after restart")
if previous["mappings"] != report["mappings"] or previous["payloads"] != report["payloads"] or report["drift"] or report["unownedRows"]:
    raise RuntimeError("Detached restart changed the complete seed graph")
print(json.dumps({"verified":True,"restart":"passed","prior_session":"preserved","graph":"unchanged"}))
