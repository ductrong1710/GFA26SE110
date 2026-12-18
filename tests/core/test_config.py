import json
from pathlib import Path

import pytest

from gateway.core.config import Settings


def config_file(tmp_path, monkeypatch, **changes):
    values = json.loads((Path(__file__).parents[2] / 'config/gateway.example.json').read_text())
    values.update(changes)
    monkeypatch.setenv('GATEWAY_API_KEY', 'test-api-key')
    monkeypatch.setenv('SENSOR_001_TOKEN', 'test-node-token')
    path = tmp_path / 'gateway.json'
    path.write_text(json.dumps(values))
    return path


@pytest.fixture(autouse=True)
def isolate_project_env(tmp_path, monkeypatch):
    monkeypatch.setattr('gateway.core.config.__file__', str(tmp_path / 'gateway' / 'core' / 'config.py'))


def test_environment_file_loads_before_settings_and_process_environment_wins(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch)
    (tmp_path / '.env').write_text('GPS_ENABLED=true\nGPS_SOURCE=UAV\nGPS_BAUD_RATE=19200\n'
                                 'GPS_MIN_SATELLITES=5\nWIFI_STABLE_SECONDS=7\nDRY_RUN=true\n')
    monkeypatch.setenv('GPS_BAUD_RATE', '9600')
    cfg = Settings.load(path)
    assert cfg.gps.enabled and cfg.gps.source == 'UAV' and cfg.gps.baud == 9600
    assert cfg.gps.min_satellites == 5 and cfg.wifi.stable_seconds == 7
    assert cfg.dry_run
    assert 'test-api-key' not in repr(cfg) and 'test-node-token' not in repr(cfg)
    assert 'GPS_SOURCE' not in __import__('os').environ


def test_defaults_are_conservative(tmp_path, monkeypatch):
    cfg = Settings.load(config_file(tmp_path, monkeypatch))
    assert cfg.dry_run and cfg.ground_test
    assert cfg.gps.max_hdop == 4 and cfg.gps.max_age_s == 3
    assert cfg.gps.min_satellites == 4 and cfg.gps.require_3d_fix
    assert cfg.navigation.collection_radius_m == 15


def test_two_wlan_examples_and_manual_source_override(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch)
    cfg = Settings.load(path)
    assert cfg.network_profile == 'full_online'
    assert (cfg.wan_interface, cfg.wan_ip) == ('wlan0', 'auto')
    assert (cfg.sensor_interface, cfg.sensor_ip, cfg.sensor_subnet) == ('wlan1', '192.168.4.1', '192.168.4.0/24')
    assert cfg.setup_gateway_ssid == 'UAV_GATEWAY'
    example = Path(__file__).parents[2] / '.env.example'
    (tmp_path / '.env').write_bytes(example.read_bytes())
    assert Settings.load(path).wan_ip == 'auto'
    monkeypatch.setenv('ESP_SETUP_GATEWAY_SSID', 'Actual sensor AP')
    monkeypatch.setenv('WAN_IP', '10.0.1.5')
    cfg = Settings.load(path)
    assert cfg.wan_ip == '10.0.1.5'
    assert cfg.setup_gateway_ssid == 'Actual sensor AP'
    monkeypatch.setenv('WAN_IP', '192.168.4.5')
    with pytest.raises(ValueError, match='network source'):
        Settings.load(path)


def test_project_environment_then_adjacent_file_precedence(tmp_path, monkeypatch):
    import gateway.core.config
    project = tmp_path / 'project'
    (project / 'gateway' / 'core').mkdir(parents=True)
    monkeypatch.setattr(gateway.core.config, '__file__', str(project / 'gateway' / 'core' / 'config.py'))
    (project / '.env').write_text('GPS_BAUD_RATE=19200\nGPS_SOURCE=UAV_LINK\n')
    (tmp_path / '.env').write_text('GPS_BAUD_RATE=9600\n')
    cfg = Settings.load(config_file(tmp_path, monkeypatch))
    assert cfg.gps.baud == 9600 and cfg.gps.source == 'UAV_LINK'


def test_dry_run_defaults_true_for_existing_json(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch)
    values = json.loads(path.read_text())
    values.pop('dry_run')
    path.write_text(json.dumps(values))
    assert Settings.load(path).dry_run


@pytest.mark.parametrize('key,value', [('TARGET_RADIUS_METERS', '16'), ('TARGET_RADIUS_METERS', '0'),
                                     ('GPS_ERROR_BUDGET_METERS', 'nan'), ('USE_GPS_ALTITUDE', 'true'),
                                     ('DRY_RUN', 'maybe')])
