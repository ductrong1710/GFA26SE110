import copy
import json
from unittest.mock import Mock

import pytest

from gateway.backend.delivery import BackendClient
from gateway.backend.targets import AuthorizedCollectionTargets, CollectionAuthorizationError
from gateway.network.http import HttpError
from tests.helpers.mission_fixtures import MemoryStore, mission


TARGET = dict(sensorGatewayId=12, sensorGatewayCode='SG-12', sensorNodeId=8,
              sensorNodeCode='NODE-8', farmId=1, zoneId=2, latitude=None, longitude=None)
TRUSTED = dict(deviceCode='NODE-8', token='fixture-only', sourceGatewayId=12, farmId=1, zoneId=2)


def authority(**kwargs):
    backend = Mock(gateway_id=2)
    backend.collection_targets.return_value = [copy.deepcopy(TARGET)]
    return AuthorizedCollectionTargets(backend, [TRUSTED], **kwargs), backend


def test_client_uses_existing_route_and_device_credentials():
    http = Mock()
    http.request.return_value = {'success': True, 'data': [TARGET]}
    client = BackendClient('https://backend.example', 2, 'GW-2', 'test-key', http)
    assert client.collection_targets() == [TARGET]
    http.request.assert_called_once_with('GET', 'https://backend.example/api/device/gateways/2/collection-targets',
        headers={'X-Gateway-Code': 'GW-2', 'X-Api-Key': 'test-key'}, body=None)


def test_gateway_and_node_codes_are_distinct_and_every_check_refreshes():
    auth, backend = authority()
    auth.require_node(TRUSTED)
    auth.require_plan(mission())
    assert backend.collection_targets.call_count == 2


@pytest.mark.parametrize('error', [HttpError(401), HttpError(403), HttpError(500), TimeoutError(), ValueError('envelope')])
def test_errors_invalidate_previous_snapshot_and_never_grant_offline(error):
    auth, backend = authority()
    auth.require_node(TRUSTED)
    backend.collection_targets.side_effect = error
    with pytest.raises(CollectionAuthorizationError):
        auth.require_node(TRUSTED)
    assert auth.snapshot == []
    with pytest.raises(CollectionAuthorizationError):
        auth.require_plan(mission())


def test_revoke_empty_list_has_no_static_fallback():
    auth, backend = authority()
    auth.require_node(TRUSTED)
    backend.collection_targets.return_value = []
    with pytest.raises(CollectionAuthorizationError, match='TARGET_NOT_AUTHORIZED'):
        auth.require_node(TRUSTED)
    assert auth.snapshot == []


@pytest.mark.parametrize('field,value', [('sourceGatewayId', 99), ('sourceGatewayId', None),
    ('farmId', 3), ('zoneId', 4), ('deviceCode', 'SG-12')])
def test_local_identity_scope_mismatch_denies(field, value):
    auth, _ = authority()
    with pytest.raises(CollectionAuthorizationError):
        auth.require_node(TRUSTED | {field: value})


@pytest.mark.parametrize('data', [None, {}, [TARGET, TARGET], [TARGET | {'sensorNodeId': True}],
    [TARGET | {'farmId': 0}], [TARGET | {'sensorGatewayCode': ''}], [TARGET | {'sensorNodeCode': 'bad\n'}]])
def test_invalid_target_response_is_rejected_as_a_whole(data):
    auth, backend = authority()
    auth.refresh()
    backend.collection_targets.return_value = data
    with pytest.raises(CollectionAuthorizationError):
        auth.refresh()
    assert auth.snapshot == []


def test_snapshot_expires_and_cannot_be_mutated_into_authority():
    now = [0]
    auth, backend = authority(clock=lambda: now[0], refresh_seconds=30)
    auth.refresh()
    auth.snapshot[0]['farmId'] = 999
    assert auth.snapshot[0]['farmId'] == 1
    now[0] = 30
    assert auth.snapshot == []
    backend.collection_targets.side_effect = TimeoutError()
    with pytest.raises(CollectionAuthorizationError):
        auth.require_node(TRUSTED)


def test_mission_all_targets_checked_without_rewriting_plan():
    auth, _ = authority()
    plan = mission()
    plan['targets'].append(dict(sensorNodeId=99, deviceCode='NODE-99', waypointId=10))
    saved = copy.deepcopy(plan)
    with pytest.raises(CollectionAuthorizationError):
        auth.require_plan(plan)
    assert plan == saved


def test_mission_node_id_cannot_be_substituted_with_same_code():
    auth, _ = authority()
    plan = mission()
    plan['targets'][0]['sensorNodeId'] = 99
    with pytest.raises(CollectionAuthorizationError):
        auth.require_plan(plan)


def test_collection_requires_member_of_persisted_mission():
    store = MemoryStore()
    auth, _ = authority(store=store)
    with pytest.raises(CollectionAuthorizationError):
        auth.require_node(TRUSTED, mission_id=7)
    store.execute("INSERT INTO missions VALUES (7,?,4,'EXECUTING',NULL,'now')", (json.dumps(mission()),))
    auth.require_node(TRUSTED, mission_id=7)
    store.execute("UPDATE missions SET state='READY'")
    with pytest.raises(CollectionAuthorizationError):
        auth.require_node(TRUSTED, mission_id=7)


def test_zone_a_expires_before_zone_b_and_farm_expiry_blocks_both():
    # Backend owns dates: farm/B 5 months, A 3 months. Responses below model month 4, then month 6.
    b = TARGET | dict(sensorGatewayId=13, sensorGatewayCode='SG-B', sensorNodeId=9, sensorNodeCode='NODE-B', zoneId=3)
    trusted_b = TRUSTED | dict(deviceCode='NODE-B', sourceGatewayId=13, zoneId=3)
    backend = Mock(gateway_id=2)
    auth = AuthorizedCollectionTargets(backend, [TRUSTED, trusted_b])
    backend.collection_targets.return_value = [b]
    with pytest.raises(CollectionAuthorizationError):
        auth.require_node(TRUSTED)
    auth.require_node(trusted_b)
    backend.collection_targets.side_effect = HttpError(403)
    with pytest.raises(CollectionAuthorizationError):
        auth.require_node(trusted_b)
