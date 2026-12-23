"""Read deployment settings and secrets without logging their values."""
from dataclasses import dataclass, field
from ipaddress import IPv4Address, IPv4Network
import json
import math
import os
from pathlib import Path
import re
import warnings
from urllib.parse import urlsplit
from gateway.navigation.gps import GpsSettings
from gateway.sensors.collection import WifiSettings


def _environment(config_path):
    """Read literal .env values; never execute shell expansions or mutate the process."""
    env = {}
    paths = (Path(__file__).resolve().parents[2] / '.env', config_path.resolve().parent / '.env')
    for path in dict.fromkeys(paths):
        if not path.exists():
            continue
        for number, raw in enumerate(path.read_text(encoding='utf-8-sig').splitlines(), 1):
            line = raw.strip()
            if not line or line.startswith('#'):
                continue
            match = re.fullmatch(r'(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)', line)
            if not match:
                raise ValueError(f'invalid environment file syntax at line {number}')
            key, value = match.groups()
            if value.startswith(('"', "'")):
                quote = value[0]
                end = value.find(quote, 1)
                if end < 0 or (value[end+1:].strip() and not value[end+1:].strip().startswith('#')):
                    raise ValueError(f'invalid environment file syntax at line {number}')
                value = value[1:end]
            else:
                value = re.split(r'\s+#', value, maxsplit=1)[0].strip()
            env[key] = value
    return env | dict(os.environ)


def _boolean(value):
    if value.lower() not in ('true', 'false'):
        raise ValueError('expected true or false')
    return value.lower() == 'true'


def _overrides(values, env, fields):
    for name, (field_name, convert) in fields.items():
        if name in env:
            try:
                values[field_name] = convert(env[name])
            except (TypeError, ValueError):
                raise ValueError('invalid configuration environment variable ' + name) from None
    return values


@dataclass(frozen=True)
class NavigationSettings:
    collection_radius_m: float | None = None
    gps_error_budget_m: float = 15.
    wifi_reliable_range_m: float = 40.
    safety_margin_m: float = 10.
    use_gps_altitude: bool = False

    def __post_init__(self):
        if self.use_gps_altitude is not False:
            raise ValueError('USE_GPS_ALTITUDE must remain false; aircraft altitude control is not configured')
        for value in (self.gps_error_budget_m, self.wifi_reliable_range_m, self.safety_margin_m):
            if type(value) not in (int, float) or not math.isfinite(value) or value <= 0:
                raise ValueError('navigation distance budgets must be finite and positive')
        available = self.wifi_reliable_range_m - self.gps_error_budget_m - self.safety_margin_m
        radius = available if self.collection_radius_m is None else self.collection_radius_m
        if type(radius) not in (int, float) or not math.isfinite(radius) or not 0 < radius <= available:
            raise ValueError('target radius must be positive and <= WiFi range - GPS error - safety margin')
        object.__setattr__(self, 'collection_radius_m', radius)


