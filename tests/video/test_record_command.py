import json
from datetime import datetime, timedelta, timezone
from unittest.mock import Mock
import pytest
from tests.core.test_runtime import config
from gateway.main import Runtime, main


@pytest.mark.parametrize('allowed',[True,False])
def test_ground_record_requires_fresh_policy_and_keeps_worker_tick_without_flight(tmp_path,monkeypatch,allowed):
    cfg=config(tmp_path,monkeypatch,camera_enabled=True)
    runtime=Runtime(cfg)
    runtime.store.execute("INSERT INTO missions VALUES(7,?,3,'READY',NULL,'now')",(json.dumps(dict(id=7,planRevision=3)),))
    runtime.camera=Mock(); runtime.safety=Mock(airborne_possible=False); runtime.engine=Mock()
    runtime.listen=Mock(); runtime.tick=Mock()
    now=datetime.now(timezone.utc)
    policy=dict(missionId=7,gatewayId=cfg.gateway_id,planRevision=3,serviceId=9,recordVideo=allowed,
        validFrom=(now-timedelta(seconds=10)).isoformat(),validUntil=(now+timedelta(minutes=2)).isoformat(),maxBytes=1000000,maxDurationSeconds=30)
    runtime.media_client=Mock(); runtime.media_client.request.return_value={'success':True,'data':policy}
    def start(mission_id,requested,metadata,max_bytes):
        assert requested and mission_id==7 and metadata=={'serviceId':9,'planRevision':3} and max_bytes==1000000
        return runtime.store.execute("INSERT INTO videos(mission_id,state,path,metadata) VALUES(7,'RECORDING','mock.mp4','{}')")
    def stop(**kwargs): runtime.store.execute("UPDATE videos SET state='FINALIZED'")
    runtime.recorder=Mock(); runtime.recorder.start.side_effect=start; runtime.recorder.stop.side_effect=stop
    monkeypatch.setattr('gateway.main.Runtime',lambda *a,**k:runtime)
    monkeypatch.setattr('gateway.main.clock_is_synced',lambda:True)
    args=['--config',str(tmp_path/'config.json'),'record-video','7','--seconds','1']
    if allowed:
        assert main(args)==0
        runtime.tick.assert_called(); runtime.listen.assert_called_once()
    else:
        with pytest.raises(ValueError,match='authorized'): main(args)
        runtime.recorder.start.assert_not_called()
    runtime.engine.launch.assert_not_called(); runtime.engine.ready.assert_not_called(); runtime.safety.takeoff.assert_not_called()
