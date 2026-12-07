"""CSI camera process boundary; no aircraft or network capture input."""
import signal
import subprocess
import time


class CameraProcess:
    stdin = None

    def __init__(self, camera, mux):
        self.camera, self.mux = camera, mux
        self.stopping = False

    def poll(self):
        camera, mux = self.camera.poll(), self.mux.poll()
        return None if camera is None and mux is None else (camera or mux or 0)

    def terminate(self):
        self.stopping = True
        if self.camera.poll() is None:
            self.camera.send_signal(signal.SIGINT)

    def kill(self):
        for process in (self.camera,self.mux):
            if process.poll() is None: process.kill()

    def wait(self, timeout=10):
        end=time.monotonic()+timeout
        try:
            camera=self.camera.wait(timeout=timeout)
            mux=self.mux.wait(timeout=max(.01,end-time.monotonic()))
        except subprocess.TimeoutExpired:
            # One exited child must not hide a still-running peer from recorder cleanup.
            self.kill()
            for process in (self.camera,self.mux):
                process.wait(timeout=5)
            raise
        # rpicam may report the expected SIGINT shutdown as -SIGINT.
        return mux or (0 if self.stopping and camera in (0,-signal.SIGINT) else camera)


class CameraProvider:
    def __init__(self, *, executable='rpicam-vid', width=1280, height=720, fps=24,
                 bitrate=4000000, runner=subprocess.run, launcher=subprocess.Popen):
        if not isinstance(executable,str) or not executable or any(c in executable for c in '\r\n\0'):
            raise ValueError('Invalid camera executable')
        for name,value,lo,hi in [('width',width,320,1920),('height',height,240,1080),('fps',fps,1,30),('bitrate',bitrate,100000,10000000)]:
            if type(value) is not int or not lo<=value<=hi: raise ValueError('Invalid camera '+name)
        self.executable,self.width,self.height,self.fps,self.bitrate=executable,width,height,fps,bitrate
        self.runner,self.launcher=runner,launcher

    def detect(self):
        result=self.runner([self.executable,'--list-cameras'],capture_output=True,text=True,timeout=10,check=True)
        # Require a numbered sensor entry; an installed executable is not a camera.
        import re
        available=bool(re.search(r'^\s*\d+\s*:',result.stdout+'\n'+result.stderr,re.M))
        return {'available':available,'provider':'rpicam','width':self.width,'height':self.height,'fps':self.fps}

    def start(self, path):
        if not self.detect()['available']: raise RuntimeError('CAMERA_NOT_FOUND')
        camera=self.launcher([self.executable,'--nopreview','--codec','h264','--inline','--timeout','310000',
            '--width',str(self.width),'--height',str(self.height),'--framerate',str(self.fps),
            '--bitrate',str(self.bitrate),'--output','-'],stdin=subprocess.DEVNULL,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL)
        try:
            mux=self.launcher(['ffmpeg','-hide_banner','-loglevel','error','-n','-f','h264','-i','pipe:0',
                '-map','0:v:0','-c:v','copy','-movflags','+frag_keyframe+empty_moov','-f','mp4',str(path)],
                stdin=camera.stdout,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
        except BaseException:
            camera.kill(); camera.wait(timeout=5)
            raise
        finally:
            camera.stdout.close()
        return CameraProcess(camera,mux)
