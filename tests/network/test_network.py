import json
import socket
import subprocess
import time
from types import SimpleNamespace
from unittest.mock import Mock

import pytest

from gateway.network.http import HttpError
from gateway.network import routing as network


def settings():
    return SimpleNamespace(sensor_interface='ap0', sensor_ip='10.42.0.1', sensor_subnet='10.42.0.0/24',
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
    assert all(result[role]['status'] == 'OK' for role in ('sensor', 'wan', 'backend'))
    assert result['groundConnectivity'] == 'AVAILABLE'
    assert result['aircraft']['status'] == 'AIRCRAFT_CONTROLLER_NOT_CONFIGURED'
    assert result['launchConnectivity'] == 'BLOCKED'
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
    assert result['groundConnectivity'] == 'BLOCKED'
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


def test_numeric_sensor_route_checks_share_http_deadline(monkeypatch):
    now = [100.0]
    monkeypatch.setattr(time, 'monotonic', lambda: now[0])
    monkeypatch.setattr(network.socket, 'getaddrinfo', Mock(side_effect=AssertionError('numeric IP needs no DNS')))
    def route(destination, interface, source, *, timeout):
        assert (destination, interface, source) == ('192.168.4.2', 'ap0', '192.168.4.1')
        assert timeout == pytest.approx(0.4)
        now[0] += 0.25
    monkeypatch.setattr(network, 'check_route', route)
    def request(client, *args, **kwargs):
        assert client.timeout == pytest.approx(0.15)
        return {'success': True}
    monkeypatch.setattr(network.HttpClient, 'request', request)
    client = network.RoutedHttp('ap0', '192.168.4.1', timeout=0.4)
    assert client.request('GET', 'http://192.168.4.2/api/node/info') == {'success': True}
    assert client.timeout == 0.4


def test_sensor_rssi_matches_registered_ip_to_station_mac_only():
    calls = []
    def run(command, **kwargs):
        calls.append(command)
        assert 0 < kwargs['timeout'] <= 0.5
        if command[0] == 'ip':
            return SimpleNamespace(stdout='[{"dst":"192.168.4.2","lladdr":"aa:bb:cc:dd:ee:ff"}]')
        return SimpleNamespace(stdout='Station 11:22:33:44:55:66 (on ap0)\n\tsignal: -30 dBm\n'
                               'Station aa:bb:cc:dd:ee:ff (on ap0)\n\tsignal: -82 [-82] dBm\n')
    assert network.read_sensor_rssi('ap0', '192.168.4.2', run=run) == -82
    assert calls == [['ip', '-j', 'neigh', 'show', 'to', '192.168.4.2', 'dev', 'ap0'],
                     ['iw', 'dev', 'ap0', 'station', 'dump']]


@pytest.mark.parametrize('output', ['[]', 'not JSON', '[{"lladdr":"bad"}]',
                                    '[{"dst":"192.168.4.3","lladdr":"aa:bb:cc:dd:ee:ff"}]'])
def test_sensor_rssi_unknown_if_neighbor_identity_unavailable(output):
    run = Mock(return_value=SimpleNamespace(stdout=output))
    assert network.read_sensor_rssi('ap0', '192.168.4.2', run=run) is None
    assert run.call_count == 1


def test_sensor_rssi_missing_linux_tools_is_unknown():
    assert network.read_sensor_rssi('ap0', '192.168.4.2', run=Mock(side_effect=FileNotFoundError())) is None


def test_offline_http_rejects_before_dns_or_connection(monkeypatch):
    resolve = Mock(side_effect=AssertionError('offline must not resolve'))
    request = Mock(side_effect=AssertionError('offline must not connect'))
    monkeypatch.setattr(network.socket, 'getaddrinfo', resolve)
    monkeypatch.setattr(network.HttpClient, 'request', request)
    with pytest.raises(network.UnsentError, match='offline'):
        network.RoutedHttp(None, None).request('POST', 'https://backend.example/api/launch',
                                              headers={'X-Device-Token': 'private'})
    resolve.assert_not_called()
    request.assert_not_called()


def test_offline_diagnose_keeps_ground_collection_without_backend_dns():
    cfg = settings()
    cfg.network_profile = 'sensor_offline'
    cfg.wan_interface = cfg.wan_ip = None
    backend, resolve = Mock(), Mock(side_effect=AssertionError('offline must not resolve'))
    def run(command, **kwargs):
        if command[0] == 'iw':
            return SimpleNamespace(stdout='Interface ap0\n\twiphy 2\n' if 'dev' in command else
                                   'Supported interface modes:\n\t * managed\n\t * AP\n')
        return runner(command, **kwargs)
    result = network.diagnose(cfg, backend, run=run, resolve=resolve)
    assert result['sensor']['status'] == 'OK'
    assert result['groundConnectivity'] == 'AVAILABLE'
    assert result['aircraft']['status'] == 'AIRCRAFT_CONTROLLER_NOT_CONFIGURED'
    assert result['wan']['status'] == 'OFFLINE' and result['launchConnectivity'] == 'BLOCKED'
    backend.heartbeat.assert_not_called()
    resolve.assert_not_called()


def test_offline_diagnose_blocks_ground_readiness_when_ap_unavailable():
    cfg = settings()
    cfg.network_profile = 'sensor_offline'
    cfg.wan_interface = cfg.wan_ip = None
    def unavailable(command, **kwargs):
        if command[0] == 'iw':
            raise OSError('iw not installed')
        return runner(command, **kwargs)
    result = network.diagnose(cfg, Mock(), run=unavailable, resolve=resolver)
    assert result['sensor']['status'] == 'OK'
    assert result['sensorAp']['status'] == 'AP_DIAGNOSTIC_UNAVAILABLE'
    assert result['groundConnectivity'] == 'BLOCKED'
    assert result['launchConnectivity'] == 'BLOCKED'


@pytest.mark.parametrize('modes,status', [('* managed\n * AP\n', 'OK'),
                                         ('* managed\n * AP/VLAN\n', 'AP_UNSUPPORTED')])
def test_ap_capability_uses_configured_interfaces_own_phy(modes, status):
    run = Mock(side_effect=[SimpleNamespace(stdout='Interface sensor7\n\twiphy 3\n'),
                           SimpleNamespace(stdout='Supported interface modes:\n '+modes)])
    result = network.ap_capability('sensor7', run=run)
    assert result['status'] == status and result['phy'] == 'phy3'
    assert [call.args[0] for call in run.call_args_list] == [
        ['iw', 'dev', 'sensor7', 'info'], ['iw', 'phy', 'phy3', 'info']]


def test_ap_driver_errors_are_actionable():
    result = network.ap_capability('sensor7', run=Mock(side_effect=FileNotFoundError()))
    assert result['status'] == 'AP_DIAGNOSTIC_UNAVAILABLE'
    assert 'driver' in result['hint']
