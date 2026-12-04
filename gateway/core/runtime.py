"""Ground worker lifecycle and exclusive ownership of the data directory."""
from contextlib import contextmanager
from datetime import datetime, timezone
from dataclasses import asdict
import json
import logging
import os
import sqlite3
import threading
import time
from gateway.backend.delivery import BackendClient, ResultWorker, SyncWorker, TelemetryWorker
from gateway.missions.engine import MissionEngine
from gateway.navigation.gps import NmeaReceiver
from gateway.network.routing import RoutedHttp, clock_is_synced, read_sensor_rssi
from gateway.aircraft.safety import SafetyController as Aircraft
from gateway.sensors.collection import Collector, RegistrationRegistry, make_server
from gateway.storage.database import Store
from gateway.video.media import VideoRecorder, VideoUploader, MediaClient

LOG = logging.getLogger("gateway")


@contextmanager
def exclusive(directory):
    directory.mkdir(parents=True,exist_ok=True)
    with (directory/"process.lock").open("a+b") as lock:
        try:
            if os.name == "nt":
                import msvcrt
                lock.seek(0)
                msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
            else:
                import fcntl
                fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
        except OSError as exc:
            raise RuntimeError("another gateway process owns this data directory") from exc
        yield


class Runtime:
    def __init__(self,cfg,*,service=True):
        self.cfg = cfg
        self.store = Store(cfg.data_dir/"gateway.db",cfg.db_max_bytes,cfg.min_free_bytes)
        self.safety = Aircraft(cfg)
        self.gps = NmeaReceiver(cfg.gps)
        if service:
            self.safety.ground_test = True
        self.registry = RegistrationRegistry(self.store,cfg.trusted_nodes,cfg.sensor_subnet)
        self.sensor_http = RoutedHttp(cfg.sensor_interface,cfg.sensor_ip,timeout=2,max_response=12288)
        self.collector = Collector(self.store,self.registry,self.sensor_http,clock_is_synced, wifi=cfg.wifi,
                                   rssi_source=lambda node: read_sensor_rssi(cfg.sensor_interface, node['ip']))
        wan = RoutedHttp(cfg.wan_interface,cfg.wan_ip,timeout=4)
        self.backend = BackendClient(cfg.backend_url,cfg.gateway_id,cfg.gateway_code,cfg.api_key,wan)
        self.recorder = VideoRecorder(self.store,cfg.data_dir/"video",
            max_bytes=cfg.video_max_bytes,min_free_bytes=cfg.min_free_bytes)
        media_client = MediaClient(cfg.backend_url,cfg.gateway_code,cfg.api_key,wan)
        self.uploader = VideoUploader(self.store,media_client,contract_enabled=cfg.media_contract_enabled)
        self.engine = MissionEngine(self.store,self.backend,self.safety,self.collector,self.recorder,uav_id=cfg.uav_id)
        self.sync = SyncWorker(self.store,self.backend)
        self.telemetry = TelemetryWorker(self.store,self.backend)
        self.result = ResultWorker(self.store,self.backend)
        self.recorder.recover()
        self.engine.recover()
        self._schedule = {}
        self.server = None
        self._gps_stop = threading.Event()
        self._gps_logger = None

    def listen(self):
        self.server = make_server(self.registry,self.cfg.sensor_ip,80)
        self._listener = threading.Thread(target=self.server.serve_forever,name="registration",daemon=True)
        self._listener.start()

    def _every(self,name,interval,fn):
        now = time.monotonic()
        due,failures = self._schedule.get(name,(0,0))
        if now < due:
            return
        try:
            fn()
        except (OSError,ValueError,RuntimeError,sqlite3.Error) as exc:
            failures = min(failures+1,6)
            LOG.warning("%s delayed (%s)",name,type(exc).__name__)
            if name == 'heartbeat':
                LOG.warning('Backend unavailable: ground collection continues. '
                            'Run diagnose to check WAN/authentication; aircraft controller is not configured.')
        else:
            failures = 0
        self._schedule[name] = (now+min(300,interval*2**failures), failures)

    def _collect(self):
        # Ground samples keep a null mission; an unconsumed schedule cannot own them.
        for node in self.registry.online():
            try:
                self.collector.collect(node["deviceCode"])
            except (ValueError,OSError) as exc:
                LOG.warning("node collection delayed (%s)",type(exc).__name__)

    def _download(self):
        if not self.store.query("SELECT 1 FROM missions WHERE state NOT IN ('REPORTED','RETIRED','CANCELLED','COMPLETED','FAILED')"):
            self.engine.download()
        elif self.store.query("SELECT 1 FROM missions WHERE state='DOWNLOADED'"):
            self.engine.download()
        elif self.store.query("SELECT 1 FROM missions WHERE state='READY'"):
            # Poll /next for cancellations or revised plans without producing readiness/flight permission.
            self.engine.download()

    def _gps_position(self, *, wait=True):
        self.gps.start()
        fix = (self.gps.wait_ready() if self.cfg.gps.transport == 'udp' else self.gps.next_fix(time.monotonic())) if wait else self.gps.snapshot()
        position = {'source': self.cfg.gps.source, 'ageSeconds': time.time()-fix.epoch, **asdict(fix)}
        if self.cfg.gps.transport == 'udp' and self.gps._transport is not None:
            position['link'] = self.gps._transport.protocol.status()
        self.store.check_space()
        self.store.execute('INSERT INTO recovery_journal(mission_id,state,details,created_at) VALUES(NULL,?,?,?)',
                           ('GPS_POSITION', json.dumps(position),
                            datetime.now(timezone.utc).isoformat()))
        return position

    def start_gps_log(self):
        if self.cfg.gps.enabled and self._gps_logger is None:
            self.gps.start()  # Bind/permission failures must fail startup rather than silently omit GPS.
            self._gps_logger = threading.Thread(target=self._log_positions, name='gps-log', daemon=True)
            self._gps_logger.start()

    def _log_positions(self):
        while not self._gps_stop.is_set():
            started = time.monotonic()
            try:
                position = self._gps_position(wait=False)
                LOG.info('GPS_POSITION %s', json.dumps(position))
            except (OSError, RuntimeError, ValueError, sqlite3.Error) as exc:
                LOG.warning('GPS_POSITION unavailable source=%s reason=%s', self.cfg.gps.source, exc)
            self._gps_stop.wait(max(0, 3 - (time.monotonic() - started)))

    def tick(self):
        if self.safety.airborne_possible:
            return
        self._every("heartbeat",30,self.backend.heartbeat)
        self._every("mission",30,self._download)
        self._every("collection",10,self._collect)
        self._every("sensor sync",5,self.sync.run_once)
        self._every("terminal result",5,self.result.run_once)
        self._every("telemetry",5,self.telemetry.run_once)
        self._every("video",30,self.uploader.upload_next)

    def close(self):
        if self.server:
            self.server.shutdown()
            self.server.server_close()
            self._listener.join()
        self.safety.close()
        self._gps_stop.set()
        if self._gps_logger:
            self._gps_logger.join()
        self.gps.close()
        self.store.close()


