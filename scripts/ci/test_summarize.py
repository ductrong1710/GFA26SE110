"""Synthetic TRX checks; no application or database tests are executed."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET


class SummaryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.report('unit')
        self.report('integration-1')

    def report(self, label, outcomes=('Passed',), nested=False):
        folder = self.root / label
        folder.mkdir(exist_ok=True)
        status = dict(job=label, label=label, phases=dict(restore='success', build='success',
                      migration='skipped' if label == 'unit' else 'success', test='success'),
                      exitCode=0, startUtc='2026-12-10T00:00:00Z',
                      endUtc='2026-12-10T00:00:10Z', githubSha='abc', attempt=1)
        (folder / 'status.json').write_text(json.dumps(status), encoding='utf-8')
        root = ET.Element('TestRun', xmlns='http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
        definitions = ET.SubElement(root, 'TestDefinitions')
        definition = ET.SubElement(definitions, 'UnitTest', id=label)
        ET.SubElement(definition, 'TestMethod', className='Example.' + label, name='Check')
        results = ET.SubElement(root, 'Results')
        if nested:
            parent = ET.SubElement(results, 'UnitTestResult', testId=label, executionId='parent', outcome='Passed')
            results = ET.SubElement(parent, 'InnerResults')
        for i, outcome in enumerate(outcomes):
            ET.SubElement(results, 'UnitTestResult', testId=label, executionId=f'{label}-{i}',
                          testName=f'Check({i})', outcome=outcome, duration='00:00:01.2500000')
        summary = ET.SubElement(root, 'ResultSummary', outcome='Completed')
        ET.SubElement(summary, 'Counters', total=str(len(outcomes)), passed=str(outcomes.count('Passed')),
                      failed=str(outcomes.count('Failed')), notExecuted=str(outcomes.count('NotExecuted')),
                      aborted=str(outcomes.count('Aborted')))
        ET.ElementTree(root).write(folder / 'results.trx', encoding='utf-8')

    def run_summary(self, *args):
        output = self.root / 'summary.md'
        result = subprocess.run([sys.executable, str(Path(__file__).with_name('summarize.py')),
                                 '--results', str(self.root), '--output', str(output),
                                 '--expected', 'unit,integration-1', *args], capture_output=True, text=True)
        return result.returncode, output.read_text(encoding='utf-8') if output.exists() else result.stderr

    def test_pass_and_timing(self):
        code, text = self.run_summary()
        self.assertEqual(code, 0, text)
        self.assertIn('| Unit | 1 | 1 | 0 | 0 | 0 | 0 |', text)
        self.assertIn('Example.integration-1.Check', text)
        self.assertIn('10.000 s', text)

    def test_unsuccessful_outcomes(self):
        for outcome in ('Failed', 'NotExecuted', 'Aborted', 'Timeout'):
            with self.subTest(outcome=outcome):
                self.report('integration-1', (outcome,))
                code, text = self.run_summary()
                self.assertNotEqual(code, 0, text)
                self.assertIn(outcome, text)

    def test_missing_and_malformed(self):
        path = self.root / 'unit' / 'results.trx'
        path.unlink()
        self.assertNotEqual(self.run_summary()[0], 0)
        path.write_text('<broken', encoding='utf-8')
        self.assertNotEqual(self.run_summary()[0], 0)

    def test_duplicate_result(self):
        path = self.root / 'unit' / 'results.trx'
        text = path.read_text()
        text = text.replace('</Results>', text[text.index('<UnitTestResult'):text.index('</Results>')] + '</Results>')
        path.write_text(text)
        self.assertNotEqual(self.run_summary()[0], 0)

    def test_theory_leaf_cases_are_not_parent_duplicates(self):
        self.report('unit', ('Passed', 'Passed'), nested=True)
        code, text = self.run_summary()
        self.assertEqual(code, 0, text)
        self.assertIn('| Unit | 2 | 2 | 0 | 0 | 0 | 0 |', text)

    def test_status_and_needs_failures(self):
        self.assertNotEqual(self.run_summary('--needs', '{"integration":{"result":"cancelled"}}')[0], 0)
        path = self.root / 'unit' / 'status.json'
        status = json.loads(path.read_text())
        status['phases']['build'] = 'failure'
        path.write_text(json.dumps(status))
        self.assertNotEqual(self.run_summary()[0], 0)

    def test_plan_missing_method(self):
        path = self.root / 'plan.json'
        plan = dict(unitMethods=['Example.unit.Check'], shards=[dict(name='integration-1',
                    methods=['Example.integration-1.Check'])])
        path.write_text(json.dumps(plan))
        self.assertEqual(self.run_summary('--plan', str(path))[0], 0)
        plan['shards'][0]['methods'].append('Example.integration-1.Missing')
        path.write_text(json.dumps(plan))
        self.assertNotEqual(self.run_summary('--plan', str(path))[0], 0)

    def test_counter_mismatch_and_aborted_run(self):
        path = self.root / 'unit' / 'results.trx'
        path.write_text(path.read_text().replace('total="1"', 'total="2"'))
        code, text = self.run_summary()
        self.assertNotEqual(code, 0)
        self.assertIn('counter total', text)
        self.report('unit')
        path.write_text(path.read_text().replace('outcome="Completed"', 'outcome="Aborted"'))
        self.assertNotEqual(self.run_summary()[0], 0)

    def test_missing_status_and_metadata_mismatch(self):
        path = self.root / 'unit' / 'status.json'
        path.unlink()
        self.assertNotEqual(self.run_summary()[0], 0)
        self.report('unit')
        status = json.loads(path.read_text())
        status['attempt'] = 2
        path.write_text(json.dumps(status))
        code, text = self.run_summary()
        self.assertNotEqual(code, 0)
        self.assertIn('inconsistent githubSha/attempt', text)

    def test_exact_planned_case_coverage(self):
        path = self.root / 'plan.json'
        plan = dict(unitMethods=['Example.unit.Check'], unitExpectedCases=['Check(0)', 'Check(1)'],
                    shards=[dict(name='integration-1', methods=['Example.integration-1.Check'])])
        path.write_text(json.dumps(plan))
        code, text = self.run_summary('--plan', str(path))
        self.assertNotEqual(code, 0)
        self.assertIn('planned test cases', text)

    def test_malformed_plan_always_writes_summary(self):
        path = self.root / 'plan.json'
        path.write_text('[]')
        code, text = self.run_summary('--plan', str(path))
        self.assertNotEqual(code, 0)
        self.assertIn('Backend Test Report', text)

    def test_failed_theory_parent_cannot_pass(self):
        self.report('unit', ('Passed', 'Passed'), nested=True)
        path = self.root / 'unit' / 'results.trx'
        path.write_text(path.read_text().replace('executionId="parent" outcome="Passed"',
                                                 'executionId="parent" outcome="Failed"'))
        code, text = self.run_summary()
        self.assertNotEqual(code, 0, text)


if __name__ == '__main__':
    unittest.main()