@dataclass(frozen=True)
class Settings:
    data_dir: Path
    backend_url: str
    gateway_code: str
    gateway_id: int
    uav_id: int | None
    sensor_interface: str
    sensor_ip: str
    sensor_subnet: str
    wan_interface: str | None
    wan_ip: str | None
    ground_test: bool
    media_contract_enabled: bool
    db_max_bytes: int
    video_max_bytes: int
    min_free_bytes: int
    api_key: str = field(repr=False)
    trusted_nodes: tuple = field(repr=False)
    gps: GpsSettings = field(default_factory=GpsSettings)
    wifi: WifiSettings = field(default_factory=WifiSettings)
    navigation: NavigationSettings = field(default_factory=NavigationSettings)
    dry_run: bool = True
    network_profile: str = 'full_online'
    driver_catalog_enabled: bool = False
    provisioning_enabled: bool = False
    managed_setup_enabled: bool = False
    setup_gateway_ssid: str | None = field(default=None, repr=False)
    setup_gateway_password: str | None = field(default=None, repr=False)
    installation_ground_test_enabled: bool = False
    ground_collection_enabled: bool = False
    offline_collection_enabled: bool = False
    camera_enabled: bool = False
    camera_executable: str = 'rpicam-vid'
    camera_width: int = 1280
    camera_height: int = 720
    camera_fps: int = 24
    camera_bitrate: int = 4000000
    collection_targets_refresh_seconds: int = 30
    esp_wireless_pairing: bool = False

    @classmethod
    def load(cls,path, *, preparing=False):
        env = _environment(Path(path))
        values = json.loads(Path(path).read_text(encoding="utf-8"))
        if not isinstance(values,dict):
            raise ValueError("configuration must be an object")
        for key in ('tello_interface', 'tello_ip', 'battery_min'):
            if key in values or key.upper() in env:
                warnings.warn(key + ' is deprecated and ignored; no aircraft controller is configured',
                              DeprecationWarning, stacklevel=2)
                values.pop(key, None)
        _overrides(values, env, {
            'GROUND_TEST_MODE': ('ground_test', _boolean), 'DRY_RUN': ('dry_run', _boolean),
            'DRIVER_CATALOG_ENABLED': ('driver_catalog_enabled', _boolean),
            'PROVISIONING_ENABLED': ('provisioning_enabled', _boolean),
            'MANAGED_SETUP_ENABLED': ('managed_setup_enabled', _boolean),
            'ESP_WIRELESS_PAIRING': ('esp_wireless_pairing', _boolean),
            'INSTALLATION_GROUND_TEST_ENABLED': ('installation_ground_test_enabled', _boolean),
            'GROUND_COLLECTION_ENABLED': ('ground_collection_enabled', _boolean),
            'OFFLINE_COLLECTION_ENABLED': ('offline_collection_enabled', _boolean),
            'CAMERA_ENABLED': ('camera_enabled', _boolean),
            'CAMERA_EXECUTABLE': ('camera_executable', str),
            **{name.upper(): (name,int) for name in ('camera_width','camera_height','camera_fps','camera_bitrate')},
            'COLLECTION_TARGETS_REFRESH_SECONDS': ('collection_targets_refresh_seconds', int),
            'NETWORK_PROFILE': ('network_profile', str),
            **{name.upper(): (name, str) for name in ('sensor_interface', 'sensor_ip', 'sensor_subnet')},
            'WAN_INTERFACE': ('wan_interface', lambda value: value or None),
            'WAN_IP': ('wan_ip', lambda value: value or None),
        })
        root = urlsplit(values["backend_url"])
        if root.scheme != "https" or not root.hostname or root.username or root.password or root.query or root.fragment or root.path not in ("","/"):
            raise ValueError("use the HTTPS backend origin")
        pairing_file = values.pop('pairing_file', None)
        auto = values.pop('auto_discovery_enabled', False)
        if type(auto) is not bool or (auto and not pairing_file):
            raise ValueError('Invalid discovery profile')
        discovering = waiting = False
        if pairing_file and not env.get('GATEWAY_API_KEY'):
            from gateway.backend.pairing import pairing_identity
            identity = pairing_identity(Path(values['data_dir']).resolve(), Path(pairing_file),
                                        values['backend_url'], discover=auto)
            if identity is None:
                if any(values.get(field) is not None for field in ('gateway_id', 'gateway_code', 'uav_id')):
                    raise ValueError('Auto discovery requires an unassigned Pi')
                discovering = True
                identity = {'gatewayId': None, 'gatewayCode': None}
            for field, name in (('gateway_id', 'gatewayId'), ('gateway_code', 'gatewayCode')):
                if values.get(field) is not None and values[field] != identity[name]:
                    raise ValueError('Pairing conflicts with configured gateway')
                values[field] = identity[name]
            if identity.get('paired'):
                env['GATEWAY_API_KEY'] = identity['apiKey']
            elif preparing:
                waiting = True
            else:
                raise ValueError('Pi pairing awaits administrator approval')
        values.setdefault('ground_collection_enabled', False)
        values.setdefault('uav_id', None)
        installation = values.setdefault('installation_ground_test_enabled', False)
        if values['uav_id'] is None and not (values['ground_collection_enabled'] or installation):
            raise ValueError('uav_id required unless ground collection is enabled or installation testing is selected')
        for key in ("gateway_id","min_free_bytes","video_max_bytes","db_max_bytes") + (() if values['uav_id'] is None else ('uav_id',)):
            if key == 'gateway_id' and discovering:
                continue
            if type(values[key]) is not int or values[key] < 1:
                raise ValueError("invalid configuration field " + key)
        if not discovering and (not isinstance(values["gateway_code"], str) or not re.fullmatch(r"[!-~]{1,100}", values["gateway_code"])):
            raise ValueError("invalid gateway code")
        interfaces = [values.get(k+"_interface") for k in ("sensor","wan")]
        profile = values.setdefault('network_profile',
            'sensor_offline' if interfaces[1] is None and values.get('wan_ip') is None else
            'shared_infrastructure' if interfaces[0] == interfaces[1] else 'full_online')
        if profile == 'two_interface_offline':
            warnings.warn('two_interface_offline is deprecated; use sensor_offline',
                          DeprecationWarning, stacklevel=2)
            profile = values['network_profile'] = 'sensor_offline'
        if profile not in ('full_online', 'sensor_offline', 'shared_infrastructure'):
            raise ValueError('invalid network_profile')
        offline = profile == 'sensor_offline'
        if offline and discovering:
            raise ValueError('Auto discovery requires an online network profile')
        if offline and values['ground_collection_enabled']:
            raise ValueError('ground collection requires an online network profile')
        if offline:
            if interfaces[1] is not None or values.get('wan_ip') is not None:
                raise ValueError('offline profile requires null WAN interface and address')
            values['wan_interface'] = values['wan_ip'] = None
        elif interfaces[1] is None or values.get('wan_ip') is None:
            raise ValueError('online profile requires a WAN interface and address')
        if profile == 'full_online' and interfaces[0] == interfaces[1]:
            raise ValueError('full_online requires separate sensor and WAN interfaces')
        if profile == 'shared_infrastructure' and (interfaces[0] != interfaces[1] or
                                                   values['sensor_ip'] != values['wan_ip']):
            raise ValueError('shared_infrastructure requires the same sensor/WAN interface and address')
        if not all(isinstance(i, str) and re.fullmatch(r"[a-zA-Z0-9_.-]{1,15}",i)
                   for i in (interfaces[:1] if offline else interfaces)):
            raise ValueError("invalid network interface")
        sensor_net = IPv4Network(values["sensor_subnet"])
        sensor = IPv4Address(values['sensor_ip'])
        auto_wan = values['wan_ip'] == 'auto'
        if auto_wan and profile != 'full_online':
            raise ValueError('automatic WAN address requires full_online')
        # Resolve on each request so a late DHCP lease or renewal needs no restart.
        wan = None if offline or auto_wan else IPv4Address(values['wan_ip'])
        if (sensor not in sensor_net or
                (wan is not None and wan in sensor_net and interfaces[0] != interfaces[1])
                or sensor in (sensor_net.network_address,sensor_net.broadcast_address)
                or wan in (sensor_net.network_address,sensor_net.broadcast_address)):
            raise ValueError("network source address mismatch")
        values.setdefault('dry_run', True)
        values.setdefault('driver_catalog_enabled', False)
        values.setdefault('provisioning_enabled', False)
        values.setdefault('managed_setup_enabled', False)
        values.setdefault('esp_wireless_pairing', False)
        values['setup_gateway_ssid'] = env.get('ESP_SETUP_GATEWAY_SSID', values.get('setup_gateway_ssid'))
        values['setup_gateway_password'] = env.get('ESP_SETUP_GATEWAY_PASSWORD')
        values.setdefault('offline_collection_enabled', False)
        if values['ground_collection_enabled'] and values['offline_collection_enabled']:
            raise ValueError('ground collection requires online authority; disable offline collection')
        values.setdefault('camera_enabled',False)
        from gateway.video.camera import CameraProvider
        CameraProvider(**{key.removeprefix('camera_'):values[key] for key in ('camera_executable','camera_width','camera_height','camera_fps','camera_bitrate') if key in values})
        if type(values['camera_enabled']) is not bool: raise ValueError('Invalid camera_enabled')
        refresh = values.setdefault('collection_targets_refresh_seconds', 30)
        if type(refresh) is not int or not 1 <= refresh <= 300:
            raise ValueError('collection_targets_refresh_seconds must be 1..300')
        for key in ("esp_wireless_pairing","installation_ground_test_enabled","managed_setup_enabled","media_contract_enabled","ground_test", "dry_run", "driver_catalog_enabled", "provisioning_enabled", "offline_collection_enabled", "ground_collection_enabled"):
            if type(values[key]) is not bool:
                raise ValueError("invalid boolean " + key)
        def secret(key):
            value = env.get(key)
            if not value or not value.isascii() or any(ord(c)<33 or ord(c)>126 for c in value):
                raise ValueError("missing or invalid secret environment variable " + key)
            return value
        if values['esp_wireless_pairing'] and (not values['managed_setup_enabled'] or
                profile != 'full_online' or interfaces != ['wlan0', 'wlan1'] or
                sensor_net.overlaps(IPv4Network('192.168.8.0/24'))):
            raise ValueError('wireless ESP setup requires managed setup, wlan0 AP, wlan1 WAN and a free link subnet')
        if values['managed_setup_enabled'] and not (values['provisioning_enabled'] and values['driver_catalog_enabled']):
            raise ValueError('managed setup requires signed provisioning and driver catalog')
        trusted = []
        if installation and (offline or values['ground_collection_enabled'] or values['offline_collection_enabled']
                             or not values['provisioning_enabled'] or not values['driver_catalog_enabled']):
            raise ValueError('installation ground testing requires online provisioning and catalog without operational collection')
        catalog_sources = set()
        for node in values["trusted_nodes"]:
            name = node["token_env"]
            if not re.fullmatch(r"[A-Z][A-Z0-9_]*",name):
                raise ValueError("invalid token environment variable name")
            entry = {k:node[k] for k in ("deviceCode","farmId","zoneId")} | {"token":secret(name)}
            if values['ground_collection_enabled'] or values['driver_catalog_enabled'] or values['provisioning_enabled'] or values['offline_collection_enabled'] or 'sourceGatewayId' in node or 'boardType' in node:
                source, board = node.get('sourceGatewayId'), node.get('boardType')
                if (type(source) is not int or not 1 <= source <= 2147483647 or
                        source == values['gateway_id'] or source in catalog_sources or
                        not isinstance(board, str) or not re.fullmatch('[A-Z][A-Z0-9_]{0,63}', board)):
                    raise ValueError('invalid catalog sourceGatewayId/boardType mapping')
                catalog_sources.add(source)
                entry.update(sourceGatewayId=source, boardType=board)
            if values['provisioning_enabled']:
                provision_env = node.get('provisioning_secret_env', '')
                if not re.fullmatch(r'[A-Z][A-Z0-9_]*', provision_env):
                    raise ValueError('invalid provisioning secret environment variable name')
                key = secret(provision_env)
                if not 32 <= len(key) <= 128 or key in (entry['token'], env.get('GATEWAY_API_KEY')) or any(
                        key == other.get('provisioningSecret') or key == other['token'] for other in trusted):
                    raise ValueError('provisioning requires a separate per-node secret of 32..128 characters')
                entry['provisioningSecret'] = key
            trusted.append(entry)
        values["trusted_nodes"] = tuple(trusted)
        values["api_key"] = "" if waiting else secret("GATEWAY_API_KEY")
        if any(n.get('provisioningSecret') == other['token'] for n in trusted for other in trusted):
            raise ValueError('provisioning and collection secrets must differ')
        values["data_dir"] = Path(values["data_dir"]).resolve()
        gps = _overrides(values.get('gps', {}), env, {
            'GPS_ENABLED': ('enabled', _boolean), 'GPS_SOURCE': ('source', str),
            'GPS_TRANSPORT': ('transport', str), 'GPS_BIND_HOST': ('bind_host', str),
            'GPS_UDP_PORT': ('udp_port', int), 'GPS_DEVICE_ID': ('device_id', str),
            'GPS_SECRET_ENV': ('secret_env', str),
            'GPS_HEARTBEAT_TIMEOUT_SECONDS': ('heartbeat_timeout_s', float),
            'GPS_SERIAL_PORT': ('port', str), 'GPS_BAUD_RATE': ('baud', int),
            'GPS_MIN_SATELLITES': ('min_satellites', int),
            'GPS_PREFERRED_SATELLITES': ('preferred_satellites', int),
            'GPS_MIN_FIX_QUALITY': ('min_fix_quality', int),
            'GPS_REQUIRE_3D_FIX': ('require_3d_fix', _boolean),
            'GPS_MAX_HDOP': ('max_hdop', float), 'GPS_PREFERRED_HDOP': ('preferred_hdop', float),
            'GPS_STABLE_SECONDS': ('stable_seconds', float), 'GPS_MAX_AGE_SECONDS': ('max_age_s', float),
            'GPS_FILTER_WINDOW_SIZE': ('filter_window_size', int),
        })
        if 'shared_secret' in gps:
            raise ValueError('GPS shared secret must come from its private environment variable')
        gps['interface'], gps['source_subnet'] = values['sensor_interface'], values['sensor_subnet']
        if gps.get('enabled', False) and gps.get('transport', 'serial') == 'udp':
            name = gps.get('secret_env', 'GPS_SHARED_SECRET')
            if not isinstance(name, str) or not re.fullmatch(r'[A-Z][A-Z0-9_]*', name):
                raise ValueError('invalid GPS secret environment variable name')
            shared_secret = env.get(name, '')
            if not re.fullmatch(r'[!-~]{32,128}', shared_secret):
                raise ValueError('GPS shared secret must contain 32–128 non-whitespace ASCII characters')
            if shared_secret == values['api_key'] or any(shared_secret == node['token'] for node in trusted):
                raise ValueError('GPS must use a separate peripheral secret')
            gps['shared_secret'] = shared_secret
            bind = IPv4Address(gps.get('bind_host', '192.168.4.1'))
            private = any(bind in IPv4Network(net) for net in ('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16'))
            if not private or bind != sensor or not any(sensor_net.subnet_of(IPv4Network(net))
                        for net in ('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16')):
                raise ValueError('UDP GPS bind/subnet must match the private sensor network')
        for key in ('max_radius_m', 'sample_count', 'max_steps'):
            if key in gps:
                warnings.warn('gps.' + key + ' is deprecated and ignored; GPS flight correction was removed',
                              DeprecationWarning, stacklevel=2)
                gps.pop(key)
        values['gps'] = GpsSettings(**gps)
        values['wifi'] = WifiSettings(**_overrides(values.get('wifi', {}), env, {
            'WIFI_STABLE_SECONDS': ('stable_seconds', float),
            'WIFI_TEST_PACKET_COUNT': ('test_packet_count', int),
            'WIFI_MIN_PACKET_SUCCESS_RATE': ('min_packet_success_rate', float),
            'WIFI_DATA_TIMEOUT_SECONDS': ('data_timeout_seconds', float),
            'WIFI_PREFERRED_RSSI_DBM': ('preferred_rssi_dbm', int),
            'WIFI_TARGET_RSSI_DBM': ('target_rssi_dbm', int),
            'WIFI_REFERENCE_RSSI_DBM': ('reference_rssi_dbm', int),
        }))
        values['navigation'] = NavigationSettings(**_overrides(values.get('navigation', {}), env, {
            'TARGET_RADIUS_METERS': ('collection_radius_m', float),
            'GPS_ERROR_BUDGET_METERS': ('gps_error_budget_m', float),
            'WIFI_RELIABLE_RANGE_METERS': ('wifi_reliable_range_m', float),
            'NAVIGATION_SAFETY_MARGIN_METERS': ('safety_margin_m', float),
            'USE_GPS_ALTITUDE': ('use_gps_altitude', _boolean),
        }))
        return cls(**values)
