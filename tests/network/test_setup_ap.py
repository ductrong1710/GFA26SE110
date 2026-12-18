"""Run only setup-ap's read-only configuration step. Never invoke nmcli."""
import json
import os
from pathlib import Path
import subprocess
import sys
from unittest.mock import Mock

import pytest

from gateway.backend.bootstrap import publish_setup
from gateway.core.config import Settings


ROOT = Path(__file__).parents[2]


@pytest.fixture
def ap(tmp_path, monkeypatch):
    script = (ROOT / 'scripts/setup-ap.sh').read_text(encoding='utf-8')
    validator = script.split("<<'PY'\n", 1)[1].split('\nPY\n', 1)[0]
    path = tmp_path / 'gateway.json'
    path.write_bytes((ROOT / 'config/gateway.example.json').read_bytes())
    monkeypatch.setattr(sys, 'argv', ['-', str(path)])
    monkeypatch.setattr(os, 'environ', {})
    monkeypatch.setattr('gateway.core.config.__file__', str(tmp_path / 'gateway/core/config.py'))
    monkeypatch.setattr(subprocess, 'check_output', Mock(return_value=b'[]'))
    return compile(validator, 'setup-ap.sh', 'exec')


def test_ap_and_bootstrap_use_same_network_without_exposing_secrets(ap, tmp_path, capsys, monkeypatch):
    env = tmp_path / 'gateway.env'
    env.write_text('ESP_SETUP_GATEWAY_SSID="SmartFarm Pi 1"\nESP_SETUP_GATEWAY_PASSWORD=fixture-password\n'
                   'SENSOR_IP=192.168.7.1\nSENSOR_SUBNET=192.168.7.0/24\nWAN_INTERFACE=wifi0\n'
                   'GATEWAY_API_KEY=fixture-key\nSENSOR_001_TOKEN=fixture-token\n'
                   'PROVISIONING_ENABLED=true\nSENSOR_001_PROVISIONING_SECRET=' + 'a'*32 + '\n')
    exec(ap, {})
    subprocess.check_output.assert_called_once_with(
        ['ip', '-j', '-4', 'address', 'show', 'dev', 'wifi0'], timeout=3)
    assert capsys.readouterr().out.splitlines() == ['wlan1', '192.168.7.1/24', 'SmartFarm Pi 1']
    # systemd supplies gateway.env to the service process.
    for line in env.read_text().splitlines():
        monkeypatch.setenv(*line.replace('"', '').split('=', 1))
    cfg = Settings.load(tmp_path / 'gateway.json')
    backend = Mock(root='/api/device/gateways/1')
    backend.collection_targets.return_value = [dict(sensorNodeCode='SENSOR-001', sensorGatewayId=12,
                                                    sensorNodeId=5, farmId=1, zoneId=1)]
    backend.request.return_value = True
    publish_setup(cfg, backend, 'SENSOR-001')
    payload = backend.request.call_args.args[2]
    assert payload['gatewaySsid'] == 'SmartFarm Pi 1'
    assert payload['gatewayPassword'] == 'fixture-password'
    assert payload['gatewayBaseUrl'] == 'http://192.168.7.1'


@pytest.mark.parametrize('override', [
    'WAN_INTERFACE=wlan1', 'NETWORK_PROFILE=shared_infrastructure', 'ESP_SETUP_GATEWAY_SSID=',
    'ESP_SETUP_GATEWAY_SSID=' + 'a'*33, 'WAN_IP=192.168.4.2',
])
def test_invalid_ap_settings_refused_before_network_changes(ap, tmp_path, override):
    (tmp_path / 'gateway.env').write_text(override)
    with pytest.raises(SystemExit):
        exec(ap, {})
    subprocess.check_output.assert_not_called()


def test_ap_refuses_overlapping_wan_prefix(ap):
    subprocess.check_output.return_value = json.dumps([{'addr_info': [{'local': '192.168.1.6', 'prefixlen': 16}]}])
    with pytest.raises(SystemExit, match='overlap'):
        exec(ap, {})


def test_offline_ap_still_works_without_wan(ap, tmp_path, capsys):
    (tmp_path / 'gateway.env').write_text('NETWORK_PROFILE=sensor_offline\nWAN_INTERFACE=\nWAN_IP=\n')
    exec(ap, {})
    assert capsys.readouterr().out.splitlines() == ['wlan1', '192.168.4.1/24', 'UAV_GATEWAY']
    subprocess.check_output.assert_not_called()
