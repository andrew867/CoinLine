"""Assemble private operational input before the existing seed ownership import."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def regular(root, relative):
    if not isinstance(relative, str) or not relative or '\\' in relative or ':' in relative:
        raise ValueError('Invalid private record path')
    parts = relative.split('/')
    if any(part in ('', '.', '..') for part in parts):
        raise ValueError('Invalid private record path')
    path = root
    for part in parts:
        path = path / part
        if path.is_symlink() or (hasattr(path, 'is_junction') and path.is_junction()):
            raise ValueError('Linked recipe inputs are unsupported')
    if not path.is_file() or path.stat().st_size > 8 * 1024 * 1024:
        raise ValueError('Private record file is missing or exceeds its bound')
    return path.read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base-package', required=True, type=Path)
    parser.add_argument('--record-manifest', required=True, type=Path)
    parser.add_argument('--bindings', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--owner-uid', type=int)
    parser.add_argument('--owner-gid', type=int)
    args = parser.parse_args()
    os.umask(0o077)
    if args.owner_uid is not None or args.owner_gid is not None:
        if os.name != "posix" or args.owner_uid is None or args.owner_gid is None or args.owner_uid < 1 or args.owner_gid < 1:
            raise ValueError("Choose both non-root POSIX input owners")
    for path in (args.record_manifest, args.bindings):
        if path.is_symlink() or not path.is_file() or path.stat().st_size > 4 * 1024 * 1024:
            raise ValueError('Missing or oversized recipe input')
    if not args.base_package.is_dir() or args.base_package.is_symlink():
        raise ValueError('Complete base package is missing or linked')
    original = regular(args.base_package, 'manifest.json')
    base = json.loads(original)
    spec = json.loads(args.bindings.read_bytes())
    pack = json.loads(args.record_manifest.read_bytes())
    if spec['schemaVersion'] != 1 or spec['recipeId'] != 'coinline-operational-graph-v1':
        raise ValueError('Unsupported operational bindings')
    if not base['records'] or base['graphIdentityVersion'] != 2 or not base.get('starterProvenance'):
        raise ValueError('Use the complete exported graph, including its provenance')
    numbers = spec['recordNumbers']
    if not numbers or len(set(numbers)) != len(numbers) or 94 in numbers or 21 not in numbers:
        raise ValueError('Declare the exact compatible operational record set, excluding scheduling records')
    declared = list(pack['records'])
    stored35 = pack.get('observed_mt35_storage_reference')
    if stored35 is not None:
        if stored35['number'] != 35 or not all(stored35.get(k) for k in ['initialized', 'body_type_matches', 'crc_verified']):
            raise ValueError('Supplemental MT35 storage evidence is not an initialized verified record')
        declared.append(stored35)
    supplied = {row['number']: row for row in declared}
    if len(supplied) != len(declared) or not set(numbers) <= supplied.keys():
        raise ValueError('Operational record membership differs')
    # Extra records require an explicit reference-only classification, never silent omission.
    for n in supplied.keys() - set(numbers):
        if supplied[n].get('scope') != 'reference_only' and n not in pack.get('reference_only_types', []):
            raise ValueError('Undeclared active record in the supplied pack')
    program = pack.get('programSha256') or pack.get('program_sha256')
    if not isinstance(program, str) or not re.fullmatch('[0-9a-f]{64}', program):
        raise ValueError('The operational record pack needs its declared program artifact digest')
    rows = []
    def add(entity, alias, values, refs=None, binaries=None):
        rows.append({'entity': entity, 'logicalId': 'recipe.v1/' + alias, 'values': values,
                     'references': {k: 'recipe.v1/' + v for k, v in (refs or {}).items()},
                     'binaries': binaries or {}})
    add('Customer', 'customer', {'Code': spec['customer']['code'], 'Name': spec['customer']['name']})
    add('Site', 'site', {'Code': spec['site']['code'], 'Name': spec['site']['name']}, {'CustomerId': 'customer'})
    add('FirmwareVersion', 'firmware', {'Label': spec['firmware']['label'], 'BuildId': spec['firmware']['buildId'],
                                       'TableProfileId': spec['firmware']['tableProfileId'], 'Notes': 'Program artifact SHA256: ' + program})
    assembled = datetime.now(timezone.utc).isoformat().replace('+00:00', 'Z')
    add('TableSet', 'configuration', {'Name': spec['configurationName'], 'Status': 1, 'IsDefault': False,
                                     'PublishGeneration': 1, 'PublishedAtUtc': assembled},
        {'CustomerId': 'customer', 'TargetFirmwareVersionId': 'firmware'})
    # All output is a new private input package, with the original reference manifest preserved.
    args.output.mkdir(mode=0o700, parents=True, exist_ok=False)
    payloads = args.output / 'payloads'
    payloads.mkdir(mode=0o700)
    refs = args.output / 'references'
    refs.mkdir(mode=0o700)
    total = 0
    bodies = {}
    inventory = []
    for n, row in sorted(supplied.items()):
        if row['file'].casefold() == 'manifest.json':
            raise ValueError('A binary record conflicts with the preserved manifest path')
        body = regular(args.record_manifest.parent, row['file'])
        if len(body) != row['length'] or digest(body) != row['sha256'] or body[0] != n:
            raise ValueError('Record type, length or SHA differs')
        total += len(body)
        if total > 32 * 1024 * 1024:
            raise ValueError('Recipe record inventory exceeds its bound')
        path = payloads / (digest(body) + '.bin')
        if not path.exists():
            with path.open('xb') as stream:
                stream.write(body)
            path.chmod(0o600)
        preserved = refs / 'record-pack' / row['file']
        preserved.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
        with preserved.open('xb') as stream:
            stream.write(body)
        preserved.chmod(0o600)
        inventory.append({'number': n, 'file': 'record-pack/' + row['file'], 'length': len(body), 'sha256': digest(body),
                          'role': 'operational' if n in numbers else 'reference-only'})
        if n not in numbers:
            continue
        bodies[n] = body
        key = 'record-' + str(n)
        add('TableDefinition', key + '-definition', {'Name': 'Operational MT' + str(n), 'TableNumber': n})
        add('TablePayload', key + '-payload', {'Sha256Hex': digest(body), 'LengthBytes': len(body)},
            binaries={'RawContent': {'file': 'payloads/' + digest(body) + '.bin', 'length': len(body), 'sha256': digest(body)}})
        add('TableVersion', key + '-version', {'TableRevision': 1, 'PayloadSha256Hex': digest(body),
            'SortOrder': n, 'ValidationPassed': True, 'ScreeningLayoutProfile': spec.get('recordLayouts', {}).get(str(n))},
            {'TableSetId': 'configuration', 'TableDefinitionId': key + '-definition', 'TablePayloadId': key + '-payload'})
    add('Terminal', 'terminal', {'DisplayName': spec['terminal']['displayName'], 'Status': 1,
        'TerminalFamilyId': spec['terminal']['terminalFamilyId'], 'TerminalIdHex': bodies[21][1:6].hex().upper()},
        {'SiteId': 'site', 'FirmwareVersionId': 'firmware'})
    add('TerminalTableAssignment', 'assignment', {'AssignedAtUtc': assembled},
        {'TerminalId': 'terminal', 'TableSetId': 'configuration', 'SiteId': 'site', 'CustomerId': 'customer'})
    add('RatePlan', 'rate-plan', {'Name': spec['ratePlanName'], 'Mode': 1},
        {'CustomerId': 'customer', 'PublishedVersionId': 'rate-version'})
    add('RatePlanVersion', 'rate-version', {'VersionNumber': 1, 'Status': 1, 'PublishedAtUtc': assembled}, {'RatePlanId': 'rate-plan'})
    priority = 0
    for route in spec['routes']:
        if not re.fullmatch('[0-9]{10}', route['destination']) or any(type(route[k]) is not int or not 1 <= route[k] <= 65535 for k in ['firstChargeMinor', 'followingChargeMinor']):
            raise ValueError('Declare an exact synthetic route and positive whole-cent charges')
        for digits in [route['destination']] + (['1' + route['destination']] if route['acceptNationalPrefix'] else []):
            priority += 1
            add('RateRule', 'rated-route-' + str(priority), {'Priority': priority, 'MatchKind': 2, 'Pattern': digits,
                'Outcome': 0, 'PricingMode': 3, 'InitialChargeUsd': route['firstChargeMinor'] / 100,
                'RatePerMinuteUsd': route['followingChargeMinor'] / 100}, {'RatePlanVersionId': 'rate-version'})
    recipe = {'schemaVersion': 1, 'recipeId': spec['recipeId'], 'baseManifestSha256': digest(original), 'records': rows}
    for name, raw in [('recipe.json', (json.dumps(recipe, indent=2) + '\n').encode()),
                      ('references/record-pack/manifest.json', args.record_manifest.read_bytes()),
                      ('references/bindings.json', args.bindings.read_bytes()),
                      ('references/record-inventory.json', (json.dumps(inventory, indent=2) + '\n').encode())]:
        path = args.output / name
        path.write_bytes(raw)
        path.chmod(0o600)
    if args.owner_uid is not None:
        for path in [args.output, *args.output.rglob('*')]:
            if path.is_symlink() or (hasattr(path, 'is_junction') and path.is_junction()):
                raise ValueError('Linked output cannot change ownership')
            os.chown(path, args.owner_uid, args.owner_gid)
    print(json.dumps({'recipe': str(args.output / 'recipe.json'), 'addedRows': len(rows),
                      'operationalRecordCount': len(numbers), 'preservedReferenceRecords': len(supplied) - len(numbers),
                      'baseManifestSha256': digest(original), 'runtimeQualified': False}))


if __name__ == '__main__':
    main()
