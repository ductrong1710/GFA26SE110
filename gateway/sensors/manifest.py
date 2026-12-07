"""Bounded capability metadata validation; no driver loading or provisioning."""
import copy
import json
import math
import re


def require(condition, message='Invalid driver manifest'):
    if not condition:
        raise ValueError(message)


def version(value):
    require(isinstance(value, str) and re.fullmatch(r'(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})', value),
            'Invalid numeric firmware/driver version')
    return tuple(map(int, value.split('.')))


def text(value, maximum=64):
    require(isinstance(value, str) and value.strip() and len(value) <= maximum
            and all(ord(c) >= 32 and not 127 <= ord(c) <= 159 and not 0xd800 <= ord(c) <= 0xdfff for c in value))
    return value


def code(value, maximum=64):
    text(value, maximum)
    require(re.fullmatch(r'[A-Z][A-Z0-9_]*', value))
    return value


def keys(value, allowed, required=()):
    require(isinstance(value, dict) and set(value) <= set(allowed) and set(required) <= set(value))


def array(value, minimum, maximum):
    require(isinstance(value, list) and minimum <= len(value) <= maximum)


def strings(value, minimum, maximum, codes=False):
    array(value, minimum, maximum)
    for item in value:
        (code if codes else text)(item)
    require(len(set(value)) == len(value))


def _tree(value, depth=0):
    require(depth <= 16, 'Manifest nesting too deep')
    if isinstance(value, dict):
        for key, item in value.items():
            text(key, 64)
            _tree(item, depth + 1)
    elif isinstance(value, list):
        for item in value:
            _tree(item, depth + 1)
    elif isinstance(value, str):
        require('\0' not in value and not any(0xd800 <= ord(c) <= 0xdfff for c in value))
    elif type(value) in (float, int):
        require(math.isfinite(value) and abs(value) <= 79228162514264337593543950335)
    else:
        require(value is None or type(value) is bool)


def _matches(value, kind):
    if kind == 'integer':
        return type(value) in (int, float) and value == int(value)
    return {'string': isinstance(value, str), 'boolean': type(value) is bool,
            'object': isinstance(value, dict), 'array': isinstance(value, list),
            'number': type(value) in (int, float)}[kind]


def _default(schema, value):
    kind = schema['type']
    require(_matches(value, kind), 'Schema default type mismatch')
    if 'enum' in schema:
        require(any(type(value) is type(x) and value == x or
                    type(value) in (int, float) and type(x) in (int, float) and value == x for x in schema['enum']))
    bounds = {'integer': ('minimum', 'maximum'), 'number': ('minimum', 'maximum'),
              'string': ('minLength', 'maxLength'), 'array': ('minItems', 'maxItems')}
    if kind in bounds:
        low, high = bounds[kind]
        size = len(value) if kind in ('string', 'array') else value
        require((low not in schema or size >= schema[low]) and (high not in schema or size <= schema[high]))
    if kind == 'array' and 'items' in schema:
        for item in value:
            _default(schema['items'], item)
    if kind == 'object':
        require(set(schema.get('required', [])) <= set(value))
        for key, item in value.items():
            if key in schema.get('properties', {}):
                _default(schema['properties'][key], item)
            else:
                require(schema.get('additionalProperties', True))


def _schema(schema, depth=0):
    require(depth <= 6)
    keys(schema, ('type', 'description', 'properties', 'required', 'additionalProperties',
                  'items', 'enum', 'default', 'minimum', 'maximum', 'minLength', 'maxLength', 'minItems', 'maxItems'), ('type',))
    kind = schema['type']
    require(isinstance(kind, str) and kind in ('object', 'array', 'string', 'boolean', 'integer', 'number'))
    if 'description' in schema:
        text(schema['description'], 1000)
    if 'properties' in schema:
        props = schema['properties']
        require(kind == 'object' and isinstance(props, dict) and len(props) <= 32)
        for name, child in props.items():
            text(name); _schema(child, depth + 1)
    if 'required' in schema:
        strings(schema['required'], 0, 32)
        require(kind == 'object' and 'properties' in schema and set(schema['required']) <= set(schema['properties']))
    if 'additionalProperties' in schema:
        require(kind == 'object' and type(schema['additionalProperties']) is bool)
    if 'items' in schema:
        require(kind == 'array'); _schema(schema['items'], depth + 1)
    if 'enum' in schema:
        array(schema['enum'], 1, 64)
        require(all(_matches(x, kind) for x in schema['enum']))
        require(len({json.dumps(x, sort_keys=True) for x in schema['enum']}) == len(schema['enum']))
    for low, high, kinds in [('minimum', 'maximum', ('number', 'integer')),
                             ('minLength', 'maxLength', ('string',)), ('minItems', 'maxItems', ('array',))]:
        for key in (low, high):
            if key in schema:
                n = schema[key]
                require(kind in kinds and type(n) in (int, float))
                if low != 'minimum': require(n >= 0 and n == int(n))
        require(low not in schema or high not in schema or schema[low] <= schema[high])
    if 'default' in schema:
        _default(schema, schema['default'])


