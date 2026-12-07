import copy
import json
from pathlib import Path
from unittest.mock import Mock

import pytest

from gateway.sensors.collection import SensorClient
from gateway.sensors.manifest import validate_manifest, version


def fixture():
    return json.loads((Path(__file__).parents[1] / 'fixtures/esp8266-driver-manifest.json').read_text('utf-8'))


def test_real_registry_manifest_preserves_static_fields_only():
    raw = fixture()
    result = validate_manifest(raw, 'ESP8266', '1.1.0')
    assert result['drivers'][1]['driverCode'] == 'SOIL_MOISTURE'
    assert result['drivers'][0]['configurationSchema'] == raw['drivers'][0]['configurationSchema']
    assert 'health' not in result['drivers'][0] and 'configured' not in result['drivers'][0]
    assert 'success' not in result and result['demoMode'] is False
    assert 'health' in raw['drivers'][0]  # Never mutate caller payload.
    assert version('1.10.0') > version('1.9.0')


@pytest.mark.parametrize('change', [
    lambda x: x.update(boardType='ESP32'),
    lambda x: x.update(firmwareVersion='1.0.0'),
    lambda x: x.update(firmwareVersion='01.1.0'),
    lambda x: x.update(schemaVersion=True),
    lambda x: x.update(success=False),
    lambda x: x.update(token='secret'),
    lambda x: x.update(drivers=[]),
    lambda x: x['drivers'].append(copy.deepcopy(x['drivers'][0])),
    lambda x: x['drivers'][0].update(supportedBoardTypes=['OTHER']),
    lambda x: x['drivers'][0].update(configurationSchema={'type': 'object', '$ref': 'https://example.test'}),
    lambda x: x['drivers'][0]['configurationSchema']['properties']['pin'].update(default=99),
    lambda x: x['drivers'][0]['configurationSchema'].update(default={}),
    lambda x: x['drivers'][0].update(displayName='x\0'),
    lambda x: x['drivers'][0].update(displayName='x' * 70000),
    lambda x: x['drivers'][0].update(pinConstraints={'wrong': [4]}),
    lambda x: x['drivers'][0]['configurationSchema'].update(description='x' * 1001),
    lambda x: x['drivers'][0].update(configurationSchema={'type': 'object', 'required': []}),
    lambda x: x['drivers'][0]['measurements'].append(copy.deepcopy(x['drivers'][0]['measurements'][0])),
])
def test_invalid_manifest_rejected(change):
    raw = fixture(); change(raw)
    with pytest.raises(ValueError):
        validate_manifest(raw, 'ESP8266', '1.1.0')


def test_client_checks_info_scope_and_firmware_before_manifest():
    node = dict(deviceCode='node', token='private-token', farmId=1, zoneId=2,
                ip='127.0.0.1', boardType='ESP8266', firmwareVersion='1.1.0')
    info = dict(success=True, deviceCode='node', farmId=1, zoneId=2, pendingRecords=0, firmwareVersion='1.1.0')
    http = Mock(); http.request.side_effect = [info, fixture()]
    client = SensorClient(node, http)
    assert client.drivers()['boardType'] == 'ESP8266'
    assert [x.args[1] for x in http.request.call_args_list] == ['http://127.0.0.1/api/node/info', 'http://127.0.0.1/api/node/drivers']
    assert all(x.kwargs['headers']['X-Device-Token'] == 'private-token' for x in http.request.call_args_list)
    http.reset_mock(); http.request.side_effect = [{**info, 'zoneId': 9}]
    with pytest.raises(ValueError): client.drivers()
    assert http.request.call_count == 1


def test_manifest_has_separate_bounded_response_budget_restored_after_error():
    node = dict(deviceCode='node', token='private-token', farmId=1, zoneId=2,
                ip='127.0.0.1', boardType='ESP8266', firmwareVersion='1.1.0')
    http = Mock(timeout=2, max_response=12288)
    budgets = []
    def exchange(method, url, **kwargs):
        budgets.append(http.max_response)
        if url.endswith('/info'):
            return dict(success=True, deviceCode='node', farmId=1, zoneId=2, pendingRecords=0, firmwareVersion='1.1.0')
        raise OSError('response interrupted')
    http.request.side_effect = exchange
    with pytest.raises(OSError): SensorClient(node, http).drivers()
    assert budgets == [12288, 65536]
    assert http.max_response == 12288
