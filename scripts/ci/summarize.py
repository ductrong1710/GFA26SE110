"""Fail-closed CI TRX aggregation using only the Python standard library."""
import argparse
from collections import Counter
from datetime import datetime, timedelta
import html
import json
import math
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET
from config import expected_labels


DEFAULT_LABELS = expected_labels()


def escape(value):
    return html.escape(str(value)).replace('|', '&#124;').replace('\n', '<br>')


def utc(value):
    result = datetime.fromisoformat(value.replace('Z', '+00:00'))
    if result.utcoffset() != timedelta(0):
        raise ValueError('timestamps must include UTC offset')
    return result


def duration(value):
    match = re.fullmatch(r'(?:(\d+)\.)?(\d+):(\d{2}):(\d{2}(?:\.\d+)?)', value)
    if not match:
        raise ValueError(f'invalid TRX duration: {value}')
    days, hours, minutes, seconds = match.groups()
    if int(minutes) > 59 or float(seconds) >= 60:
        raise ValueError(f'invalid TRX duration: {value}')
    return int(days or 0) * 86400 + int(hours) * 3600 + int(minutes) * 60 + float(seconds)


def read_report(path, label, errors):
    root = ET.parse(path).getroot()
    # Strip the namespace once; TRX versions use different namespace URIs.
    for node in root.iter():
        node.tag = node.tag.split('}')[-1]
    if root.tag != 'TestRun':
        raise ValueError('not a TRX TestRun')
    definitions = {}
    for definition in root.findall('./TestDefinitions/UnitTest'):
        method = definition.find('TestMethod')
        if method is not None:
            class_name = method.get('className', '').split(',')[0]
            definitions[definition.get('id')] = class_name + '.' + method.get('name', '')
    summary = root.find('ResultSummary')
    counters = root.find('./ResultSummary/Counters')
    if summary is None or counters is None:
        raise ValueError('missing ResultSummary/Counters')
    if summary.get('outcome') != 'Completed':
        errors.append(f'{label}: run outcome {summary.get("outcome")}')
    cases = []
    execution_ids = set()
    identities = set()
    results = root.find('Results')
    if results is None:
        raise ValueError('missing Results')

    def visit(node, inherited_method=None):
        method = definitions.get(node.get('testId'), inherited_method)
        children = node.findall('./InnerResults/UnitTestResult')
        if children:
            if node.get('outcome') != 'Passed':
                errors.append(f'{label}: theory parent {method}: {node.get("outcome")}')
            for child in children:
                visit(child, method)
            return
        name, outcome = node.get('testName'), node.get('outcome')
        execution = node.get('executionId')
        if not method or not name or not execution or not outcome:
            raise ValueError('test result missing method definition, name, executionId or outcome')
        identity = (node.get('testId'), method, name)
        if execution in execution_ids or identity in identities:
            errors.append(f'{label}: duplicate result {method}: {name}')
        execution_ids.add(execution)
        identities.add(identity)
        if outcome != 'Passed':
            errors.append(f'{label}: {method}: {name}: {outcome}')
        message = node.findtext('./Output/ErrorInfo/Message', '')
        if message:
            errors.append(f'{label}: {method}: {message}')
        cases.append(dict(label=label, method=method, name=name, outcome=outcome,
                          seconds=duration(node.get('duration', '00:00:00'))))

    for node in results.findall('UnitTestResult'):
        visit(node)
    if not cases:
        errors.append(f'{label}: no test cases reported')
    counts = Counter(case['outcome'] for case in cases)
    for key, observed in [('total', len(cases)), ('passed', counts['Passed']),
                          ('failed', counts['Failed']), ('notExecuted', counts['NotExecuted']),
                          ('aborted', counts['Aborted'])]:
        actual = int(counters.get(key, '0'))
        if actual != observed:
            errors.append(f'{label}: counter {key}={actual}, observed leaf cases={observed}')
    for info in root.findall('./ResultSummary/RunInfos/RunInfo'):
        if info.get('outcome') != 'Passed':
            errors.append(f'{label}: runner {info.get("outcome")}: {info.findtext("Text", "")}')
    return cases