def validate_manifest(raw, board, firmware):
    """Return a credential-free observation. Backend performs authoritative validation."""
    try:
        require(len(json.dumps(raw, ensure_ascii=False, allow_nan=False).encode('utf-8')) <= 65536,
                'Manifest exceeds 64 KiB')
        _tree(raw)
        keys(raw, ('success', 'schemaVersion', 'boardType', 'firmwareVersion', 'demoMode', 'drivers'),
             ('success', 'schemaVersion', 'boardType', 'firmwareVersion', 'drivers'))
        require(raw['success'] is True and type(raw['schemaVersion']) is int and raw['schemaVersion'] == 1)
        require(code(raw['boardType']) == code(board), 'Manifest board differs from configured source')
        require(version(raw['firmwareVersion']) == version(firmware), 'Firmware differs from authenticated registration/info')
        require(type(raw.get('demoMode', False)) is bool)
        array(raw['drivers'], 1, 32)
        seen = set(); drivers = []
        for driver in raw['drivers']:
            static = ('driverCode', 'driverVersion', 'displayName', 'interfaceType', 'supportedBoardTypes',
                      'measurements', 'requiredPins', 'pinConstraints', 'configurationSchema')
            keys(driver, (*static, 'configured', 'health'), static)
            name = code(driver['driverCode']); version(driver['driverVersion'])
            require(name not in seen); seen.add(name)
            text(driver['displayName'], 150); code(driver['interfaceType'], 32)
            strings(driver['supportedBoardTypes'], 1, 16, True)
            require(board in driver['supportedBoardTypes'])
            array(driver['measurements'], 1, 16)
            codes = set(); channels = set()
            for measurement in driver['measurements']:
                keys(measurement, ('measurementCode', 'defaultChannelCode', 'unit'), ('measurementCode', 'defaultChannelCode', 'unit'))
                m = code(measurement['measurementCode']); ch = text(measurement['defaultChannelCode'], 100)
                require(re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*', ch) and m not in codes and ch not in channels)
                codes.add(m); channels.add(ch); text(measurement['unit'], 32)
            strings(driver['requiredPins'], 0, 16)
            require(isinstance(driver['pinConstraints'], dict) and set(driver['pinConstraints']) == set(driver['requiredPins']))
            for values in driver['pinConstraints'].values():
                array(values, 1, 64)
                for value in values:
                    if isinstance(value, str): text(value, 32)
                    else: require(type(value) is int and 0 <= value <= 65535)
                require(len({json.dumps(x) for x in values}) == len(values))
            _schema(driver['configurationSchema'])
            require(driver['configurationSchema']['type'] == 'object')
            if 'configured' in driver: require(type(driver['configured']) is bool)
            if 'health' in driver:
                keys(driver['health'], ('status', 'errorCode'), ('status',))
                text(driver['health']['status'])
                if driver['health'].get('errorCode') is not None: text(driver['health']['errorCode'])
            drivers.append({k: copy.deepcopy(driver[k]) for k in static})
        return dict(schemaVersion=1, boardType=board, firmwareVersion=firmware,
                    drivers=sorted(drivers, key=lambda x: x['driverCode']), demoMode=raw.get('demoMode', False))
    except (TypeError, KeyError, OverflowError, RecursionError, UnicodeError) as exc:
        raise ValueError('Invalid driver manifest') from None
