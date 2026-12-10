"""Discover current Release tests and partition whole reviewed fixture groups."""
import argparse
from collections import Counter
import hashlib
import json
import math
import os
from pathlib import Path
import re
import subprocess
from config import integration_labels


def discover(project, filter_value=None):
    command = ['dotnet', 'test', f'tests/FarmMonitoring.{project}Tests', '-c', 'Release',
               '--no-build', '--no-restore', '--list-tests']
    if filter_value:
        command += ['--filter', filter_value]
    result = subprocess.run(command, capture_output=True, text=True, encoding='utf-8', check=True)
    return parse_discovery(result.stdout, project)


def parse_discovery(output, project):
    prefix = f'FarmMonitoring.{project}Tests.'
    cases = [line.strip() for line in output.splitlines() if line.strip().startswith(prefix)]
    if not cases:
        raise ValueError('Empty discovery; inspect adapter output')
    for case in cases:
        if not re.fullmatch(r'[A-Za-z_][\w.]+', method(case)):
            raise ValueError(f'Unsupported method identity: {case}')
    return cases


def method(case):
    return case.split('(', 1)[0]


def validate_collections(groups, root):
    # Fail closed if a known class gains or changes its collection. Partial declarations
    # without attributes inherit the attribute on their other declaration.
    found = {}
    for file in root.rglob('*.cs'):
        if 'obj' in file.parts or 'bin' in file.parts:
            continue
        text = file.read_text(encoding='utf-8-sig')
        namespace = re.search(r'namespace\s+([\w.]+)\s*[;{]', text)
        if not namespace:
            continue
        for match in re.finditer(r'public\s+(?:(?:sealed|partial|abstract)\s+)*class\s+(\w+)', text):
            name = namespace[1] + '.' + match[1]
            prefix = text[:match.start()].rstrip()
            attributes = []
            while prefix.endswith(']'):
                start = prefix.rfind('[')
                if start < 0:
                    break
                attributes.append(prefix[start:])
                prefix = prefix[:start].rstrip()
            collection = re.search(r'\bCollection\("([^"]+)"\)', ''.join(attributes))
            found.setdefault(name, set())
            if collection:
                found[name].add(collection[1])
    for group in groups:
        for name in group['classes']:
            expected = {group['collection']} if group.get('collection') else set()
            if name not in found or found[name] != expected:
                raise ValueError(f'Review collection mapping for {name}: {found.get(name)} != {expected}')


def validate_isolation(manifest, root):
    groups = manifest['groups']
    owners = {name: group['name'] for group in groups for name in group['classes']}
    for members in manifest.get('coLocate', []):
        if not members or any(name not in owners for name in members) or len({owners[n] for n in members}) != 1:
            raise ValueError(f'Mandatory co-location violated: {members}')
    for collection, review in manifest.get('partitionedCollections', {}).items():
        actual = [name for g in groups if g.get('collection') == collection for name in g['classes']]
        if not review.get('review') or Counter(actual) != Counter(review['classes']) or not actual:
            raise ValueError(f'Review partition membership for {collection}')
    for name, digest in manifest.get('fixtureFiles', {}).items():
        # Normalize checkout line endings: review applies equally on Linux and Windows.
        text = (root/name).read_text(encoding='utf-8-sig')
        if hashlib.sha256(text.encode('utf-8')).hexdigest() != digest:
            raise ValueError(f'Fixture changed; review isolation manifest: {name}')


def validate_timings(timings, groups):
    if not isinstance(timings, dict):
        raise ValueError('classSeconds must be an object')
    classes = {name for g in groups for name in g['classes']}
    for name, value in timings.items():
        if name not in classes or type(value) not in (int, float) or not math.isfinite(value) or value < 0:
            raise ValueError(f'Invalid or stale class timing: {name}')


