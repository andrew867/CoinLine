"""Require actual passed PostgreSQL/TCP outcomes for the incoming DLA cutpoint."""
import argparse
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

REQUIRED = {
    'Acknowledged_Craft_download_then_new_same_connection_call_in_gets_fresh_time',
    'Acknowledged_Craft_download_then_new_same_connection_callback_return_gets_fresh_time',
    'Installation_without_pending_tables_offers_time_before_end',
    'Memory_recovery_without_pending_tables_offers_time_before_end',
    'Craft_without_pending_tables_offers_time_before_end',
    'Explicit_time_request_without_updates_offers_time_before_end',
    'Installation_retries_retain_time_and_ignore_wrong_sequence_controls',
    'New_install_call_in_callback_and_time_dialogues_offer_fresh_calendars',
    'Ordinary_call_in_offers_current_time_before_end_of_data',
    'Ordinary_callback_return_offers_current_time_before_end_of_data',
    'Call_in_retries_retain_time_and_ignore_wrong_sequence_controls',
    'Callback_return_retries_retain_time_and_ignore_wrong_sequence_controls',
    'Call_in_starts_only_the_original_selected_schedule_after_time_ack',
    'Callback_return_starts_only_the_original_selected_schedule_after_time_ack',
    'Special_callback_retries_and_picks_up_assigned_tables_only_on_return',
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
    if path.stat().st_size > 20 * 1024 * 1024:
        raise RuntimeError('The diagnostic result exceeds its 20MiB qualification bound')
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
    callback = 'Callback_return_after_completed_craft_download_uses_distinct_dialogue_on_the_same_socket'
    callback_cases = [row for row in results if callback + '(' in row.attrib.get('testName', '')]
    if len(callback_cases) != 2 or {row.attrib['testName'].split('codeOnly: ')[-1].rstrip(')') for row in callback_cases} != {'True', 'False'}:
        raise RuntimeError('Both data and code callback continuation cases must execute exactly once')
    selected[callback] = 'Both cases passed'
    return {'schema': 'coinline.dla-handler-results.v1', 'passed': len(results), 'failed': 0,
        'skipped': 0, 'requiredCases': selected, 'trxSha256': hashlib.sha256(path.read_bytes()).hexdigest()}


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('trx', type=Path)
    args = parser.parse_args()
    print(json.dumps(verify(args.trx), indent=2))
