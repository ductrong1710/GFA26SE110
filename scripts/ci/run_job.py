"""Run one CI test job, preserving the native exit code and phase evidence."""
import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import subprocess
import sys
import time
from collections import Counter
from shards import discover
from config import expected_labels


def now():
    return datetime.now(timezone.utc).isoformat()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('label', choices=expected_labels())
    args = parser.parse_args()
    output = Path('TestResults') / args.label
    output.mkdir(parents=True, exist_ok=True)
    status = dict(job=os.environ.get('GITHUB_JOB', 'local'), label=args.label,
                  startUtc=now(), endUtc=now(), githubSha=os.environ.get('GITHUB_SHA', 'local'),
                  attempt=int(os.environ.get('GITHUB_RUN_ATTEMPT', '1')), exitCode=1,
                  phases=dict(restore='not-run', build='not-run', migration='skipped',
                              discovery='skipped' if args.label == 'unit' else 'not-run', test='not-run'),
                  phaseSeconds={}, cacheHit={'true': True, 'false': False}.get(os.environ.get('NUGET_CACHE_HIT', '').lower()))
    project_name = 'Unit' if args.label == 'unit' else 'Integration'
    project = f'tests/FarmMonitoring.{project_name}Tests'
    phase = 'restore'
    started = time.monotonic()
    try:
        for phase, command in [('restore', ['dotnet', 'restore', project]),
                               ('build', ['dotnet', 'build', project, '-c', 'Release', '--no-restore'])]:
            started = time.monotonic()
            subprocess.run(command, check=True)
            status['phaseSeconds'][phase] = time.monotonic() - started
            status['phases'][phase] = 'success'
        command = ['dotnet', 'test', project, '-c', 'Release', '--no-build', '--no-restore',
                   '--logger', 'trx;LogFileName=results.trx', '--results-directory', str(output)]
        if args.label != 'unit':
            phase = 'discovery'
            started = time.monotonic()
            plan = json.loads(Path('TestResults/plan.json').read_text(encoding='utf-8-sig'))
            shard = next(s for s in plan['shards'] if s['name'] == args.label)
            if Counter(discover('Integration', shard['filter'])) != Counter(shard['expectedCases']):
                raise ValueError('Local discovery does not match the build job plan')
            command += ['--filter', shard['filter']]
            status['phaseSeconds'][phase] = time.monotonic() - started
            status['phases'][phase] = 'success'
        phase = 'test'
        started = time.monotonic()
        subprocess.run(command, check=True)
        status['phaseSeconds'][phase] = time.monotonic() - started
        status['phases']['test'] = 'success'
        status['exitCode'] = 0
    except subprocess.CalledProcessError as error:
        status['phases'][phase] = 'failure'
        status['exitCode'] = error.returncode or 1
    except Exception as error:
        status['phases'][phase] = 'failure'
        print(f'{phase}: {error}', file=sys.stderr)
    finally:
        if status['phases'][phase] == 'failure':
            status['phaseSeconds'][phase] = time.monotonic() - started
        status['endUtc'] = now()
        (output / 'status.json').write_text(json.dumps(status, indent=2), encoding='utf-8')
    return status['exitCode']


if __name__ == '__main__':
    sys.exit(main())
