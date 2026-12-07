"""Fresh server authority for explicit ground recording, never aircraft authority."""
from datetime import datetime, timezone


def recording_policy(client, plan, gateway_id, seconds, *, now=None):
    if type(seconds) is not int or not 1<=seconds<=300: raise ValueError('Recording duration must be 1..300 seconds')
    response=client.request('GET',f"/api/device/missions/{plan['id']}/media/policy")
    if not isinstance(response,dict) or response.get('success') is not True or not isinstance(response.get('data'),dict):
        raise ValueError('Invalid recording policy envelope')
    policy=response['data']
    for key,value in [('missionId',plan['id']),('gatewayId',gateway_id),('planRevision',plan['planRevision'])]:
        if type(policy.get(key)) is not int or policy[key]!=value: raise ValueError('Recording policy identity/revision mismatch')
    if policy.get('recordVideo') is not True or type(policy.get('serviceId')) is not int or policy['serviceId']<=0:
        raise ValueError('Recording is not authorized')
    if type(policy.get('maxBytes')) is not int or not 1<=policy['maxBytes']<=104857600 or type(policy.get('maxDurationSeconds')) is not int or not seconds<=policy['maxDurationSeconds']<=300:
        raise ValueError('Recording policy limits invalid')
    start=datetime.fromisoformat(policy['validFrom'].replace('Z','+00:00'))
    end=datetime.fromisoformat(policy['validUntil'].replace('Z','+00:00'))
    now=now or datetime.now(timezone.utc)
    if start.tzinfo is None or end.tzinfo is None or not start<=now<end or (end-now).total_seconds()<seconds+22:
        raise ValueError('Recording does not fit the approved time window')
    return policy
