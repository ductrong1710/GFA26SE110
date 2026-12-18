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
from gateway.backend.catalog import CatalogWorker
from gateway.backend.installation import InstallationGroundTest
from gateway.backend.provisioning import ProvisioningWorker
from gateway.backend.managed_setup import ManagedSetup
from gateway.backend.offline import OfflineCollection
from gateway.backend.targets import AuthorizedCollectionTargets, CollectionAuthorizationError
from gateway.missions.engine import MissionEngine
from gateway.missions.ground import GroundCollection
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
        wan = RoutedHttp.for_wan(cfg)
        self.backend = BackendClient(cfg.backend_url,cfg.gateway_id,cfg.gateway_code,cfg.api_key,wan)
        self.authorization = AuthorizedCollectionTargets(self.backend, cfg.trusted_nodes, store=self.store,
            refresh_seconds=cfg.collection_targets_refresh_seconds)
        self.collector.authorization = self.authorization
        from gateway.video.camera import CameraProvider
        self.camera = CameraProvider(executable=cfg.camera_executable,width=cfg.camera_width,height=cfg.camera_height,
            fps=cfg.camera_fps,bitrate=cfg.camera_bitrate) if cfg.camera_enabled else None
        self.recorder = VideoRecorder(self.store,cfg.data_dir/"video",
            max_bytes=cfg.video_max_bytes,min_free_bytes=cfg.min_free_bytes,provider=self.camera)
        media_client = MediaClient(cfg.backend_url,cfg.gateway_code,cfg.api_key,wan)
        self.media_client = media_client
        self.uploader = VideoUploader(self.store,media_client,contract_enabled=cfg.media_contract_enabled)
        self.engine = MissionEngine(self.store,self.backend,self.safety,self.collector,self.recorder,uav_id=cfg.uav_id,
                                    authorization=self.authorization, ground_collection_enabled=cfg.ground_collection_enabled)
        self.ground = GroundCollection(self.engine)
        self.sync = SyncWorker(self.store,self.backend)
        self.telemetry = TelemetryWorker(self.store,self.backend)
        self.result = ResultWorker(self.store,self.backend)
        self.catalog = CatalogWorker(self.store, self.collector, self.backend)
        self.installation = (InstallationGroundTest(self.store, self.collector, self.backend, self.catalog)
                             if cfg.installation_ground_test_enabled else None)
        self.provisioning = ProvisioningWorker(self.store, self.collector, self.backend)
        self.managed_setup = ManagedSetup(cfg, self.backend, self.registry, self.authorization) if cfg.managed_setup_enabled else None
        self.offline = OfflineCollection(self.store,self.backend,cfg.trusted_nodes) if cfg.offline_collection_enabled else None
        self.recorder.recover()
        self.engine.recover()
        self._schedule = {}
        self.server = None
        self._gps_stop = threading.Event()
        self._gps_logger = None
        self._setup_thread = None
        self._heartbeat_thread = None
        self._setup_stop = threading.Event()

    def listen(self):
        self.server = make_server(self.registry,self.cfg.sensor_ip,80)
        self._listener = threading.Thread(target=self.server.serve_forever,name="registration",daemon=True)
        self._listener.start()
        if self.managed_setup and self.installation is not None:
            # Keep online enrollment current even when a ground test spans several WAN calls.
            self._setup_thread = threading.Thread(target=self._refresh_setup, name="setup-targets", daemon=True)
            self._setup_thread.start()
            self._heartbeat_thread = threading.Thread(target=self._heartbeat_loop, name="installation-heartbeat", daemon=True)
            self._heartbeat_thread.start()

    def _heartbeat_loop(self):
        while not self._setup_stop.is_set():
            self._every("heartbeat", 30, self.backend.heartbeat)
            self._setup_stop.wait(1)

    def _refresh_setup(self):
        while not self._setup_stop.is_set():
            started = time.monotonic()
            try:
                self.managed_setup.refresh_targets()
            except (OSError, ValueError, RuntimeError, sqlite3.Error) as exc:
                LOG.warning("setup targets delayed (%s)", type(exc).__name__)
            # The lease starts before the HTTP request, not after its response.
            self._setup_stop.wait(max(1, 20 - (time.monotonic() - started)))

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
                LOG.warning('Backend unavailable: new collection requires online authority or an enabled valid boot-bound offline grant; pending data is retained. '
                            'Run diagnose to check WAN/authentication; aircraft controller is not configured.')
        else:
            failures = 0
        self._schedule[name] = (now+min(300,interval*2**failures), failures)

    def _collect(self):
        if self.ground.step():
            return
        # A grant authorizes only collection, never launch readiness/consume or flight.
        missions = self.store.query("SELECT id,plan FROM missions WHERE state='READY' AND result IS NULL AND COALESCE(json_extract(plan,'$.executionMode'),'UAV_FLIGHT')<>'GROUND_COLLECTION'") if self.offline else []
        if len(missions) == 1:
            mission_id = missions[0]['id']
            for target in json.loads(missions[0]['plan'])['targets']:
                try:
                    self.collector.collect(target['deviceCode'],mission_id,offline=self.offline)
                except (OSError,ValueError) as exc:
                    LOG.warning('offline collection delayed mission=%s reason=%s',mission_id,type(exc).__name__)
            return
        if self.offline:
            return  # An explicitly enabled mission-grant mode has no unscoped fallback.
        # Ordinary ground samples retain a null mission and need current online authority.
        for node in self.registry.online():
            try:
                self.collector.collect(node["deviceCode"])
            except (ValueError,OSError) as exc:
                reason = str(exc) if isinstance(exc, CollectionAuthorizationError) else type(exc).__name__
                LOG.warning("node collection delayed device=%s reason=%s", node['deviceCode'], reason)

    def _prepare_offline(self):
        rows=self.store.query("SELECT id FROM missions WHERE state='READY' AND result IS NULL AND COALESCE(json_extract(plan,'$.executionMode'),'UAV_FLIGHT')<>'GROUND_COLLECTION'")
        if len(rows)==1:
            self.offline.prepare(rows[0]['id'])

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
        if not self._heartbeat_thread:
            self._every("heartbeat",30,self.backend.heartbeat)
        managed_test = self._setup_thread and self.installation is not None
        if managed_test:
            self._every('installation ground test', 3, self.installation.step)
            active = self.store.query("SELECT state FROM installation_sessions WHERE closed=0 LIMIT 1")
            if active:
                # A prepared test already has a pinned cluster. Keep firmware
                # relay available but avoid competing reconcile writes.
                if active[0]['state'] == 'PREPARED' and self.cfg.provisioning_enabled:
                    self._every('provisioning ACK',5,self.provisioning.run_once)
                    self._every('sensor provisioning',10,self.provisioning.poll_once)
                return
        if self.managed_setup:
            setup = self.managed_setup.publish_current if self._setup_thread else self.managed_setup.poll_once
            self._every("managed setup",30,setup)
        if self.installation is not None:
            # Dedicated online commissioning mode. No mission, offline grant or operational fetch.
            if not managed_test:
                self._every('installation ground test', 3, self.installation.step)
        else:
            self._every('collection targets',self.cfg.collection_targets_refresh_seconds,self.authorization.refresh)
            self._every("mission",30,self._download)
            if self.offline:
                self._every('offline grant',10,self._prepare_offline)
            self._every("collection",10,self._collect)
            self._every("sensor sync",5,self.sync.run_once)
            self._every("terminal result",5,self.result.run_once)
            self._every("telemetry",5,self.telemetry.run_once)
            self._every("video",30,self.uploader.upload_next)
        if self.cfg.driver_catalog_enabled:
            self._every('driver manifest',30,self.catalog.poll_once)
            self._every('driver report',5,self.catalog.run_once)
        if self.cfg.provisioning_enabled:
            self._every('provisioning ACK',5,self.provisioning.run_once)
            self._every('sensor provisioning',10,self.provisioning.poll_once)

    def close(self):
        self._setup_stop.set()
        if self._setup_thread:
            self._setup_thread.join()
        if self._heartbeat_thread:
            self._heartbeat_thread.join()
        try:
            self.recorder.close()
        finally:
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
