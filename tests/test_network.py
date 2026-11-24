import json
import socket
import subprocess
from types import SimpleNamespace
from unittest.mock import Mock

import pytest

from gateway.http import HttpError
from gateway import network


def settings():
    return SimpleNamespace(sensor_interface='ap0', sensor_ip='10.42.0.1', sensor_subnet='10.42.0.0/24',
                           tello_interface='drone0', tello_ip='192.168.10.7',
                           wan_interface='usb0', wan_ip='10.9.0.3', backend_url='https://backend.example')


def resolver(*args):
    return [(socket.AF_INET, socket.SOCK_STREAM, 6, '', ('203.0.113.5', 0))]


def runner(command, **kwargs):
    addresses = {'ap0': '10.42.0.1', 'drone0': '192.168.10.7', 'usb0': '10.9.0.3'}
    if 'address' in command:
        data = [{'addr_info': [{'family': 'inet', 'local': addresses[command[-1]]}]}]
    else:
        source = command[-1]
        data = [{'dev': next(k for k, v in addresses.items() if v == source), 'prefsrc': source}]
    return SimpleNamespace(stdout=json.dumps(data))


def test_diagnose_uses_configured_addresses_without_aircraft_commands():
    backend = Mock()
    run = Mock(side_effect=runner)
    result = network.diagnose(settings(), backend, run=run, resolve=resolver)
    assert all(result[role]['status'] == 'OK' for role in ('sensor', 'tello', 'wan', 'backend'))
    assert result['launchConnectivity'] == 'AVAILABLE'
    assert any(call.args[0] == ['ip', '-j', '-4', 'route', 'get', '10.42.0.2', 'from', '10.42.0.1']
               for call in run.call_args_list)
    backend.heartbeat.assert_called_once_with()


@pytest.mark.parametrize('failure,status', [('missing', 'INTERFACE_UNAVAILABLE'),
                                           ('dhcp', 'ADDRESS_MISSING'), ('route', 'ROUTE_MISMATCH')])
def test_wan_failure_preserves_sensor_diagnostic_and_blocks_launch(failure, status):
    def run(command, **kwargs):
        if ('usb0' in command and 'address' in command):
            if failure == 'missing':
                raise subprocess.CalledProcessError(1, command)
            if failure == 'dhcp':
                return SimpleNamespace(stdout='[{"addr_info": []}]')
        if failure == 'route' and command[-1] == '10.9.0.3':
            return SimpleNamespace(stdout='[{"dev":"drone0","prefsrc":"10.9.0.3"}]')
        return runner(command, **kwargs)
    backend = Mock()
    result = network.diagnose(settings(), backend, run=run, resolve=resolver)
    assert result['sensor']['status'] == 'OK'
    assert result['wan']['status'] == status
    assert result['backend']['status'] == 'NOT_CHECKED'
    assert result['launchConnectivity'] == 'BLOCKED'
    backend.heartbeat.assert_not_called()


def test_dns_failure_is_reported_without_sending_credentials():
    backend = Mock()
    result = network.diagnose(settings(), backend, run=runner, resolve=Mock(side_effect=socket.gaierror()))
    assert result['wan']['status'] == 'DNS_UNAVAILABLE'
    backend.heartbeat.assert_not_called()


@pytest.mark.parametrize('error,status', [(HttpError(401), 'HTTP_401'),
                                       (TimeoutError('secret body must not leak'), 'UNREACHABLE'),
                                       (ValueError('secret body must not leak'), 'INVALID_RESPONSE')])
def test_backend_failure_is_distinguished_from_routes_without_leaking_secrets(error, status):
    backend = Mock()
    backend.heartbeat.side_effect = error
    result = network.diagnose(settings(), backend, run=runner, resolve=resolver)
    assert result['wan']['status'] == 'OK'
    assert result['backend']['status'] == status
    assert result['launchConnectivity'] == 'BLOCKED'
    assert 'secret' not in json.dumps(result)
