"""Explicit publication of existing trusted credentials; never generates or rotates keys."""
import os


def publish_setup(settings, backend, device_code, env=None):
    env = os.environ if env is None else env
    nodes = [n for n in settings.trusted_nodes if n['deviceCode'] == device_code]
    if len(nodes) != 1 or not settings.provisioning_enabled:
        raise ValueError('SETUP_REQUIRES_ONE_TRUSTED_NODE_AND_SIGNED_PROVISIONING')
    node = nodes[0]
    if node.get('boardType') != 'ESP8266':
        raise ValueError('SETUP_REQUIRES_ESP8266')
    # Read the operator's actual AP profile, supplied through the protected service
    # environment. Never infer a password from a sample file or registration key.
    ssid, password = env.get('ESP_SETUP_GATEWAY_SSID'), env.get('ESP_SETUP_GATEWAY_PASSWORD')
    if not isinstance(ssid, str) or not 1 <= len(ssid) <= 32 or any(ord(c) < 32 or ord(c) > 126 for c in ssid):
        raise ValueError('MISSING_OR_INVALID_ESP_SETUP_GATEWAY_SSID')
    if not isinstance(password, str) or not 8 <= len(password) <= 63 or any(ord(c) < 32 or ord(c) > 126 for c in password):
        raise ValueError('MISSING_OR_INVALID_ESP_SETUP_GATEWAY_PASSWORD')
    if not node.get('provisioningSecret') or node['provisioningSecret'] in (password, node['token']) or password == node['token']:
        raise ValueError('SEPARATE_PROVISIONING_SECRET_REQUIRED')
    targets = backend.collection_targets()
    matches = [t for t in targets if t['sensorNodeCode'] == device_code and
               t['sensorGatewayId'] == node['sourceGatewayId'] and
               t['farmId'] == node['farmId'] and t['zoneId'] == node['zoneId']]
    if len(matches) != 1:
        raise ValueError('SETUP_TARGET_NOT_AUTHORIZED')
    target = matches[0]
    body = dict(schemaVersion=1, deviceCode=device_code, nodeId=target['sensorNodeId'],
                farmId=node['farmId'], zoneId=node['zoneId'], gatewaySsid=ssid,
                gatewayPassword=password, gatewayBaseUrl='http://' + settings.sensor_ip,
                deviceSecret=node['token'], provisioningSecret=node['provisioningSecret'])
    if backend.request('PUT', backend.root + '/sensor-bootstrap/' + str(node['sourceGatewayId']), body) is not True:
        raise ValueError('SETUP_PUBLICATION_NOT_ACKNOWLEDGED')
    return True
