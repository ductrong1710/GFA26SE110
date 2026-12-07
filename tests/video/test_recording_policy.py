from datetime import datetime, timedelta, timezone
from unittest.mock import Mock
import pytest
from gateway.video.policy import recording_policy


@pytest.mark.parametrize('change',[{}, {'gatewayId':9},{'planRevision':2},{'recordVideo':False},{'serviceId':0},{'maxBytes':0},{'maxDurationSeconds':1}])
def test_policy_identity_revision_permission_and_limits(change):
    now=datetime.now(timezone.utc)
    data=dict(missionId=1,gatewayId=2,planRevision=3,serviceId=4,recordVideo=True,
        maxBytes=1000,maxDurationSeconds=30,validFrom=(now-timedelta(minutes=1)).isoformat(),validUntil=(now+timedelta(minutes=1)).isoformat()) | change
    client=Mock(); client.request.return_value={'success':True,'data':data}
    plan=dict(id=1,planRevision=3)
    if change:
        with pytest.raises(ValueError): recording_policy(client,plan,2,10,now=now)
    else:
        assert recording_policy(client,plan,2,10,now=now)['serviceId']==4
        with pytest.raises(ValueError): recording_policy(client,plan,2,10,now=now+timedelta(seconds=55))
        # Budget camera detection (10s), shutdown (10s), and scheduling margin (2s).
        with pytest.raises(ValueError): recording_policy(client,plan,2,10,now=now+timedelta(seconds=30))
