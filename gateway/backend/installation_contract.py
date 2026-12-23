"""MF01 wire invariants. Only a live Backend session grants a read."""
from datetime import datetime
from decimal import Decimal
import hashlib
import re
from uuid import UUID

from gateway.backend.delivery import encode
from gateway.network.http import _decode

TERMINAL = ('FAILED', 'EXPIRED', 'INVALIDATED', 'CANCELLED', 'VERIFIED')
CLUSTERS = '/api/device/installation-configurations'


def require(ok, code='IDENTITY_MISMATCH'):
    if not ok:
        raise ValueError(code)


def matches(obj, **expected):
    require(isinstance(obj, dict))
    for key, value in expected.items():
        require(key in obj and type(obj[key]) is type(value) and obj[key] == value)


def instant(text):
    date = datetime.fromisoformat(text.replace('Z', '+00:00'))
    require(date.tzinfo is not None)
    return date.timestamp()


def positive(obj, *keys):
    for key in keys:
        require(type(obj[key]) is int and 0 < obj[key] <= 2147483647)


def snapshot(view, gateway):
    for key in ('sessionId', 'executionId'):
        require(str(UUID(view[key])) == view[key] and UUID(view[key]).int != 0)
    positive(view, 'jobId')
    require(view['state'] in TERMINAL + ('PREPARED', 'RUNNING', 'SYNCING'))
    require(instant(view['createdAt']) < instant(view['expiresAt']))
    if view['state'] in ('RUNNING', 'SYNCING'):
        require(instant(view['createdAt']) <= instant(view['startedAt']) < instant(view['expiresAt']))
    scope = view['scope']
    matches(scope, gatewayId=gateway)
    positive(scope, 'farmId', 'tripId')
    targets = scope['targets']
    require(isinstance(targets, list) and 1 <= len(targets) <= 20)
    for key in ('deviceCode', 'sensorGatewayId', 'registrationId', 'sensorNodeId',
                'sensorGatewaySerialId', 'clusterConfigurationId', 'sensorConfigurationId'):
        require(len({t[key] for t in targets}) == len(targets))
    for key in ('serialId', 'setupId', 'serial'):
        values = [s[key] for t in targets for s in t['sensors']]
        require(len(set(values)) == len(values))
    for t in targets:
        positive(t, 'sensorGatewayId', 'sensorGatewaySetupId', 'sensorGatewaySerialId', 'zoneId',
                 'sensorNodeId', 'registrationId', 'clusterConfigurationId', 'clusterVersion',
                 'sensorConfigurationId', 'sensorVersion')
        require(t['boardType'] == 'ESP8266' and t['sensorGatewayId'] != gateway)
        require(re.fullmatch(r'[A-Za-z0-9_.:-]{1,64}', t['deviceCode']))
        for key in ('manifestHash', 'clusterHash', 'payloadHash'):
            require(re.fullmatch('[a-f0-9]{64}', t[key]))
        require(1 <= len(t['sensors']) <= 20)
        channels = set()
        for sensor in t['sensors']:
            positive(sensor, 'serialId', 'setupId', 'driverId', 'samplingIntervalMs')
            require(sensor['channels'])
            for c in sensor['channels']:
                positive(c, 'channelId')
                require(c['channelCode'] not in channels)
                channels.add(c['channelCode'])
        require(len(channels) <= 32)
    if view['state'] == 'PREPARED':
        require(view.get('startedAt') is None and not view['receiptKeys'])
    if view['state'] in ('PREPARED', 'RUNNING'):
        require(view.get('sealedAt') is None and view.get('collectionEndedAt') is None)
    if view['state'] == 'SYNCING':
        require(instant(view['startedAt']) <= instant(view['collectionEndedAt']))
    require(isinstance(view['receiptKeys'], list) and len(set(view['receiptKeys'])) == len(view['receiptKeys']))
    return encode({k: view[k] for k in ('jobId', 'executionId', 'sessionId', 'createdAt', 'expiresAt', 'scope')})


def _canonical(value):
    # Backend canonicalizes typed GroundCommand (including omitted DTO defaults).
    # All string values in a command are restricted ASCII identifiers or status codes.
    if isinstance(value, dict):
        return '{' + ','.join(encode(k) + ':' + _canonical(value[k]) for k in sorted(value)) + '}'
    if isinstance(value, list):
        return '[' + ','.join(_canonical(v) for v in value) + ']'
    if isinstance(value, float):
        number = Decimal(str(value)).normalize()
        if not number:
            return '0'
        if number.adjusted() < -4:
            return format(number, 'E').split('E')[0] + 'E' + format(number.adjusted(), '+03d')
        return format(number, 'f')
    return encode(value)


def command_hash(action, body):
    data = dict(endCollection=False, errorCode=None, receiptKeys=None, records=None)
    data.update(body)
    return hashlib.sha256(_canonical(dict(action=action, input=data)).encode()).hexdigest()


def sample_key(source):
    return f"r{source['registrationId']}:s{source['sequence']}"


def measurement(code):
    return {'AIR_TEMPERATURE': 'TEMPERATURE', 'AIR_HUMIDITY': 'HUMIDITY'}.get(code.upper(), code.upper())


