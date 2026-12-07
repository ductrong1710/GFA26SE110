import subprocess
from unittest.mock import Mock
import pytest
from gateway.video.camera import CameraProvider, CameraProcess


def test_camera_detection_and_no_shell_pipeline():
    runner=Mock(return_value=Mock(stdout='0 : ov5647 [2592x1944]',stderr='',returncode=0))
    camera=Mock(); camera.poll.return_value=None
    mux=Mock(); mux.poll.return_value=None
    launcher=Mock(side_effect=[camera,mux])
    provider=CameraProvider(runner=runner,launcher=launcher)
    assert provider.detect()['available']
    process=provider.start('private.partial.mp4')
    assert launcher.call_args_list[0].args[0][-2:]==['--output','-']
    assert launcher.call_args_list[1].kwargs['stdin'] is camera.stdout
    assert not any(c.kwargs.get('shell') for c in launcher.call_args_list)
    camera.wait.return_value=0; mux.wait.return_value=0
    process.terminate(); assert process.wait(timeout=5)==0
    camera.send_signal.assert_called_once()


def test_start_failure_stops_camera_and_absent_camera_rejected():
    camera=Mock(); camera.wait.return_value=0
    provider=CameraProvider(launcher=Mock(side_effect=[camera,OSError('ffmpeg missing')]),
        runner=Mock(return_value=Mock(stdout='0 : ov5647',stderr='',returncode=0)))
    with pytest.raises(OSError): provider.start('clip.mp4')
    camera.kill.assert_called_once(); camera.wait.assert_called_once()
    provider.runner=Mock(return_value=Mock(stdout='',stderr='No cameras available',returncode=0))
    with pytest.raises(RuntimeError,match='CAMERA_NOT_FOUND'): provider.start('clip.mp4')


@pytest.mark.parametrize('kwargs',[{'width':0},{'fps':31},{'bitrate':100000000},{'executable':'bad\ncommand'}])
def test_camera_invalid_configuration(kwargs):
    with pytest.raises(ValueError): CameraProvider(**kwargs)


@pytest.mark.parametrize('hung_index',[0,1])
def test_stop_timeout_reaps_surviving_pipeline_child(hung_index):
    children=[Mock(),Mock()]
    for child in children:
        child.poll.return_value=0
        child.wait.return_value=0
    survivor=children[hung_index]
    survivor.poll.return_value=None
    survivor.wait.side_effect=[subprocess.TimeoutExpired('capture',1),0]
    process=CameraProcess(*children)
    with pytest.raises(subprocess.TimeoutExpired): process.wait(timeout=1)
    survivor.kill.assert_called_once()
    assert survivor.wait.call_count==2