def test_invalid_navigation_and_boolean_overrides_fail(tmp_path, monkeypatch, key, value):
    path = config_file(tmp_path, monkeypatch)
    monkeypatch.setenv(key, value)
    with pytest.raises(ValueError):
        Settings.load(path)


def test_derived_radius_and_explicit_smaller_radius(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch, navigation={'wifi_reliable_range_m': 50})
    assert Settings.load(path).navigation.collection_radius_m == 25
    monkeypatch.setenv('TARGET_RADIUS_METERS', '10')
    assert Settings.load(path).navigation.collection_radius_m == 10


def test_shared_sensor_wan_requires_matching_interface_and_address(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch, network_profile='shared_infrastructure',
                       wan_interface='wlan1', wan_ip='192.168.4.1')
    assert Settings.load(path).sensor_interface == Settings.load(path).wan_interface
    for changes in ({'wan_interface': 'wlan0'}, {'wan_ip': '192.168.4.2'}):
        changes['network_profile'] = 'shared_infrastructure'
        path = config_file(tmp_path, monkeypatch, **changes)
        with pytest.raises(ValueError):
            Settings.load(path)


def test_environment_secrets_support_literal_quotes_without_shell_evaluation(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch)
    monkeypatch.delenv('GATEWAY_API_KEY')
    (tmp_path / '.env').write_text('GATEWAY_API_KEY="literal-$HOME-token" # private\n')
    assert Settings.load(path).api_key == 'literal-$HOME-token'


def test_bad_environment_syntax_does_not_expose_secret(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch)
    (tmp_path / '.env').write_text('GATEWAY_API_KEY="private-secret\n')
    with pytest.raises(ValueError) as error:
        Settings.load(path)
    assert 'private-secret' not in str(error.value)


@pytest.mark.parametrize('profile,interface,address', [
    ('sensor_offline', None, None),
    ('full_online', 'usb0', '10.9.0.2'),
    ('shared_infrastructure', 'wlan1', '192.168.4.1'),
])
def test_explicit_network_profiles(tmp_path, monkeypatch, profile, interface, address):
    cfg = Settings.load(config_file(tmp_path, monkeypatch, network_profile=profile,
                                   wan_interface=interface, wan_ip=address))
    assert cfg.network_profile == profile
    assert cfg.wan_interface == interface and cfg.wan_ip == address


@pytest.mark.parametrize('changes', [
    {'network_profile': 'full_online', 'wan_interface': 'wlan1', 'wan_ip': 'auto'},
    {'network_profile': 'sensor_offline', 'wan_interface': None, 'wan_ip': 'auto'},
    {'network_profile': 'shared_infrastructure', 'wan_interface': 'wlan1', 'wan_ip': 'auto'},
    {'network_profile': 'full_online', 'wan_interface': 'wlan1', 'wan_ip': '192.168.4.1'},
    {'network_profile': 'two_interface_offline', 'wan_interface': 'usb0', 'wan_ip': '10.9.0.2'},
    {'network_profile': 'two_interface_offline', 'wan_interface': None, 'wan_ip': '10.9.0.2'},
    {'network_profile': 'shared_infrastructure', 'wan_interface': 'usb0', 'wan_ip': '10.9.0.2'},
    {'network_profile': 'shared_infrastructure', 'wan_interface': 'wlan1', 'wan_ip': '192.168.4.2'},
    {'network_profile': 'unknown'},
])
def test_network_profile_mismatch_rejected(tmp_path, monkeypatch, changes):
    with pytest.raises(ValueError):
        Settings.load(config_file(tmp_path, monkeypatch, **changes))


def test_legacy_profile_inferred(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch, wan_interface='wlan1', wan_ip='192.168.4.1')
    values = json.loads(path.read_text())
    values.pop('network_profile', None)
    path.write_text(json.dumps(values))
    assert Settings.load(path).network_profile == 'shared_infrastructure'


def test_udp_environment_secret_and_sensor_binding(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch)
    for key, value in {'GPS_ENABLED': 'true', 'GPS_TRANSPORT': 'udp', 'GPS_SOURCE': 'UAV_LINK',
                       'GPS_DEVICE_ID': 'UAV-GPS-02', 'GPS_SECRET_ENV': 'TEST_GPS_KEY',
                       'TEST_GPS_KEY': 'unique-peripheral-secret-32-characters',
                       'GPS_BIND_HOST': '192.168.4.1', 'GPS_UDP_PORT': '5006'}.items():
        monkeypatch.setenv(key, value)
    cfg = Settings.load(path)
    assert cfg.gps.transport == 'udp' and cfg.gps.device_id == 'UAV-GPS-02'
    assert cfg.gps.udp_port == 5006 and cfg.gps.interface == cfg.sensor_interface
    assert cfg.gps.source_subnet == cfg.sensor_subnet
    assert cfg.gps.shared_secret == 'unique-peripheral-secret-32-characters'
    assert cfg.gps.shared_secret not in repr(cfg)


