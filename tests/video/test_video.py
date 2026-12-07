import hashlib
import json
from pathlib import Path
import time
from gateway.storage.database import Store

import pytest


@pytest.fixture
def store(tmp_path):
    result = Store(tmp_path / 'state.db', min_free_bytes=0)
    result.execute("INSERT INTO missions VALUES (1,'{}',1,'COMPLETED',NULL,'2026-01-01T00:00:00Z')")
    yield result
    result.close()


class Process:
    stdin = None

    def poll(self):
        return None

    def wait(self, timeout=None):
        return 0

    def terminate(self):
        pass

    def kill(self):
        pass


def test_missing_source_fails_before_capture_or_persistence(store, tmp_path):
    from unittest.mock import Mock
    from gateway.video.media import VideoError, VideoRecorder
    launcher = Mock()
    rec = VideoRecorder(store, tmp_path / 'clips', launcher=launcher, min_free_bytes=0)
    assert rec.start(1) is None
    with pytest.raises(VideoError, match='^VIDEO_SOURCE_NOT_CONFIGURED$'):
        rec.start(1, requested=True)
    launcher.assert_not_called()
    assert not (tmp_path / 'clips').exists()
    assert not store.query('SELECT * FROM videos')


def recorder(store, tmp_path, **options):
    from gateway.video.media import VideoRecorder
    def launch(args, **kwargs):
        assert args[args.index('-i') + 1] == 'synthetic.h264'
        assert store.query('SELECT state FROM videos')[0]['state'] == 'RECORDING'
        Path(args[-1]).write_bytes(b'video-data')
        return Process()
    return VideoRecorder(store, tmp_path / 'clips', input_url='synthetic.h264', launcher=launch,
                         probe=lambda path: {'codec': 'h264', 'durationSeconds': 1.0, 'width': 960, 'height': 720},
                         min_free_bytes=0, monitor_interval=options.pop('monitor_interval', 60), **options)


def test_opt_out_does_not_create_capture_or_files(store, tmp_path):
    rec = recorder(store, tmp_path)
    assert rec.start(1) is None
    assert not (tmp_path / 'clips').exists()
    assert not store.query('SELECT * FROM videos')


def test_record_finalize_metadata(store, tmp_path):
    rec = recorder(store, tmp_path)
    media_id = rec.start(1, requested=True)
    assert rec.stop() == media_id
    row = store.query('SELECT * FROM videos')[0]
    assert row['state'] == 'FINALIZED'
    assert Path(row['path']).read_bytes() == b'video-data'
    metadata = json.loads(row['metadata'])
    assert metadata['sha256'] == hashlib.sha256(b'video-data').hexdigest()
    assert metadata['totalBytes'] == 10


@pytest.mark.parametrize('survivor_index', [0, 1])
def test_finalizing_database_failure_reaps_surviving_camera_child(store, tmp_path, monkeypatch, survivor_index):
    import sqlite3
    import subprocess
    import sys
    from gateway.video.camera import CameraProcess
    from gateway.video.media import VideoError, VideoRecorder

    children = [subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(60)' if i == survivor_index else 'pass'])
                for i in range(2)]
    children[1 - survivor_index].wait(timeout=5)

    class Provider:
        def start(self, path):
            path.write_bytes(b'partial-video')
            return CameraProcess(*children)

    rec = VideoRecorder(store, tmp_path / 'clips', provider=Provider(), min_free_bytes=0, monitor_interval=60)
    try:
        media_id = rec.start(1, requested=True)
        execute = store.execute
        failure = sqlite3.OperationalError('disk full during finalization')

        def fail_finalizing(sql, params=()):
            if params == ('FINALIZING', media_id):
                raise failure
            return execute(sql, params)

        monkeypatch.setattr(store, 'execute', fail_finalizing)
        with pytest.raises(VideoError) as error:
            rec.stop()
        assert error.value.__cause__ is failure
        assert children[survivor_index].poll() is not None
        row = store.query('SELECT state,path FROM videos WHERE id=?', (media_id,))[0]
        assert row['state'] == 'QUARANTINED'
        assert Path(row['path']).read_bytes() == b'partial-video'
    finally:
        for child in children:
            if child.poll() is None:
                child.kill()
            child.wait(timeout=5)
        rec.close()


def test_recovery_quarantines_interrupted_file_without_upload(store, tmp_path):
    path = tmp_path / 'interrupted.partial.mp4'
    path.write_bytes(b'partial')
    store.execute('INSERT INTO videos(mission_id,path,state) VALUES(1,?,?)', (str(path), 'RECORDING'))
    assert recorder(store, tmp_path).recover() == 1
    assert store.query('SELECT state FROM videos')[0]['state'] == 'QUARANTINED'
    assert path.read_bytes() == b'partial'


def test_quota_blocks_capture_before_persisting(store, tmp_path):
    rec = recorder(store, tmp_path, max_bytes=1)
    (tmp_path / 'clips').mkdir()
    (tmp_path / 'clips' / 'existing.mp4').write_bytes(b'full')
    with pytest.raises(Exception, match='quota'):
        rec.start(1, requested=True)
    assert not store.query('SELECT * FROM videos')


def media_client(url):
    from gateway.video.media import MediaClient
    return MediaClient(url, 'GW-1', 'unit-test-only-key')


def finalized(store, tmp_path):
    rec = recorder(store, tmp_path)
    rec.start(1, requested=True)
    rec.stop()


def test_upload_requires_explicit_contract_capability(store, tmp_path):
    from gateway.video.media import VideoUploader
    finalized(store, tmp_path)
    class NoNetwork:
        def request(self, *args, **kwargs):
            pytest.fail('production contract is not enabled')
    assert not VideoUploader(store, NoNetwork()).upload_next()
    assert store.query('SELECT state FROM videos')[0]['state'] == 'FINALIZED'