def partition(groups, cases, reviewed_collections=(), timings=None):
    timings = {} if timings is None else timings
    validate_timings(timings, groups)
    if len({g['name'] for g in groups}) != len(groups):
        raise ValueError('Duplicate group name')
    owners = {}
    for group in groups:
        if type(group['weight']) not in (int, float) or not math.isfinite(group['weight']) or group['weight'] <= 0:
            raise ValueError(f'Invalid fallback weight: {group["name"]}')
        for name in group['classes']:
            if name in owners:
                raise ValueError(f'Duplicate class mapping: {name}')
            owners[name] = group['name']
    actual = {method(c).rsplit('.', 1)[0] for c in cases}
    if actual != set(owners):
        raise ValueError(f'Unmapped classes: {sorted(actual-set(owners))}; stale classes: {sorted(set(owners)-actual)}')
    collections = [g['collection'] for g in groups if g.get('collection') and g['collection'] not in reviewed_collections]
    if len(set(collections)) != len(collections):
        raise ValueError('A shared collection cannot be split across groups')
    # Convert reviewed fallback weights to seconds using the measured subset's
    # ratio. Never mix raw proxy points and seconds in one scheduling score.
    measured_weight = sum(g['weight'] * sum(n in timings for n in g['classes']) / len(g['classes']) for g in groups)
    scale = sum(timings.values()) / measured_weight if measured_weight and sum(timings.values()) else 1
    costs = {g['name']: (sum(timings.get(n, g['weight'] / len(g['classes']) * scale) for n in g['classes'])
                        if timings else g['weight']) for g in groups}
    shards = [dict(name=name, weight=0, groups=[], classes=[]) for name in integration_labels()]
    for group in sorted(groups, key=lambda g: (-costs[g['name']], g['name'])):
        shard = min(shards, key=lambda s: (s['weight'], s['name']))
        shard['weight'] += costs[group['name']]
        shard['groups'].append(group['name'])
        shard['classes'] += group['classes']
    for shard in shards:
        shard['expectedCases'] = sorted(c for c in cases if method(c).rsplit('.', 1)[0] in shard['classes'])
        shard['methods'] = sorted({method(c) for c in shard['expectedCases']})
        if not shard['methods']:
            raise ValueError('Empty shard')
        shard['filter'] = '|'.join('FullyQualifiedName~' + name + '.' for name in sorted(shard['classes']))
        shard['timingCoverage'] = dict(measuredClasses=sum(n in timings for n in shard['classes']), totalClasses=len(shard['classes']))
        if timings:
            shard['estimatedSeconds'] = shard['weight']
    if Counter(c for s in shards for c in s['expectedCases']) != Counter(cases):
        raise ValueError('Shard coverage differs from discovery')
    return shards


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, default=Path('TestResults/plan.json'))
    parser.add_argument('--manifest', type=Path, default=Path('scripts/ci/integration-groups.json'))
    parser.add_argument('--verify-filters', action='store_true')
    parser.add_argument('--timings', type=Path, default=Path('scripts/ci/timings.json'))
    args = parser.parse_args()
    manifest = json.loads(args.manifest.read_text(encoding='utf-8-sig'))
    if manifest.get('schemaVersion') != 2 or not all(key in manifest for key in ('groups', 'partitionedCollections', 'coLocate', 'fixtureFiles')):
        raise ValueError('Expected version 2 isolation manifest with explicit review constraints')
    groups = manifest['groups']
    validate_isolation(manifest, Path('.'))
    validate_collections(groups, Path('tests/FarmMonitoring.IntegrationTests'))
    integration, unit = discover('Integration'), discover('Unit')
    timing_data = json.loads(args.timings.read_text(encoding='utf-8-sig')) if args.timings.exists() else {}
    if args.timings.exists() and (not isinstance(timing_data, dict) or timing_data.get('schemaVersion') != 1
                                 or not timing_data.get('source') or not isinstance(timing_data.get('classSeconds'), dict)
                                 or not timing_data['classSeconds']):
        raise ValueError('Malformed historical timing manifest')
    shards = partition(groups, integration, manifest.get('partitionedCollections', {}), timing_data.get('classSeconds'))
    if args.verify_filters:
        for shard in shards:
            if Counter(discover('Integration', shard['filter'])) != Counter(shard['expectedCases']):
                raise ValueError('VSTest filter coverage mismatch: ' + shard['name'])
    plan = dict(shards=shards, unitMethods=sorted({method(c) for c in unit}), unitExpectedCases=sorted(unit),
                timingSource=timing_data.get('source', 'Reviewed source weights; no historical timings'),
                benchmark=timing_data.get('benchmark'),
                costUnit='historical-test-seconds' if timing_data.get('classSeconds') else 'source-weight')
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(plan, indent=2), encoding='utf-8')
    if os.environ.get('GITHUB_OUTPUT'):
        with open(os.environ['GITHUB_OUTPUT'], 'a', encoding='utf-8') as output:
            output.write('matrix=' + json.dumps({'shard': [s['name'] for s in shards]}) + '\n')
            output.write(f'max-parallel={len(shards)}\n')
    print(json.dumps({s['name']: len(s['expectedCases']) for s in shards}))
    print(f'Unit: {len(unit)}; integration: {len(integration)}; no tests executed')


if __name__ == '__main__':
    main()
