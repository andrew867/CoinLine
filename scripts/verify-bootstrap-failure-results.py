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

LIFECYCLE = {
    "Configured_development_startup_and_restart_preserve_credentials_sessions_and_operational_rows",
    "Generated_development_credential_is_delivered_once_and_survives_real_login_and_restart",
    "Retired_development_credential_rotates_once_and_rejects_the_real_prior_password_and_session",
    "Production_refuses_retired_only_startup_then_replaces_and_revokes_once_without_business_changes",
    "Invalid_bootstrap_names_and_existing_name_collision_refuse_without_changing_persisted_accounts",
    "Production_without_bootstrap_and_demo_disabled_development_create_no_implicit_account",
    "Existing_administrator_ignores_one_time_bootstrap_settings_and_keeps_the_actual_session",
    "Unavailable_failure_evidence_sink_preserves_the_original_startup_error_and_uncommitted_account_state",
    "Explicit_reset_replays_once_refuses_missing_committed_receipt_and_rejects_superseded_requests",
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
    required = [("PostgresBootstrapFailureTests", method) for method in REQUIRED]
    required += [("PostgresCredentialLifecycleTests", method) for method in LIFECYCLE]
    required += [("PostgresStartupObservationTests",
                  "Ordinary_production_bootstrap_and_restart_record_credential_effects_and_preserve_the_prior_session")]
    for class_name, method in sorted(required):
        name = "HostPlatform.Tests.Integration." + class_name + "." + method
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
