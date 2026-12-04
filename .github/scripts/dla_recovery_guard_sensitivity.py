"""Three fixed negative controls for the reviewed recovery guards, in an isolated checkout."""
import hashlib
import json
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

BASE = 'e3550271312f0634fcfdc25fd0dec0f5ccdd54a7'
root = Path.cwd()
out = root / 'build/guard-sensitivity'
out.mkdir(parents=True, exist_ok=False)
delivery = Path('backend/src/HostPlatform.Api/Services/IncomingCodeDeliveryService.cs')
approval = Path('backend/src/HostPlatform.Api/Services/FirmwareJobOrchestrator.cs')
test = Path('backend/tests/HostPlatform.Tests.Integration/PostgresFirmwareConfigurationTransitionTests.cs')
original = {path: (root / path).read_bytes() for path in [delivery, approval, test]}
(out / 'preflight.json').write_text(json.dumps({'expectedProductSource': BASE,
    'experimentHead': subprocess.check_output(['git', 'rev-parse', 'HEAD']).decode().strip(),
    'sourceSha256': {str(path): hashlib.sha256(data).hexdigest() for path, data in original.items()}}, indent=2) + '\n')
for path, data in original.items():
    assert data == subprocess.check_output(['git', 'show', f'{BASE}:{path.as_posix()}'])
    (out / (path.name + '.original')).write_bytes(data)
assert subprocess.run(['psql', '--version'], check=True).returncode == 0

snapshot_sql = '''SELECT COALESCE(json_agg(q), '[]'::json) FROM (
 SELECT j."Id", j."Status", j."ApprovedAtUtc", j."ApprovedCompatibilityRuleId", j."IncomingAttemptCount", j."IncomingAttemptLimit",
 (SELECT COALESCE(json_agg(s), '[]'::json) FROM (
   SELECT "Name", "StepIndex", "Succeeded", "StepStatus" FROM "FirmwareUpdateSteps"
   WHERE "FirmwareUpdateJobId"=j."Id" ORDER BY "StepIndex") s) AS steps,
 (SELECT COALESCE(json_agg(c), '[]'::json) FROM (
   SELECT "Passed", "DetailJson" FROM "FirmwareUpdateSafetyChecks"
   WHERE "FirmwareUpdateJobId"=j."Id" AND "Code"='dla_code_server_session') c) AS sessions,
 (SELECT COALESCE(json_agg(a), '[]'::json) FROM (
   SELECT "DetailJson" FROM "AuditEvents" WHERE "Action"='incoming_code_claim'
   AND "Resource"='FirmwareUpdateJob:' || j."Id"::text) a) AS claims
 FROM "FirmwareUpdateJobs" j ORDER BY j."Id") q;'''

def snapshot(path):
    data = subprocess.check_output(['psql', '-X', '-v', 'ON_ERROR_STOP=1', '-At', '-c', snapshot_sql])
    path.write_bytes(data)
    return json.loads(data)

def run_case(name):
    directory = out / name
    directory.mkdir()
    command = ['dotnet', 'test', 'backend/tests/HostPlatform.Tests.Integration/HostPlatform.Tests.Integration.csproj',
               '-c', 'Release', '--filter', 'FullyQualifiedName~Job_scoped_packet_two_interruption_records_two_session_recovery_report',
               '--logger', 'console;verbosity=normal', '--logger', 'trx;LogFileName=guard.trx', '--results-directory', str(directory)]
    with (directory / 'command.log').open('wb') as log:
        result = subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, timeout=240)
    trx = directory / 'guard.trx'
    rows = ET.parse(trx).findall('.//{*}UnitTestResult')
    assert len(rows) == 1 and rows[0].get('testName', '').endswith('Job_scoped_packet_two_interruption_records_two_session_recovery_report')
    return {'name': name, 'exitCode': result.returncode, 'outcome': rows[0].get('outcome'),
            'message': rows[0].findtext('.//{*}Message'), 'stack': rows[0].findtext('.//{*}StackTrace')}

report = {'schema': 'coinline.recovery-guard-sensitivity.v1', 'productSource': BASE,
          'experimentHead': subprocess.check_output(['git', 'rev-parse', 'HEAD']).decode().strip(),
          'sourceSha256': {str(path): hashlib.sha256(data).hexdigest() for path, data in original.items()},
          'scope': 'Fixed baseline and three requested negative controls using the same PostgreSQL/NCC TCP test; no native run', 'cases': []}
try:
    baseline = run_case('baseline')
    report['cases'].append(baseline)
    assert baseline['exitCode'] == 0 and baseline['outcome'] == 'Passed', baseline
    cases = [
        ('compatibility-pin', delivery,
         '(job.ApprovedCompatibilityRuleId == null || rule.Id == job.ApprovedCompatibilityRuleId) && rule.FirmwarePackageId == package.Id &&',
         'rule.FirmwarePackageId == package.Id &&'),
        ('unique-compatibility', approval,
         'if (compatibility.Count == 0 || requireUniqueCompatibility && compatibility.Count != 1)',
         'if (compatibility.Count == 0)'),
        ('wrong-first-reason', delivery,
         'if (completedAttempts == 0 && requestReason == 1) return configuredPacket;',
         'if (completedAttempts == 0) return configuredPacket;')]
    for name, path, before, after in cases:
        for source, data in original.items(): (root / source).write_bytes(data)
        before_jobs = snapshot(out / f'{name}-before-jobs.json')
        text = original[path].decode()
        assert text.count(before) == 1
        (root / path).write_text(text.replace(before, after), encoding='utf-8')
        (out / f'{name}.diff').write_bytes(subprocess.check_output(['git', 'diff', '--', str(path)]))
        result = run_case(name)
        after_jobs = snapshot(out / f'{name}-after-jobs.json')
        prior_ids = {row['Id'] for row in before_jobs}
        result['newJobs'] = [row for row in after_jobs if row['Id'] not in prior_ids]
        report['cases'].append(result)
        assert result['exitCode'] != 0 and result['outcome'] == 'Failed', result
        if name == 'unique-compatibility':
            assert 'Expected: BadRequest' in result['message'] and 'Actual:   OK' in result['message'], result
            assert any(row['ApprovedAtUtc'] is not None and row['IncomingAttemptCount'] == 0 for row in result['newJobs']), result
        else:
            assert 'RejectIncoming' in (result['stack'] or ''), result
            assert any(row['IncomingAttemptCount'] == 1 and any(step['Name'] == 'live_code_claim' and step['Succeeded'] for step in row['steps'])
                       for row in result['newJobs']), result
            if name == 'wrong-first-reason':
                assert any(json.loads(claim['DetailJson'])['requestReason'] == 2 for row in result['newJobs'] for claim in row['claims']), result
    report['complete'] = True
finally:
    for source, data in original.items(): (root / source).write_bytes(data)
    report['originalSourceRestored'] = all((root / path).read_bytes() == data for path, data in original.items())
    (out / 'receipt.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    assert report['originalSourceRestored']
