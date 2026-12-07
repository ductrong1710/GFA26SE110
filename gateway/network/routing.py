"""Verify actual Linux routing before addressing a device or sending credentials."""
from ipaddress import IPv4Address, IPv4Network
import json
import re
import socket
import subprocess
import time
from urllib.parse import urlsplit

from gateway.network.http import HttpClient, HttpError, UnsentError


def clock_is_synced():
    try:
        result = subprocess.run(['timedatectl','show','-p','NTPSynchronized','--value'],
                                capture_output=True,text=True,timeout=2,check=True)
        return result.stdout.strip() == 'yes'
    except (OSError,subprocess.SubprocessError):
        return False


def check_route(destination, interface, source, run=subprocess.run, *, timeout=3):
    result = run(["ip","-j","-4","route","get",str(IPv4Address(destination)),"from",str(IPv4Address(source))],
                 capture_output=True,text=True,timeout=timeout,check=True)
    routes = json.loads(result.stdout)
    if (len(routes) != 1 or routes[0].get("dev") != interface or
            (routes[0].get("prefsrc") or routes[0].get("from") or routes[0].get("src")) != source):
        raise OSError("kernel route does not match configured interface/source")


def read_sensor_rssi(interface, node_ip, *, run=subprocess.run, timeout=0.5):
    """Read only this AP client's station RSSI; absent Linux/driver support is unknown."""
    deadline = time.monotonic() + timeout
    try:
        address = str(IPv4Address(node_ip))
        result = run(['ip', '-j', 'neigh', 'show', 'to', address, 'dev', interface],
                     capture_output=True, text=True, timeout=timeout, check=True)
        neighbors = json.loads(result.stdout)
        macs = {row['lladdr'].lower() for row in neighbors
                if row.get('dst') == address and isinstance(row.get('lladdr'), str)
                and re.fullmatch(r'(?:[0-9a-fA-F]{2}:){5}[0-9a-fA-F]{2}', row['lladdr'])}
        remaining = deadline - time.monotonic()
        if len(macs) != 1 or remaining <= 0:
            return None
        result = run(['iw', 'dev', interface, 'station', 'dump'],
                     capture_output=True, text=True, timeout=remaining, check=True)
        target = macs.pop()
        station = None
        for line in result.stdout.splitlines():
            match = re.match(r'^Station\s+(\S+)', line)
            if match:
                station = match.group(1).lower()
            signal = re.match(r'^\s*signal:\s*(-?\d+)\b', line)
            if station == target and signal:
                value = int(signal.group(1))
                return value if -120 <= value <= -1 else None
    except (OSError, subprocess.SubprocessError, ValueError, TypeError, KeyError, AttributeError):
        pass
    return None


def ap_capability(interface, *, run=subprocess.run):
    """Read the configured adapter's own PHY; another radio's AP support is irrelevant."""
    result = {'interface': interface, 'status': 'AP_DIAGNOSTIC_UNAVAILABLE'}
    try:
        info = run(['iw', 'dev', interface, 'info'], capture_output=True, text=True, timeout=3, check=True)
        match = re.search(r'^\s*wiphy\s+(\d+)\s*$', info.stdout, re.MULTILINE)
        if not match:
            raise ValueError('missing wireless phy')
        result['phy'] = 'phy' + match.group(1)
        info = run(['iw', 'phy', result['phy'], 'info'], capture_output=True, text=True, timeout=3, check=True)
        supported = bool(re.search(r'^\s*\* AP\s*$', info.stdout, re.MULTILINE))
        result.update(status='OK' if supported else 'AP_UNSUPPORTED',
                      hint='AP capability is not proof of a working AP; verify NetworkManager and client association.'
                           if supported else 'This adapter/driver does not advertise AP mode; use a verified AP-capable adapter.')
    except (OSError, subprocess.SubprocessError, ValueError, TypeError, AttributeError):
        result['hint'] = 'Check iw installation, configured interface and RTL8188EUS driver/firmware support.'
    return result


