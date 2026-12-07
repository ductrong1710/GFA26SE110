"""Real FFmpeg pipes with a synthetic CSI producer, never a hardware camera."""
import json
import shutil
import subprocess
import sys
import time
from pathlib import Path
from unittest.mock import Mock
import pytest
from gateway.storage import Store
from gateway.video.camera import CameraProvider
from gateway.video.media import VideoRecorder


@pytest.mark.skipif(not all(shutil.which(x) for x in ('ffmpeg','ffprobe')),reason='FFmpeg/ffprobe required')
def test_synthetic_csi_pipe_finalizes_real_h264_mp4_and_preserves_service_metadata(tmp_path):
    source=tmp_path/'synthetic.h264'
    subprocess.run(['ffmpeg','-v','error','-f','lavfi','-i','testsrc2=size=320x240:rate=24',
        '-t','1','-c:v','libx264','-preset','ultrafast','-f','h264',str(source)],check=True,timeout=20)
    def launch(args,**kwargs):
        if args[0]=='fixture-camera':
            # Only replace physical image production; the provider's actual FFmpeg pipe is used.
            return subprocess.Popen([sys.executable,'-c','import pathlib,sys;sys.stdout.buffer.write(pathlib.Path(sys.argv[1]).read_bytes())',str(source)],**kwargs)
        return subprocess.Popen(args,**kwargs)
    provider=CameraProvider(executable='fixture-camera',launcher=launch,
        runner=Mock(return_value=Mock(stdout='0 : synthetic-sensor',stderr='')))
    store=Store(tmp_path/'state.db',min_free_bytes=0)
    store.execute("INSERT INTO missions VALUES(7,'{}',3,'READY',NULL,'now')")
    recorder=VideoRecorder(store,tmp_path/'video',provider=provider,min_free_bytes=0,monitor_interval=60)
    try:
        media=recorder.start(7,True,metadata={'serviceId':9,'planRevision':3},max_bytes=1000000)
        recorder._process.camera.wait(timeout=10)
        recorder._process.mux.wait(timeout=10)
        recorder.stop()
        row=store.query('SELECT * FROM videos WHERE id=?',(media,))[0]
        assert row['state']=='FINALIZED'
        meta=json.loads(row['metadata'])
        assert meta['serviceId']==9 and meta['planRevision']==3
        assert meta['codec']=='h264' and meta['durationSeconds']>0 and len(meta['sha256'])==64
        assert Path(row['path']).suffix=='.mp4'
    finally:
        recorder.close(); store.close()
