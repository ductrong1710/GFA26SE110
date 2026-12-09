"""Discover current Release tests and partition whole reviewed fixture groups."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re
import subprocess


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


def partition(groups, cases):
    owners = {}
    for group in groups:
        for name in group['classes']:
            if name in owners:
                raise ValueError(f'Duplicate class mapping: {name}')
            owners[name] = group['name']
    actual = {method(c).rsplit('.', 1)[0] for c in cases}
    if actual != set(owners):
        raise ValueError(f'Unmapped classes: {sorted(actual-set(owners))}; stale classes: {sorted(set(owners)-actual)}')
    collections = [g['collection'] for g in groups if g.get('collection')]
    if len(set(collections)) != len(collections):
        raise ValueError('A shared collection cannot be split across groups')
    shards = [dict(name=f'integration-{i}', weight=0, groups=[], classes=[]) for i in range(1, 5)]
    for group in sorted(groups, key=lambda g: (-g['weight'], g['name'])):
        shard = min(shards, key=lambda s: (s['weight'], s['name']))
        shard['weight'] += group['weight']
        shard['groups'].append(group['name'])
        shard['classes'] += group['classes']
    for shard in shards:
        shard['expectedCases'] = sorted(c for c in cases if method(c).rsplit('.', 1)[0] in shard['classes'])
        shard['methods'] = sorted({method(c) for c in shard['expectedCases']})
        if not shard['methods']:
            raise ValueError('Empty shard')
        shard['filter'] = '|'.join('FullyQualifiedName~' + name + '.' for name in sorted(shard['classes']))
    if Counter(c for s in shards for c in s['expectedCases']) != Counter(cases):
        raise ValueError('Shard coverage differs from discovery')
    return shards


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, default=Path('TestResults/plan.json'))
    parser.add_argument('--manifest', type=Path, default=Path('scripts/ci/integration-groups.json'))
    parser.add_argument('--verify-filters', action='store_true')
    args = parser.parse_args()
    groups = json.loads(args.manifest.read_text(encoding='utf-8-sig'))['groups']
    validate_collections(groups, Path('tests/FarmMonitoring.IntegrationTests'))
    integration, unit = discover('Integration'), discover('Unit')
    shards = partition(groups, integration)
    if args.verify_filters:
        for shard in shards:
            if Counter(discover('Integration', shard['filter'])) != Counter(shard['expectedCases']):
                raise ValueError('VSTest filter coverage mismatch: ' + shard['name'])
    plan = dict(shards=shards, unitMethods=sorted({method(c) for c in unit}), unitExpectedCases=sorted(unit))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(plan, indent=2), encoding='utf-8')
    print(json.dumps({s['name']: len(s['expectedCases']) for s in shards}))
    print(f'Unit: {len(unit)}; integration: {len(integration)}; no tests executed')


if __name__ == '__main__':
    main()
