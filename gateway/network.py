"""Verify actual Linux routing before addressing a device or sending credentials."""
from ipaddress import IPv4Address, IPv4Network
import json
import socket
import subprocess
from urllib.parse import urlsplit

from .http import HttpClient, HttpError, UnsentError


def clock_is_synced():
    try:
        result = subprocess.run(['timedatectl','show','-p','NTPSynchronized','--value'],
                                capture_output=True,text=True,timeout=2,check=True)
        return result.stdout.strip() == 'yes'
    except (OSError,subprocess.SubprocessError):
        return False


def check_route(destination, interface, source, run=subprocess.run):
    result = run(["ip","-j","-4","route","get",str(IPv4Address(destination)),"from",str(IPv4Address(source))],
                 capture_output=True,text=True,timeout=3,check=True)
    routes = json.loads(result.stdout)
    if (len(routes) != 1 or routes[0].get("dev") != interface or
            (routes[0].get("prefsrc") or routes[0].get("from") or routes[0].get("src")) != source):
        raise OSError("kernel route does not match configured interface/source")


def diagnose(cfg, backend, *, run=subprocess.run, resolve=socket.getaddrinfo):
    """Ground-only route/heartbeat checks; never sends a Tello command or consumes launch."""
    report = {}
    for role in ('sensor', 'tello', 'wan'):
        interface, source = getattr(cfg, role+'_interface'), getattr(cfg, role+'_ip')
        entry = report[role] = {'interface': interface, 'source': source, 'status': 'OK'}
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
        elif role == 'tello':
            destinations = ['192.168.10.1']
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
            entry.update(status='ROUTE_MISMATCH', hint='Check route/source; Tello must not replace the WAN default.')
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
    report['launchConnectivity'] = ('AVAILABLE' if all(report[r]['status'] == 'OK'
                                      for r in ('sensor', 'tello', 'wan', 'backend')) else 'BLOCKED')
    report['note'] = ('Routes are not flight permission or proof of sensor/Tello reachability. '
                      'Scheduled launch requires live backend ready/consume and owner approval. '
                      'Ground sensor collection can continue without WAN when its AP is available.')
    return report


class RoutedHttp(HttpClient):
    def __init__(self,interface,source,**options):
        super().__init__(source_address=source,**options)
        self.interface = interface

    def request(self,method,url,headers=None,body=None):
        host = urlsplit(url).hostname
        try:
            destinations = {row[4][0] for row in socket.getaddrinfo(host,None,socket.AF_INET,socket.SOCK_STREAM)}
        except OSError as exc:
            raise UnsentError('endpoint resolution unavailable') from exc
        if not destinations:
            raise UnsentError("no IPv4 route to endpoint")
        for dest in destinations:
            try:
                check_route(dest,self.interface,self.source_address)
            except (OSError,subprocess.SubprocessError) as exc:
                raise UnsentError("configured network route unavailable") from exc
        return super().request(method,url,headers,body)
