"""One source of truth for CI labels, including when discovery artifacts are missing."""
import json
from pathlib import Path


def integration_labels():
    count = json.loads(Path(__file__).with_name('settings.json').read_text(encoding='utf-8-sig'))['integrationShardCount']
    if type(count) is not int or not 1 <= count <= 6:
        raise ValueError('integrationShardCount must be an integer from 1 to 6')
    return [f'integration-{i}' for i in range(1, count + 1)]


def expected_labels():
    return ['unit', *integration_labels()]