def _check_hardware(physical, dynamic, driver):
    # ConfigurationManager supports up to two DHT11s and one analog probe per board.
    # Reconcile the field wiring separately from the signed firmware intent.
    code = driver['driverCode']
    inventory = physical['driverCode']
    require(('SOIL_MOISTURE' if inventory == 'SOIL_MOISTURE_ANALOG' else inventory) == code)
    cfg = dynamic['configuration']
    matches(cfg, enabled=True)
    pin = cfg['pin']
    if code == 'DHT11':
        require(type(pin) is int and set(cfg) == {'enabled', 'pin'})
        require(set(dynamic['channels']) == {'TEMPERATURE', 'HUMIDITY'})
        matches(physical, signalPin=f'GPIO{pin}')
        port, interface = 'data', 'DIGITAL'
    else:
        require(code == 'SOIL_MOISTURE' and pin == 'A0' and set(dynamic['channels']) == {'SOIL_MOISTURE'})
        matches(physical, signalPin='A0')
        calibration = ('dryAdc', 'wetAdc', 'disconnectedLow', 'disconnectedHigh')
        require(set(cfg) == {'enabled', 'pin', *calibration})
        require(all(type(cfg[k]) is int and 0 <= cfg[k] <= 1023 for k in calibration))
        dry, wet, low, high = (cfg[k] for k in calibration)
        require(low < dry < high and low < wet < high and dry != wet)
        port, interface = 'adc', 'ANALOG'
    matches(driver, interfaceType=interface, requiredPins=[port])
    require(pin in driver['pinConstraints'][port])
    matches(dynamic, pins={port: str(pin)})


def check_configuration(view, target, cluster, offer, manifest):
    t = target
    matches(cluster, id=t['clusterConfigurationId'], jobId=view['jobId'],
            version=t['clusterVersion'], hash=t['clusterHash'])
    config = cluster['configuration']
    common = dict(farmId=view['scope']['farmId'], zoneId=t['zoneId'])
    matches(config, **common, mountedUavId=None, commissioningScope='GROUND_COMMISSIONING',
            wiringValidated=True, sensorBoardCode='NODEMCU_V2_ESP12E', nodeCode=t['deviceCode'], sensorGatewaySerialId=t['sensorGatewaySerialId'])
    matches(offer, configurationId=t['sensorConfigurationId'], jobId=view['jobId'],
            version=t['sensorVersion'], payloadHash=t['payloadHash'])
    raw = offer['payloadJson'].encode()
    require(hashlib.sha256(raw).hexdigest() == t['payloadHash'])
    payload = _decode(raw)
    matches(payload, **common, schemaVersion=1, measurementSchemaVersion=2, sensorNodeId=t['sensorNodeId'],
            sensorGatewayId=t['sensorGatewayId'], sensorNodeCode=t['deviceCode'], manifestHash=t['manifestHash'],
            boardType=t['boardType'], firmwareVersion=t['firmwareVersion'])
    require(len(payload['sensors']) == len(config['sensors']) == len(t['sensors']))
    codes = [s['driverCode'] for s in t['sensors']]
    require(codes.count('DHT11') <= 2 and codes.count('SOIL_MOISTURE') <= 1)
    require(len({s['signalPin'] for s in config['sensors']}) == len(codes))
    require(len({s['samplingIntervalMs'] for s in t['sensors']}) == 1)
    for s in t['sensors']:
        physical, = [item for item in config['sensors'] if item['serialId'] == s['serialId']]
        dynamic, = [item for item in payload['sensors'] if item['serialId'] == s['serialId']]
        matches(physical, setupId=s['setupId'], serial=s['serial'], serialId=s['serialId'])
        matches(dynamic, **{k: s[k] for k in ('setupId', 'serial', 'serialId', 'driverId', 'driverCode',
                                              'driverVersion', 'samplingIntervalMs')})
        driver, = [d for d in manifest['drivers'] if d['driverCode'] == s['driverCode']]
        matches(driver, driverVersion=s['driverVersion'])
        expected = {measurement(c['measurementCode']): c['channelCode'] for c in s['channels']}
        require(len(expected) == len(s['channels']) == len(dynamic['channels']) == len(physical['channels']))
        _check_hardware(physical, dynamic, driver)
        require({measurement(k): v for k, v in dynamic['channels'].items()} == expected)
        require({measurement(c['measurementCode']): c['channelCode'] for c in physical['channels']} == expected)
        require({measurement(m['measurementCode']) for m in driver['measurements']} == set(expected))
        # Pin assignment and calibration are part of the exact signed payload, never recomputed.
        intent, = [item for item in config['setupSensors'] if item['serialId'] == s['serialId']]
        matches(intent, channels=dynamic['channels'], samplingIntervalMs=s['samplingIntervalMs'],
                configuration=dynamic['configuration'])
        require({k: str(v).upper().removeprefix('GPIO') for k, v in intent['pins'].items()} == dynamic['pins'])


def project(record, t, collected):
    matches(record, schemaVersion=2, configurationId=t['sensorConfigurationId'],
            configurationVersion=t['sensorVersion'], configurationHash=t['payloadHash'])
    matches(record, deviceCode=t['deviceCode'], timeSynced=True)
    require(record['measuredAt'] <= collected)
    wanted = {(s['serial'], c['channelCode']) for s in t['sensors'] for c in s['channels']}
    points = record['measurements']
    require(all(set(p) == {'sensorInstanceCode', 'channelCode', 'qualityStatus', 'value'} for p in points))
    actual = {(p['sensorInstanceCode'], p['channelCode']) for p in points}
    require(len(actual) == len(points) and actual <= wanted)
    # Do not ACK an entire record for a valid soil value if a DHT channel is absent.
    if actual != wanted:
        return None
    fields = ('deviceCode', 'recordId', 'sequence', 'measuredAt', 'timeSynced', 'schemaVersion',
              'configurationId', 'configurationVersion', 'configurationHash', 'measurements')
    return dict(**{k: record[k] for k in fields}, collectedAt=collected, registrationId=t['registrationId'],
                sensorNodeId=t['sensorNodeId'], sensorGatewayId=t['sensorGatewayId'],
                clusterConfigurationId=t['clusterConfigurationId'], clusterConfigurationHash=t['clusterHash'])