@pytest.mark.parametrize('changes', [
    {'source': 'GATEWAY'}, {'bind_host': '0.0.0.0'}, {'bind_host': '127.0.0.1'},
    {'bind_host': '192.168.4.2'}, {'device_id': ''}, {'udp_port': 80},
])
def test_enabled_udp_rejects_unsafe_configuration(tmp_path, monkeypatch, changes):
    monkeypatch.setenv('GPS_SHARED_SECRET', 'a-test-secret-with-at-least-32-bytes')
    gps = {'enabled': True, 'source': 'UAV_LINK', 'transport': 'udp', **changes}
    with pytest.raises(ValueError):
        Settings.load(config_file(tmp_path, monkeypatch, gps=gps))


@pytest.mark.parametrize('secret', ['', 'too-short', 'a' * 31 + '\n'])
def test_enabled_udp_requires_valid_secret(tmp_path, monkeypatch, secret):
    monkeypatch.setenv('GPS_SHARED_SECRET', secret)
    with pytest.raises(ValueError):
        Settings.load(config_file(tmp_path, monkeypatch,
                                  gps={'enabled': True, 'source': 'UAV_LINK', 'transport': 'udp'}))


def test_disabled_udp_does_not_require_secret(tmp_path, monkeypatch):
    monkeypatch.delenv('GPS_SHARED_SECRET', raising=False)
    cfg = Settings.load(config_file(tmp_path, monkeypatch,
                                   gps={'enabled': False, 'source': 'UAV_LINK', 'transport': 'udp'}))
    assert cfg.gps.shared_secret == ''


@pytest.mark.parametrize('profile,wan_interface,wan_ip', [
    ('sensor_offline', None, None), ('full_online', 'wlan0', '192.168.10.2'),
])
def test_ground_configuration_needs_no_aircraft_fields(tmp_path, monkeypatch, profile, wan_interface, wan_ip):
    path = config_file(tmp_path, monkeypatch, network_profile=profile,
                       wan_interface=wan_interface, wan_ip=wan_ip)
    values = json.loads(path.read_text())
    for key in ('tello_interface', 'tello_ip', 'battery_min'):
        values.pop(key, None)
    path.write_text(json.dumps(values))
    cfg = Settings.load(path)
    assert cfg.wan_interface == wan_interface and cfg.wan_ip == wan_ip


def test_legacy_aircraft_settings_are_discarded_with_deprecation(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch, network_profile='two_interface_offline',
                       wan_interface=None, wan_ip=None,
                       tello_interface='wlan1', tello_ip='not-an-address', battery_min=0)
    with pytest.warns(DeprecationWarning, match='deprecated'):
        cfg = Settings.load(path)
    assert cfg.network_profile == 'sensor_offline'
    assert cfg.wan_interface is None


def test_sensor_network_does_not_reserve_old_aircraft_subnet(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch, network_profile='sensor_offline',
                       wan_interface=None, wan_ip=None,
                       sensor_ip='192.168.10.1', sensor_subnet='192.168.10.0/24')
    assert Settings.load(path).sensor_ip == '192.168.10.1'


def test_legacy_gps_controller_settings_are_ignored(tmp_path, monkeypatch):
    path = config_file(tmp_path, monkeypatch,
                       gps={'max_radius_m': 5, 'sample_count': 3, 'max_steps': 20})
    with pytest.warns(DeprecationWarning, match='GPS flight correction was removed'):
        cfg = Settings.load(path)
    assert not hasattr(cfg.gps, 'max_steps')
    assert not cfg.gps.enabled


def test_ground_collection_is_opt_in_online_and_does_not_require_uav(tmp_path, monkeypatch):
    assert not Settings.load(config_file(tmp_path, monkeypatch)).ground_collection_enabled
    path = config_file(tmp_path, monkeypatch, ground_collection_enabled=True, uav_id=None,
                       network_profile='shared_infrastructure', wan_interface='wlan1', wan_ip='192.168.4.1')
    settings = Settings.load(path)
    assert settings.ground_collection_enabled and settings.uav_id is None
    assert settings.ground_test and settings.dry_run and not settings.offline_collection_enabled
    monkeypatch.setenv('OFFLINE_COLLECTION_ENABLED', 'true')
    with pytest.raises(ValueError, match='online authority'):
        Settings.load(path)


def test_ground_collection_rejects_offline_network_profile(tmp_path, monkeypatch):
    with pytest.raises(ValueError, match='online network'):
        Settings.load(config_file(tmp_path, monkeypatch, ground_collection_enabled=True,
                                  network_profile='sensor_offline', wan_interface=None, wan_ip=None))