def diagnose(cfg, backend, *, run=subprocess.run, resolve=socket.getaddrinfo):
    """Ground-only route/heartbeat checks; never opens an aircraft or consumes launch."""
    report = {}
    for role in ('sensor', 'wan'):
        interface, source = getattr(cfg, role+'_interface'), getattr(cfg, role+'_ip')
        entry = report[role] = {'interface': interface, 'source': source, 'status': 'OK'}
        if role == 'wan' and interface is None and source is None:
            entry.update(status='OFFLINE', hint='No WAN configured; pending data retained, new operational collection blocked.')
            continue
        try:
            result = run(['ip', '-j', '-4', 'address', 'show', 'dev', interface],
                         capture_output=True, text=True, timeout=3, check=True)
            addresses = json.loads(result.stdout)
            if not any(a.get('local') == source for link in addresses for a in link.get('addr_info', [])):
                entry.update(status='ADDRESS_MISSING', hint='Check DHCP/static address and configured source IP.')
                continue
        except (OSError, subprocess.SubprocessError, ValueError, TypeError, AttributeError):
            entry.update(status='INTERFACE_UNAVAILABLE', hint='Check interface name, adapter and iproute2.')
            continue
        if role == 'sensor':
            destinations = [str(next(ip for ip in IPv4Network(cfg.sensor_subnet).hosts() if str(ip) != source))]
        else:
            try:
                destinations = sorted({row[4][0] for row in resolve(urlsplit(cfg.backend_url).hostname,
                                        None, socket.AF_INET, socket.SOCK_STREAM)})
                if not destinations:
                    raise OSError('No IPv4 address')
            except OSError:
                entry.update(status='DNS_UNAVAILABLE', hint='Check WAN DNS and backend hostname.')
                continue
        try:
            for destination in destinations:
                check_route(destination, interface, source, run)
        except (OSError, subprocess.SubprocessError, ValueError, TypeError, AttributeError):
            entry.update(status='ROUTE_MISMATCH', hint='Check the configured interface, source address and WAN default route.')
    report['backend'] = {'status': 'NOT_CHECKED'}
    if report['wan']['status'] == 'OK':
        try:
            backend.heartbeat()
            report['backend']['status'] = 'OK'
        except HttpError as error:
            report['backend']['status'] = f'HTTP_{error.status}'
        except OSError:
            report['backend']['status'] = 'UNREACHABLE'
        except (ValueError, TypeError, KeyError):
            report['backend']['status'] = 'INVALID_RESPONSE'
    report['aircraft'] = {'status': 'AIRCRAFT_CONTROLLER_NOT_CONFIGURED'}
    report['launchConnectivity'] = 'BLOCKED'
    ground_ready = (report['sensor']['status'] == 'OK' and
                    (report['wan']['status'] == 'OFFLINE' or
                     report['wan']['status'] == report['backend']['status'] == 'OK'))
    profile = getattr(cfg, 'network_profile', None)
    if profile in ('sensor_offline', 'two_interface_offline', 'full_online'):
        report['sensorAp'] = ap_capability(cfg.sensor_interface, run=run)
        if report['sensorAp']['status'] != 'OK':
            ground_ready = False
    elif profile == 'shared_infrastructure':
        report['sensorAp'] = {'status': 'NOT_REQUIRED', 'hint': 'External infrastructure supplies Wi-Fi; verify ESP8266 gateway address.'}
    report['groundConnectivity'] = 'AVAILABLE' if ground_ready else 'BLOCKED'
    report['note'] = ('Routes are not proof of sensor reachability. No aircraft controller is configured. '
                      'Registration can work offline; new collection requires current Backend collection-targets authorization.')
    return report


class RoutedHttp(HttpClient):
    def __init__(self,interface,source,**options):
        super().__init__(source_address=source,**options)
        self.interface = interface

    def request(self,method,url,headers=None,body=None):
        if self.interface is None or self.source_address is None:
            raise UnsentError('backend offline: no WAN interface configured')
        host = urlsplit(url).hostname
        deadline = time.monotonic() + self.timeout
        try:
            try:
                destinations = {str(IPv4Address(host))}
            except ValueError:
                destinations = {row[4][0] for row in socket.getaddrinfo(host,None,socket.AF_INET,socket.SOCK_STREAM)}
        except OSError as exc:
            raise UnsentError('endpoint resolution unavailable') from exc
        if not destinations:
            raise UnsentError("no IPv4 route to endpoint")
        for dest in destinations:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise UnsentError('route verification deadline expired')
            try:
                check_route(dest,self.interface,self.source_address,timeout=min(3, remaining))
            except (OSError,subprocess.SubprocessError) as exc:
                raise UnsentError("configured network route unavailable") from exc
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise UnsentError('route verification deadline expired')
        previous_timeout = self.timeout
        try:
            self.timeout = remaining
            return super().request(method,url,headers,body)
        finally:
            self.timeout = previous_timeout
