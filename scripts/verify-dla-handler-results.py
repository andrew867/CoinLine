"""Require actual passed PostgreSQL/TCP outcomes for the incoming DLA cutpoint."""
import argparse
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

REQUIRED = {
    'Ordinary_craft_delivers_only_selected_MT35_call_in_settings',
    'Ordinary_craft_delivers_the_original_selected_batch',
    'Ordinary_craft_with_cashbox_flag_delivers_the_original_selected_batch',
    'Install_memory_loss_and_unknown_reasons_do_not_claim_a_selected_schedule',
    'Incoming_code_server_separates_download_revision_from_expected_target_report_identity',
    'Incoming_code_server_job_cutpoint_closes_after_packet_two_and_retains_reason_two_retry',
    'Incoming_code_server_job_cutpoint_does_not_interrupt_another_approved_job',
    'Incoming_code_server_job_cutpoint_refuses_invalid_scope_consumed_arm_and_wrong_initial_reason_without_claiming',
    'Incoming_code_server_delivers_only_the_approved_received_schedule_and_holds_target_until_report',
    'Incoming_code_server_accepts_only_the_witnessed_remaining_block_suffix',
}


def verify(path):
    namespace = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
    tree = ET.parse(path)
    counters = tree.find('.//t:Counters', namespace)
    results = tree.findall('.//t:UnitTestResult', namespace)
    if counters is None or not results:
        raise RuntimeError('The DLA run has no explicit outcomes')
    counts = counters.attrib
    if (int(counts['total']) != len(results) or counts['executed'] != counts['total']
            or counts['passed'] != counts['total']
            or any(int(counts[key]) for key in ('failed', 'error', 'timeout', 'aborted', 'notExecuted'))
            or any(row.attrib.get('outcome') != 'Passed' for row in results)):
        raise RuntimeError('Every selected DLA case must execute and pass without skips')
    selected = {}
    for name in sorted(REQUIRED):
        matches = [row for row in results if row.attrib.get('testName', '').split('.')[-1] == name]
        if len(matches) != 1:
            raise RuntimeError('Required DLA case must occur exactly once: ' + name)
        selected[name] = matches[0].attrib['outcome']
    return {'schema': 'coinline.dla-handler-results.v1', 'passed': len(results), 'failed': 0,
        'skipped': 0, 'requiredCases': selected, 'trxSha256': hashlib.sha256(path.read_bytes()).hexdigest()}


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('trx', type=Path)
    args = parser.parse_args()
    print(json.dumps(verify(args.trx), indent=2))