@pytest.mark.parametrize('drop_option', ['drop_after_init_once', 'drop_after_patch_once', 'drop_after_complete_once'])
def test_upload_resumes_after_lost_response(store, tmp_path, drop_option):
    from gateway.video.media import VideoUploader
    from mocks.media import MediaServer
    finalized(store, tmp_path)
    with MediaServer() as server:
        setattr(server, drop_option, True)
        uploader = VideoUploader(store, media_client(server.url), contract_enabled=True, chunk_bytes=4, clock=lambda: 100)
        assert not uploader.upload_next()
        assert store.query('SELECT state FROM videos')[0]['state'] == 'UPLOADING'
        # Reconstruct worker: session and bytes come from persisted journal/server.
        assert not uploader.upload_next()  # Retry remains deferred even after an immediate worker rerun.
        uploader = VideoUploader(store, media_client(server.url), contract_enabled=True, chunk_bytes=4, clock=lambda: 106)
        assert uploader.upload_next()
        row = store.query('SELECT * FROM videos')[0]
        assert row['state'] == 'UPLOADED' and row['uploaded_bytes'] == 10
        assert len(server.sessions) == 1
        assert bytes(server.sessions[1]['content']) == b'video-data'


def test_untrusted_offset_cannot_mark_uploaded(store, tmp_path):
    from gateway.video.media import VideoUploader
    finalized(store, tmp_path)
    class BadClient:
        def request(self, *args, **kwargs):
            return {'success': True, 'data': {'id': 1, 'uploadedBytes': 999999, 'uploadStatus': 'UPLOADED'}}
    assert not VideoUploader(store, BadClient(), contract_enabled=True).upload_next()
    row = store.query('SELECT * FROM videos')[0]
    assert row['state'] == 'HELD' and row['uploaded_bytes'] == 0


def test_changed_file_is_quarantined_before_network(store, tmp_path):
    from gateway.video.media import VideoUploader
    finalized(store, tmp_path)
    Path(store.query('SELECT path FROM videos')[0]['path']).write_bytes(b'tampered')
    assert not VideoUploader(store, None, contract_enabled=True).upload_next()
    assert store.query('SELECT state FROM videos')[0]['state'] == 'QUARANTINED'


def test_quota_monitor_stops_and_quarantines_partial_video(store, tmp_path):
    rec = recorder(store, tmp_path, max_bytes=5, monitor_interval=.01)
    rec.start(1, requested=True)
    deadline = time.monotonic() + 2
    while store.query('SELECT state FROM videos')[0]['state'] in ('RECORDING', 'FINALIZING') and time.monotonic() < deadline:
        time.sleep(.01)
    row = store.query('SELECT * FROM videos')[0]
    assert row['state'] == 'QUARANTINED'
    assert Path(row['path']).read_bytes() == b'video-data'
    assert store.query('SELECT state FROM missions')[0]['state'] == 'COMPLETED'


def test_mock_rejects_conflicting_identity_offset_checksum_and_completion(store, tmp_path):
    from gateway.network.http import HttpError
    from mocks.media import MediaServer
    finalized(store, tmp_path)
    metadata = json.loads(store.query('SELECT metadata FROM videos')[0][0]) | {'clientMediaId': 'stable-demo'}
    root = '/api/device/missions/1/media'
    with MediaServer() as server:
        client = media_client(server.url)
        created = client.request('POST', root, metadata)['data']
        target = root + '/' + str(created['id'])
        def fails(status, method, path, body, headers=None):
            with pytest.raises(HttpError) as error:
                client.request(method, path, body, headers)
            assert error.value.status == status
        fails(409, 'POST', root, metadata | {'totalBytes': 11})
        chunk_headers = {'Upload-Offset': '0', 'X-Chunk-SHA256': hashlib.sha256(b'video-data').hexdigest()}
        fails(409, 'PATCH', target + '/content', b'video-data', chunk_headers | {'Upload-Offset': '1'})
        fails(422, 'PATCH', target + '/content', b'corruption', chunk_headers)
        fails(422, 'POST', target + '/complete', {'totalBytes': 10, 'sha256': metadata['sha256']})
        assert client.request('GET', target)['data']['uploadedBytes'] == 0


def test_upload_yields_after_chunk_budget(store, tmp_path):
    from gateway.video.media import VideoUploader
    from mocks.media import MediaServer
    finalized(store, tmp_path)
    with MediaServer() as server:
        uploader = VideoUploader(store, media_client(server.url), contract_enabled=True,
                                 chunk_bytes=1, chunks_per_run=2)
        assert not uploader.upload_next()
        row = store.query('SELECT * FROM videos')[0]
        assert row['state'] == 'UPLOADING' and row['uploaded_bytes'] == 2
        for _ in range(4):
            uploader.upload_next()
        assert store.query('SELECT state FROM videos')[0][0] == 'UPLOADED'


def test_resuming_upload_rechecks_same_size_file_tampering(store,tmp_path):
    from gateway.video.media import VideoUploader
    from mocks.media import MediaServer
    finalized(store,tmp_path)
    with MediaServer() as server:
        uploader=VideoUploader(store,media_client(server.url),contract_enabled=True,chunk_bytes=1,chunks_per_run=1)
        assert not uploader.upload_next()
        row=store.query('SELECT * FROM videos')[0]
        original=Path(row['path']).read_bytes()
        Path(row['path']).write_bytes(b'x'*len(original))
        assert not uploader.upload_next()
        assert store.query('SELECT state FROM videos')[0][0]=='QUARANTINED'
        assert len(server.sessions[1]['content'])==1
