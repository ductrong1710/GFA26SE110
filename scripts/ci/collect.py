"""Normalize current-attempt artifact directories without merging reports."""
import os
from pathlib import Path
import shutil
from config import expected_labels


def main():
    attempt = os.environ['GITHUB_RUN_ATTEMPT']
    downloads = Path('TestResults/downloads')
    reports = Path('TestResults/reports')
    reports.mkdir(parents=True, exist_ok=True)
    for label in expected_labels():
        source = downloads / f'backend-tests-{label}-{attempt}'
        if source.is_dir():
            shutil.copytree(source, reports / label)
    plan = downloads / f'backend-plan-{attempt}' / 'plan.json'
    if plan.is_file():
        shutil.copyfile(plan, Path('TestResults/plan.json'))


if __name__ == '__main__':
    main()
