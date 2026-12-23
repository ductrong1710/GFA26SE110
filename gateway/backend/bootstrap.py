"""Explicit publication of existing trusted credentials; never generates or rotates keys."""
import os


def publish_setup(settings, backend, device_code, env=None, job_id=None):
    env = os.environ if env is None else env
    nodes = [n for n in settings.trusted_nodes if n['deviceCode'] == device_code]
    if len(nodes) != 1 or not settings.provisioning_enabled:
        raise ValueError('SETUP_REQUIRES_ONE_TRUSTED_NODE_AND_SIGNED_PROVISIONING')
    node = nodes[0]
    if node.get('boardType') != 'ESP8266':
        raise ValueError('SETUP_REQUIRES_ESP8266')
    if job_id is not None and (type(job_id) is not int or job_id <= 0):
        raise ValueError('INVALID_INSTALLATION_JOB')
    root = backend.root if job_id is None else backend.root + '/installation-jobs/' + str(job_id)
    # Explicit installation scope is setup-only; never substitute it for collection targets.
    targets = backend.collection_targets() if job_id is None else backend.request('GET', root + '/bootstrap-targets')
    matches = [t for t in targets if t['sensorNodeCode'] == device_code and
               t['sensorGatewayId'] == node['sourceGatewayId'] and
               t['farmId'] == node['farmId'] and t['zoneId'] == node['zoneId'] and
               (job_id is None or t.get('jobId') == job_id and t.get('gatewayId') == settings.gateway_id)]
    if len(matches) != 1:
        raise ValueError('SETUP_TARGET_NOT_AUTHORIZED')
    target = matches[0]
    body = setup_payload(settings, node, target, env)
    if backend.request('PUT', root + '/sensor-bootstrap/' + str(node['sourceGatewayId']), body) is not True:
        raise ValueError('SETUP_PUBLICATION_NOT_ACKNOWLEDGED')
    return True


def setup_payload(settings, node, target, env=None):
    env = os.environ if env is None else env
    # Read the operator's actual AP profile, supplied through the protected service
    # environment. Never infer a password from a sample file or registration key.
    ssid = env.get('ESP_SETUP_GATEWAY_SSID', getattr(settings, 'setup_gateway_ssid', None))
    password = env.get('ESP_SETUP_GATEWAY_PASSWORD', getattr(settings, 'setup_gateway_password', None))
    if not isinstance(ssid, str) or not 1 <= len(ssid) <= 32 or any(ord(c) < 32 or ord(c) > 126 for c in ssid):
        raise ValueError('MISSING_OR_INVALID_ESP_SETUP_GATEWAY_SSID')
    if not isinstance(password, str) or not 8 <= len(password) <= 63 or any(ord(c) < 32 or ord(c) > 126 for c in password):
        raise ValueError('MISSING_OR_INVALID_ESP_SETUP_GATEWAY_PASSWORD')
    if not node.get('provisioningSecret') or node['provisioningSecret'] in (password, node['token']) or password == node['token']:
        raise ValueError('SEPARATE_PROVISIONING_SECRET_REQUIRED')
    return dict(schemaVersion=1, deviceCode=node['deviceCode'], nodeId=target['sensorNodeId'],
                farmId=node['farmId'], zoneId=node['zoneId'], gatewaySsid=ssid,
                gatewayPassword=password, gatewayBaseUrl='http://' + settings.sensor_ip,
                deviceSecret=node['token'], provisioningSecret=node['provisioningSecret'])
