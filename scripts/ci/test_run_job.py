import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
import run_job
import collect


class RunnerTests(unittest.TestCase):
    def test_build_failure_retains_exit_and_never_runs_tests(self):
        with tempfile.TemporaryDirectory() as directory:
            previous = Path.cwd()
            try:
                os.chdir(directory)
                with patch('sys.argv', ['run_job.py', 'unit']), patch('run_job.subprocess.run') as command:
                    command.side_effect = [None, subprocess.CalledProcessError(7, 'build')]
                    self.assertEqual(run_job.main(), 7)
                    self.assertEqual(command.call_count, 2)
                status = json.loads(Path('TestResults/unit/status.json').read_text())
                self.assertEqual(status['phases']['build'], 'failure')
                self.assertEqual(status['phases']['test'], 'not-run')
                self.assertGreaterEqual(status['phaseSeconds']['build'], 0)
            finally:
                os.chdir(previous)

    def test_shard_discovery_mismatch_fails_before_execution(self):
        with tempfile.TemporaryDirectory() as directory:
            previous = Path.cwd()
            try:
                os.chdir(directory)
                Path('TestResults').mkdir()
                Path('TestResults/plan.json').write_text(json.dumps({'shards': [dict(name='integration-1', filter='F', expectedCases=['A'])]}))
                with patch('sys.argv', ['run_job.py', 'integration-1']), patch('run_job.subprocess.run') as command, patch('run_job.discover', return_value=['B']):
                    self.assertEqual(run_job.main(), 1)
                    self.assertEqual(command.call_count, 2)
                status = json.loads(Path('TestResults/integration-1/status.json').read_text())
                self.assertEqual(status['phases']['discovery'], 'failure')
                self.assertEqual(status['phases']['test'], 'not-run')
            finally:
                os.chdir(previous)

    def test_sixth_shard_and_cache_hit(self):
        with tempfile.TemporaryDirectory() as directory:
            previous = Path.cwd()
            try:
                os.chdir(directory)
                Path('TestResults').mkdir()
                Path('TestResults/plan.json').write_text(json.dumps({'shards': [dict(
                    name='integration-6', filter='F', expectedCases=['A', 'A'])]}))
                with patch('sys.argv', ['run_job.py', 'integration-6']), patch('run_job.subprocess.run'), \
                     patch('run_job.discover', return_value=['A', 'A']), patch.dict(os.environ, {'NUGET_CACHE_HIT': 'true'}):
                    self.assertEqual(run_job.main(), 0)
                status = json.loads(Path('TestResults/integration-6/status.json').read_text())
                self.assertIs(status['cacheHit'], True)
                self.assertEqual(set(status['phaseSeconds']), {'restore', 'build', 'discovery', 'test'})
            finally:
                os.chdir(previous)

    def test_collector_handles_missing_plan_and_current_attempt_only(self):
        with tempfile.TemporaryDirectory() as directory:
            previous = Path.cwd()
            try:
                os.chdir(directory)
                for attempt in (1, 2):
                    source = Path(f'TestResults/downloads/backend-tests-integration-6-{attempt}')
                    source.mkdir(parents=True)
                    (source / 'results.trx').write_text(str(attempt))
                with patch.dict(os.environ, {'GITHUB_RUN_ATTEMPT': '2'}):
                    collect.main()
                self.assertEqual(Path('TestResults/reports/integration-6/results.trx').read_text(), '2')
                self.assertFalse(Path('TestResults/plan.json').exists())
            finally:
                os.chdir(previous)

    def test_artifact_layout_preserves_label_and_plan(self):
        with tempfile.TemporaryDirectory() as directory:
            previous = Path.cwd()
            try:
                os.chdir(directory)
                source = Path('TestResults/downloads/backend-tests-unit-2')
                source.mkdir(parents=True)
                (source/'results.trx').write_text('fixture')
                plan = Path('TestResults/downloads/backend-plan-2')
                plan.mkdir()
                (plan/'plan.json').write_text('{}')
                with patch.dict(os.environ, {'GITHUB_RUN_ATTEMPT': '2'}):
                    collect.main()
                self.assertEqual(Path('TestResults/reports/unit/results.trx').read_text(), 'fixture')
                self.assertTrue(Path('TestResults/plan.json').exists())
            finally:
                os.chdir(previous)


if __name__ == '__main__':
    unittest.main()
