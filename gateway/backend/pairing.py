"""First enrollment via a single-use SD invitation and administrator approval."""
import json
import logging
import os
from pathlib import Path
import re
import secrets
import time
from uuid import UUID

from gateway.network.http import HttpError
from gateway.storage.private_json import write_private_json

LOG = logging.getLogger(__name__)
STATE = 'pi-pairing-state.json'


def board_serial():
    value = Path('/proc/device-tree/serial-number').read_bytes().rstrip(b'\0\n').decode('ascii').lower()
    if not re.fullmatch('[0-9a-f]{16}', value) or int(value, 16) == 0:
        raise ValueError('Invalid Raspberry Pi serial')
    return value


def _read(path, private=False, discovery=False):
    if (path.is_symlink() or not path.is_file() or path.stat().st_size > 4096 or
            (private and os.name != 'nt' and (path.stat().st_mode & 0o077 or path.stat().st_uid != os.getuid()))):
        raise ValueError('Unsafe pairing file')
    try:
        data = json.loads(path.read_bytes())
        if not isinstance(data, dict) or data.get('schemaVersion') != 1:
            raise ValueError
        if discovery and private:
            return data
        if str(UUID(data['pairingId'])) != data['pairingId']:
            raise ValueError
        if (type(data['gatewayId']) is not int or data['gatewayId'] <= 0 or
                not re.fullmatch(r'[!-~]{1,100}', data['gatewayCode'])):
            raise ValueError
        if private:
            if data['boardSerial'] != board_serial() or type(data['paired']) is not bool:
                raise ValueError
            if not data['paired'] and not re.fullmatch('[0-9a-f]{64}', data['proof']):
                raise ValueError
            if data['paired'] or 'apiKey' in data:
                if not re.fullmatch('[A-Za-z0-9_-]{43}', data['apiKey']):
                    raise ValueError
        elif (set(data) != {'schemaVersion', 'pairingId', 'gatewayId', 'gatewayCode', 'ticket'} or
              not re.fullmatch('[0-9A-F]{64}', data['ticket'])):
            raise ValueError
        return data
    except (AttributeError, ValueError, KeyError, TypeError):
        raise ValueError('Invalid pairing file') from None


def _save(path, state, *, discovery=False):
    write_private_json(path, state, lambda tmp: _read(tmp, private=True, discovery=discovery),
                       'Pairing readback mismatch')


def pairing_identity(directory, invitation, origin, *, discover=False):
    path = directory / STATE
    if path.exists() or path.is_symlink():
        state = _read(path, private=True)
        if state.get('origin') != origin.rstrip('/'):
            raise ValueError('Pairing origin mismatch')
        if state.get('discovered') and state.get('declined') and not state['paired'] and discover:
            return _initial(directory, invitation, discover)
        # A paired credential always wins over any file left on the boot partition.
        if state['paired'] or ('apiKey' in state and not state.get('declined')) or not invitation.exists():
            return state
        ticket = _read(invitation)
        if ticket['pairingId'] == state['pairingId']:
            return state if state.get('claimed') else dict(state, ticket=ticket['ticket'])
        if state['gatewayId'] != ticket['gatewayId'] or state['gatewayCode'] != ticket['gatewayCode']:
            raise ValueError('Pairing target changed')
    return _initial(directory, invitation, discover)


def _initial(directory, invitation, discover):
    if any((directory / name).exists() or (directory / name).is_symlink()
           for name in ('gateway.db', 'managed-setup.json')):
        raise ValueError('Existing gateway state requires its original credentials')
    if discover and not invitation.exists() and not invitation.is_symlink():
        return None
    return _read(invitation)


def exchange(cfg, invitation, http):
    directory = cfg.data_dir
    path = directory / STATE
    origin = cfg.backend_url.rstrip('/')
    state = pairing_identity(directory, invitation, origin)
    if (state['gatewayId'] != cfg.gateway_id or state['gatewayCode'] != cfg.gateway_code or
            not origin.startswith('https://') or cfg.api_key):
        raise ValueError('Pairing scope mismatch')
    if state.get('paired'):
        return True
    ticket = state.pop('ticket', None)
    if 'proof' not in state:
        state.update(origin=origin, boardSerial=board_serial(), proof=secrets.token_hex(32), paired=False)
        _save(path, state)
    body = dict(proof=state['proof'], boardSerial=state['boardSerial'])
    if ticket:
        body['ticket'] = ticket
    if 'apiKey' in state:
        body['receivedKey'] = state['apiKey']
    url = origin + '/api/device/pi-pairings/' + state['pairingId'] + '/poll'
    try:
        reply = http.request('POST', url, body=body)
    except HttpError as error:
        # Only a definitive denial from the pinned origin permits replacing an
        # unconfirmed delivery. Do not discard it on timeout or lost ACK.
        if (error.status in (403, 409) and ('apiKey' in state or state.get('discovered'))
                and not state.get('declined')):
            state['declined'] = True
            _save(path, state)
        raise
    data = reply.get('data') if isinstance(reply, dict) and reply.get('success') is True else None
    if (not isinstance(data, dict) or type(data.get('gatewayId')) is not int or
            data['gatewayId'] != cfg.gateway_id or data.get('gatewayCode') != cfg.gateway_code):
        raise ValueError('Pairing response mismatch')
    if data.get('status') == 'PENDING' and 'apiKey' not in state and data.get('apiKey') is None:
        if not state.get('claimed'):
            state['claimed'] = True
            _save(path, state)
        return False
    if data.get('status') == 'DELIVER' and 'apiKey' not in state:
        key = data.get('apiKey')
        if not isinstance(key, str) or not re.fullmatch('[A-Za-z0-9_-]{43}', key):
            raise ValueError('Invalid delivery')
        state['apiKey'] = key
        _save(path, state)
        return False
    if data.get('status') != 'PAIRED' or 'apiKey' not in state or data.get('apiKey') is not None:
        raise ValueError('Unexpected pairing state')
    state.pop('proof')
    state.pop('declined', None)
    state.pop('claimed', None)
    state['paired'] = True
    _save(path, state)
    return True


def wait_for_pairing(cfg, config, http):
    invitation = Path(json.loads(Path(config).read_bytes())['pairing_file'])
    LOG.info('Waiting for administrator to confirm Raspberry Pi pairing')
    while True:
        try:
            if exchange(cfg, invitation, http):
                LOG.info('Raspberry Pi paired')
                return
        except HttpError as exc:
            if exc.status in (403, 409):
                raise RuntimeError('Pairing declined or expired. Check the pairing dialog.') from None
            LOG.warning('Pairing unavailable (HTTP %s)', exc.status)
        except OSError:
            LOG.warning('Pairing pending: check network, certificate and local storage')
        time.sleep(10)
