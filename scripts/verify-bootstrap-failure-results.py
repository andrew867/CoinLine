"""Require explicit passed outcomes for the selected PostgreSQL bootstrap cases."""
import argparse
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET


REQUIRED = {
    "Invalid_requested_credential_refuses_startup_and_records_only_persisted_effects",
    "Failed_write_uses_clean_context_and_recovery_creates_the_account_once",
    "Controlled_generated_credential_delivery_failure_records_the_committed_account",
    "Actual_failed_startup_receipt_survives_export_and_import_without_business_drift",
}


def verify(path):
    namespace = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
    tree = ET.parse(path)
    counters = tree.find(".//t:Counters", namespace)
    results = tree.findall(".//t:UnitTestResult", namespace)
    if counters is None or not results:
        raise RuntimeError("The test run has no explicit outcomes")
    counts = counters.attrib
    if (int(counts["total"]) != len(results) or counts["executed"] != counts["total"]
            or counts["passed"] != counts["total"]
            or any(int(counts[key]) for key in ("failed", "error", "timeout", "aborted", "notExecuted"))
            or any(row.attrib.get("outcome") != "Passed" for row in results)):
        raise RuntimeError("The selected test run contains a failed, missing or skipped outcome")
    selected = []
    for method in sorted(REQUIRED):
        name = "HostPlatform.Tests.Integration.PostgresBootstrapFailureTests." + method
        matches = [row for row in results if row.attrib.get("testName") == name]
        if len(matches) != 1:
            raise RuntimeError("A required bootstrap failure case is missing or ambiguous")
        selected.append({"name": name, "outcome": matches[0].attrib["outcome"]})
    return {"schema": "coinline.bootstrap-test-outcomes.v1", "verified": True,
            "total": int(counts["total"]), "passed": int(counts["passed"]), "failed": 0, "skipped": 0,
            "requiredBootstrapCases": selected, "trxSha256": hashlib.sha256(path.read_bytes()).hexdigest()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trx", type=Path)
    args = parser.parse_args()
    print(json.dumps(verify(args.trx)))


if __name__ == "__main__":
    main()