def aggregate(results, expected, plan=None, needs=None):
    errors, cases, statuses = [], [], {}
    reports = list(results.rglob('*.trx')) if results.exists() else []
    status_files = list(results.rglob('status.json')) if results.exists() else []
    used_reports, used_status = set(), set()
    for label in expected:
        matching = [path for path in reports if path.parent.name == label]
        matching_status = [path for path in status_files if path.parent.name == label]
        used_reports.update(matching)
        used_status.update(matching_status)
        if len(matching) != 1:
            errors.append(f'{label}: expected one TRX report, found {len(matching)} (missing or duplicate reports)')
        else:
            try:
                cases.extend(read_report(matching[0], label, errors))
            except (OSError, ValueError, ET.ParseError) as error:
                errors.append(f'{label}: malformed report: {error}')
        if len(matching_status) != 1:
            errors.append(f'{label}: expected one status.json, found {len(matching_status)}')
            continue
        try:
            status = json.loads(matching_status[0].read_text(encoding='utf-8-sig'))
            if status['label'] != label or not status['job'] or not status['githubSha']:
                raise ValueError('invalid job, label or githubSha')
            if type(status['attempt']) is not int or status['attempt'] < 1:
                raise ValueError('attempt must be a positive integer')
            start, end = utc(status['startUtc']), utc(status['endUtc'])
            if end < start:
                raise ValueError('endUtc precedes startUtc')
            if type(status['exitCode']) is not int or status['exitCode'] != 0:
                errors.append(f'{label}: exitCode {status["exitCode"]}')
            phase_seconds = status.get('phaseSeconds', {})
            if not isinstance(phase_seconds, dict) or any(type(v) not in (int, float) or not math.isfinite(v) or v < 0
                                                        for v in phase_seconds.values()):
                raise ValueError('invalid phaseSeconds')
            if status.get('cacheHit') is not None and type(status['cacheHit']) is not bool:
                raise ValueError('cacheHit must be boolean or null')
            if status['phases'].get('discovery', 'skipped') not in ('success', 'skipped'):
                errors.append(f'{label}: discovery phase {status["phases"]["discovery"]}')
            for phase in ('restore', 'build', 'migration', 'test'):
                value = status['phases'][phase]
                if value != 'success' and not (phase == 'migration' and value == 'skipped'):
                    errors.append(f'{label}: {phase} phase {value}')
            statuses[label] = dict(start=start, end=end, seconds=(end-start).total_seconds(),
                                   sha=status['githubSha'], attempt=status['attempt'],
                                   phaseSeconds=status.get('phaseSeconds', {}), cacheHit=status.get('cacheHit'))
        except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
            errors.append(f'{label}: malformed status: {error}')
    for path in sorted(set(reports) - used_reports | set(status_files) - used_status):
        errors.append(f'unexpected report/status: {path.relative_to(results)}')
    if len({(item['sha'], item['attempt']) for item in statuses.values()}) > 1:
        errors.append('status artifacts have inconsistent githubSha/attempt')
    owners = {}
    for case in cases:
        method, label = case['method'], case['label']
        if method in owners and owners[method] != label:
            errors.append(f'duplicate method across shards: {method}')
        owners[method] = label
    if plan is not None:
        try:
            entries = [dict(name='unit', methods=plan['unitMethods'],
                            expectedCases=plan.get('unitExpectedCases')), *plan['shards']]
            if Counter(entry['name'] for entry in entries) != Counter(expected):
                errors.append('plan labels differ from expected labels')
            for entry in entries:
                label, methods = entry['name'], entry['methods']
                if not isinstance(methods, list) or not methods or any(not isinstance(m, str) for m in methods):
                    raise ValueError(f'{label}: invalid planned methods')
                if len(set(methods)) != len(methods):
                    errors.append(f'{label}: duplicate planned methods')
                observed = {case['method'] for case in cases if case['label'] == label}
                for method in sorted(set(methods) - observed):
                    errors.append(f'{label}: missing planned method {method}')
                for method in sorted(observed - set(methods)):
                    errors.append(f'{label}: unexpected method {method}')
                if entry.get('expectedCases') is not None:
                    observed_cases = Counter(c['name'] for c in cases if c['label'] == label)
                    if observed_cases != Counter(entry['expectedCases']):
                        errors.append(f'{label}: incomplete or unexpected planned test cases')
        except (KeyError, TypeError, ValueError, AttributeError) as error:
            errors.append(f'malformed discovery plan: {error}')
    if needs is not None:
        if not isinstance(needs, dict) or not needs:
            errors.append('malformed or empty GitHub needs status')
        else:
            for job, status in needs.items():
                if not isinstance(status, dict) or status.get('result') != 'success':
                    errors.append(f'GitHub job {job}: {status}')

    lines = ['## Backend Test Report', '',
             '| Suite | Total | Passed | Failed | Skipped / NotExecuted | Aborted | Other |',
             '|---|---:|---:|---:|---:|---:|---:|']
    for title, subset in [('Unit', [c for c in cases if c['label'] == 'unit']),
                          ('Integration', [c for c in cases if c['label'] != 'unit']), ('Total', cases)]:
        counts = Counter(c['outcome'] for c in subset)
        passed, failed = counts['Passed'], counts['Failed']
        skipped, aborted = counts['NotExecuted'] + counts['Skipped'], counts['Aborted']
        other = len(subset) - passed - failed - skipped - aborted
        lines.append(f'| {title} | {len(subset)} | {passed} | {failed} | {skipped} | {aborted} | {other} |')
    lines += ['', 'TRX NotExecuted does not distinguish skipped from not executed; counts use leaf cases.',
              '', '### Job elapsed times', '', '| Job | Elapsed |', '|---|---:|']
    for label in expected:
        elapsed = f'{statuses[label]["seconds"]:.3f} s' if label in statuses else 'Unavailable'
        lines.append(f'| {escape(label)} | {elapsed} |')
    if statuses:
        span = (max(s['end'] for s in statuses.values()) - min(s['start'] for s in statuses.values())).total_seconds()
        lines += ['', f'Overall observed span: **{span:.3f} s** (available job start/end timestamps).']
        shards = {k: v for k, v in statuses.items() if k != 'unit'}
        if shards:
            slowest = max(shards, key=lambda k: shards[k]['seconds'])
            lines.append(f'Slowest shard: **{escape(slowest)}**, {shards[slowest]["seconds"]:.3f} s.')
    lines += ['', '### Phase and shard balance', '',
              '| Job | Cases | Restore | Build | Discovery | Test phase | TRX case sum | NuGet cache hit |',
              '|---|---:|---:|---:|---:|---:|---:|---|']
    case_seconds = Counter()
    class_seconds = Counter()
    for case in cases:
        case_seconds[case['label']] += case['seconds']
        class_seconds[case['method'].rsplit('.', 1)[0]] += case['seconds']
    for label in expected:
        status = statuses.get(label, {})
        phases = status.get('phaseSeconds', {})
        times = [f'{phases[p]:.3f} s' if isinstance(phases, dict) and type(phases.get(p)) in (int, float)
                 else 'Unavailable' for p in ('restore', 'build', 'discovery', 'test')]
        cache = {True: 'hit', False: 'miss', None: 'Unavailable'}.get(status.get('cacheHit'), 'Unavailable')
        actual_text = f'{case_seconds[label]:.3f} s' if label in case_seconds else 'Unavailable'
        count = sum(case['label'] == label for case in cases)
        lines.append(f'| {escape(label)} | {count} | ' + ' | '.join(times) + f' | {actual_text} | {cache} |')
    integration_times = [case_seconds[label] for label in expected if label != 'unit' and label in case_seconds]
    if integration_times and sum(integration_times):
        average = sum(integration_times) / len(integration_times)
        lines += ['', f'Observed integration TRX balance: max/mean **{max(integration_times)/average:.3f}**, '
                  f'min **{min(integration_times):.3f} s**, max **{max(integration_times):.3f} s**. '
                  'Case sums can include parallel execution and are not wall time; missing shards are excluded.']
    if isinstance(plan, dict) and isinstance(plan.get('shards'), list):
        lines += ['', '| Shard | Estimated test seconds | Actual TRX case sum | Actual / estimate |',
                  '|---|---:|---:|---:|']
        for shard in plan['shards']:
            if not isinstance(shard, dict):
                continue
            name, estimate = shard.get('name', ''), shard.get('estimatedSeconds')
            actual = case_seconds.get(name)
            valid = type(estimate) in (int, float) and estimate > 0
            estimate_text = f'{estimate:.3f} s' if valid else 'Unavailable (no seconds estimate)'
            actual_text = f'{actual:.3f} s' if actual is not None else 'Unavailable'
            ratio = f'{actual/estimate:.3f}' if valid and actual is not None else 'Unavailable'
            lines.append(f'| {escape(name)} | {estimate_text} | {actual_text} | {ratio} |')
        benchmark = plan.get('benchmark')
        if isinstance(benchmark, dict):
            job_seconds, test_seconds = benchmark.get('jobSeconds', {}), benchmark.get('integrationTestSeconds', {})
            if (isinstance(job_seconds, dict) and isinstance(test_seconds, dict) and test_seconds
                    and all(type(v) in (int, float) and math.isfinite(v) and v >= 0
                            for v in [*job_seconds.values(), *test_seconds.values()])
                    and all(name in job_seconds and job_seconds[name] >= seconds for name, seconds in test_seconds.items())):
                overhead = sum(job_seconds[name]-seconds for name, seconds in test_seconds.items()) / len(test_seconds)
                fixed = sum(seconds for name, seconds in job_seconds.items() if name not in test_seconds)
                estimated = (sum(test_seconds.values()) + overhead * len(plan['shards']) + fixed) / 60
                lines += ['', f'Illustrative estimated runner minutes: **{estimated:.3f}**. '
                          f'Assumptions: baseline summed console test time stays {sum(test_seconds.values()):.3f} s; '
                          f'each of {len(plan["shards"])} integration jobs adds the historical mean non-test overhead '
                          f'of {overhead:.3f} s; other jobs retain {fixed:.3f} s in total. '
                          'This failed-baseline scenario assumes comparable execution, fixture overhead and cache behavior; '
                          'it is not a measured Stage A result or a billing estimate. TRX class sums are not substituted for wall time.']
    lines += ['', '### Top 10 slowest classes (TRX case duration sum)', '', '| Class | Duration |', '|---|---:|']
    for name, seconds in class_seconds.most_common(10):
        lines.append(f'| {escape(name)} | {seconds:.3f} s |')
    lines += ['', 'Reference benchmark: **1149 s wall time**, **419 unit / 577 integration cases**. '
              'This historical reference is not a coverage expectation; current discovery defines coverage.',
              '', '### Top 20 slowest test cases', '', '| Job | Class and method | Case | Duration | Outcome |',
              '|---|---|---|---:|---|']
    for case in sorted(cases, key=lambda c: c['seconds'], reverse=True)[:20]:
        lines.append(f'| {escape(case["label"])} | {escape(case["method"])} | {escape(case["name"])} | '
                     f'{case["seconds"]:.3f} s | {escape(case["outcome"])} |')
    lines += ['', '### Errors and completeness', '']
    lines += [f'- {escape(error)}' for error in errors] if errors else [
        'Artifact completeness and supplied needs checks passed. Job lifecycle evidence is evaluated separately when provided.']
    return '\n'.join(lines) + '\n', bool(errors)


def job_lifecycle(jobs):
    if not isinstance(jobs, list) or not jobs:
        raise ValueError('expected a nonempty jobs array')
    lines = ['', '### GitHub job lifecycle (current attempt)', '',
             '| Job | Conclusion | Actual job wall | Non-successful steps |', '|---|---|---:|---|']
    intervals, failed, incomplete = [], False, False
    for job in jobs:
        conclusion = job.get('conclusion') or job['status']
        current_aggregator = job.get('name') == 'Backend CI result' and job.get('status') == 'in_progress'
        steps = ', '.join(f'{s["name"]}: {s.get("conclusion")}' for s in job.get('steps', [])
                          if s.get('conclusion') not in ('success', None))
        elapsed = 'Unavailable (unfinished or missing timestamps)'
        if job.get('started_at') and job.get('completed_at'):
            start, end = utc(job['started_at']), utc(job['completed_at'])
            if end < start:
                raise ValueError('job completed before it started')
            intervals.append((start, end))
            elapsed = f'{(end-start).total_seconds():.3f} s'
        else:
            incomplete = True
            if not current_aggregator:
                failed = True
        if conclusion != 'success' and not current_aggregator:
            failed = True
        lines.append(f'| {escape(job["name"])} | {escape(conclusion)} | {elapsed} | {escape(steps)} |')
    if intervals:
        seconds = sum((end-start).total_seconds() for start, end in intervals)
        wall = (max(end for _, end in intervals)-min(start for start, _ in intervals)).total_seconds()
        qualifier = 'partial snapshot; unfinished jobs excluded' if incomplete else 'completed jobs'
        lines += ['', f'Observed workflow job span: **{wall:.3f} s** ({qualifier}).',
                  f'Total runner minutes: **{seconds/60:.3f}** (sum of actual job durations; {qualifier}; not billed minutes).',
                  f'Wall/reference ratio: **{wall/1149:.3f}** versus 1149 s; compare only equivalent workloads.']
    lines += ['', 'Failure evidence: TRX failures, discovery coverage errors, and job conclusions are reported separately. '
              'Only explicit timed_out/cancelled conclusions establish job timeout/cancellation. '
              'A failed PostgreSQL startup or migration step is setup evidence; absent TRX alone does not establish database initialization failure.']
    if incomplete:
        lines.append('Job lifecycle metadata is incomplete. Only the currently running Backend CI result job may be unfinished without failing this check.')
    return '\n'.join(lines) + '\n', failed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--results', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--expected', default=','.join(DEFAULT_LABELS))
    parser.add_argument('--plan', type=Path)
    parser.add_argument('--needs', help='GitHub needs JSON literal or path')
    parser.add_argument('--jobs', type=Path, help='Current-attempt GitHub job metadata')
    args = parser.parse_args()
    try:
        expected = args.expected.split(',')
        if not all(expected) or len(set(expected)) != len(expected):
            raise ValueError('expected labels must be nonempty and unique')
        missing_plan = args.plan is not None and not args.plan.exists()
        plan = json.loads(args.plan.read_text(encoding='utf-8-sig')) if args.plan and not missing_plan else None
        needs = None
        if args.needs:
            source = args.needs if args.needs.lstrip().startswith('{') else Path(args.needs).read_text(encoding='utf-8-sig')
            needs = json.loads(source)
        markdown, failed = aggregate(args.results, expected, plan, needs)
        if missing_plan:
            markdown += '\nMissing discovery plan; coverage cannot be verified.\n'
            failed = True
        if args.jobs:
            try:
                jobs = json.loads(args.jobs.read_text(encoding='utf-8-sig'))
                lifecycle, jobs_failed = job_lifecycle(jobs)
                markdown += lifecycle
                failed |= jobs_failed
            except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
                markdown += f'\nJob lifecycle metadata unavailable: {escape(error)}\n'
                failed = True
    except (OSError, ValueError, TypeError) as error:
        markdown, failed = f'## Backend Test Report\n\nAggregation failed: {escape(error)}\n', True
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(markdown, encoding='utf-8')
    return int(failed)


if __name__ == '__main__':
    sys.exit(main())
