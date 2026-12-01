"""Run the offline service, bench checks, or one explicitly confirmed mission."""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
from dataclasses import asdict
import json
import logging
import os
from pathlib import Path
import signal
import sqlite3
import threading
import time

from .backend import BackendClient, ResultWorker, SyncWorker, TelemetryWorker
from .config import Settings
from .missions import MissionEngine, MissionError
from .gps import GpsNavigator, NmeaReceiver
from .network import RoutedHttp, check_route, clock_is_synced, diagnose, read_sensor_rssi
from .sensors import Collector, RegistrationRegistry, make_server
from .storage import Store
from .video import VideoRecorder, VideoUploader, MediaClient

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


class Aircraft:
    """Permit service startup while the aircraft and its interface are offline."""
    def __init__(self,settings):
        self.settings = settings
        self.ground_test = settings.ground_test or settings.dry_run
        self._device = None
        self._recovery = False

    @property
    def airborne_possible(self):
        return self._recovery or bool(self._device and self._device.airborne_possible)

    def open(self):
        if self._device is None:
            from .tello import SafetyController
            cfg = self.settings
            check_route("192.168.10.1",cfg.tello_interface,cfg.tello_ip)
            self._device = SafetyController(cfg.tello_ip,ground_test=self.ground_test,
                                           min_battery=cfg.battery_min, interface=cfg.tello_interface)
            if self._recovery:
                self._device.recover()
        return self._device

    def recover(self):
        self._recovery = True
        if self._device:
            self._device.recover()

    def confirm_ground(self):
        self.open().confirm_ground()
        self._recovery = False

    def preflight(self):
        if not clock_is_synced():
            raise MissionError('synchronized system clock required for launch')
        self.open().preflight()

    def __getattr__(self,name):
        if name.startswith("_"):
            raise AttributeError(name)
        return getattr(self.open(),name)

    def close(self):
        if self._device:
            self._device.close()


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
        self.recorder = VideoRecorder(self.store,cfg.data_dir/"video",self.safety,
            input_url=f"udp://0.0.0.0:11111?localaddr={cfg.tello_ip}&sources=192.168.10.1&fifo_size=4096&overrun_nonfatal=1",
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
                LOG.warning('Backend unavailable: scheduled launch needs live ready/consume; '
                            'ground collection continues. Run diagnose to check WAN/authentication.')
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


def status(store):
    report = {}
    for table,key in (("missions","state"),("telemetry","state"),("videos","state"),("outbox","state"),("measurements","synced")):
        report[table] = {row[0]:row[1] for row in store.query(f"SELECT {key},COUNT(*) FROM {table} GROUP BY {key}")}
    return report


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config",default="/etc/pi-gateway/gateway.json")
    subs = parser.add_subparsers(dest="action")
    for action in ("simulate","dry-run","service","status","diagnose","gps-status"):
        subs.add_parser(action)
    bench = subs.add_parser('bench')
    bench.add_argument('--video-mission',type=int,help='persisted mission that explicitly requests recording')
    bench.add_argument('--seconds',type=int,default=10,help='ground capture duration, 1-30 seconds')
    backup = subs.add_parser("backup")
    backup.add_argument("destination",type=Path)
    for action in ("flight","reconcile"):
        sub = subs.add_parser(action)
        sub.add_argument("mission_id",type=int)
        sub.add_argument("--confirm",required=True,help="exact local confirmation phrase from README")
        if action == 'flight':
            sub.add_argument('--gps', action='store_true', help='opt into GPS correction for this mission only')
            sub.add_argument('--heading-deg', type=float, help='measured true-north bearing of mission forward axis')
            sub.add_argument('--yaw-sign', type=int, choices=(-1, 1), help='verified sign of clockwise yaw change')
            sub.add_argument('--gps-error-m', type=float, help='measured position error, at least 2.5m')
    retry = subs.add_parser("retry-held")
    retry.add_argument("outbox_id",type=int)
    retry.add_argument('--kind',choices=('outbox','telemetry','video'),default='outbox')
    cancel = subs.add_parser('cancel')
    cancel.add_argument('mission_id',type=int)
    cancel.add_argument('--reason',required=True)
    args = parser.parse_args(argv)
    if args.action in (None,"simulate","dry-run"):
        from mocks.demo import run
        run(gps_approach=args.action == "dry-run")
        return 0
    logging.basicConfig(level=logging.INFO,format="%(asctime)s %(levelname)s %(message)s")
    cfg = Settings.load(args.config)
    if args.action == 'diagnose':
        backend = BackendClient(cfg.backend_url,cfg.gateway_id,cfg.gateway_code,cfg.api_key,
                                RoutedHttp(cfg.wan_interface,cfg.wan_ip,timeout=4))
        report = diagnose(cfg,backend)
        print(json.dumps(report,indent=2))
        return 0 if report['launchConnectivity'] == 'AVAILABLE' else 1
    if args.action in ("status","backup"):
        store = Store(cfg.data_dir/"gateway.db",cfg.db_max_bytes,cfg.min_free_bytes)
        try:
            if args.action == "backup":
                store.backup(args.destination)
            else:
                print(json.dumps(status(store),indent=2))
        finally:
            store.close()
        return 0
    with exclusive(cfg.data_dir):
        runtime = Runtime(cfg,service=args.action != "flight")
        try:
            if args.action == "retry-held":
                if args.kind == 'video':
                    runtime.store.execute("UPDATE videos SET state='UPLOADING' WHERE id=? AND state='HELD'",(args.outbox_id,))
                else:
                    table = 'telemetry' if args.kind == 'telemetry' else 'outbox'
                    runtime.store.execute(f"UPDATE {table} SET state='PENDING',next_attempt=0 WHERE id=? AND state='HELD'",(args.outbox_id,))
            elif args.action == 'cancel':
                runtime.engine.cancel(args.mission_id,args.reason)
            elif args.action == "reconcile":
                if args.confirm != f"LANDED {args.mission_id}":
                    parser.error("physical ground inspection confirmation required")
                runtime.engine.reconcile(args.mission_id,operator_confirmed=True)
            elif args.action == 'gps-status':
                print(json.dumps(runtime._gps_position(),indent=2))
            elif args.action == "bench":
                if not 1 <= args.seconds <= 30:
                    raise ValueError('ground capture duration must be 1-30 seconds')
                if args.video_mission is not None:
                    rows = runtime.store.query('SELECT plan FROM missions WHERE id=?',(args.video_mission,))
                    if not rows or json.loads(rows[0]['plan']).get('recordVideo') is not True:
                        raise ValueError('ground video requires a persisted mission with recordVideo=true')
                if runtime.safety.airborne_possible:
                    raise MissionError('resolve recovery before ground testing')
                runtime.safety.prepare()
                print(json.dumps(runtime.safety.snapshot()))
                if args.video_mission is not None:
                    try:
                        runtime.recorder.start(args.video_mission,requested=True)
                        time.sleep(args.seconds)
                    finally:
                        runtime.recorder.stop()
            elif args.action == "flight":
                if cfg.dry_run or cfg.ground_test or args.confirm != f"FLY {args.mission_id}":
                    parser.error("flight requires DRY_RUN=false, ground test disabled and matching operator confirmation; use dry-run for ground simulation")
                runtime.listen()
                plan = runtime.engine.download()
                if not plan or plan["id"] != args.mission_id:
                    raise MissionError("selected mission does not match the downloaded plan")
                if args.gps:
                    runtime.gps.start()
                    runtime.start_gps_log()
                    navigation = GpsNavigator(runtime.gps,runtime.safety,runtime.store, approach_radius_m=cfg.navigation.collection_radius_m)
                    LOG.info("WAITING_GPS mission=%s", plan['id'])
                    navigation.calibrate(plan,args.heading_deg,args.yaw_sign,args.gps_error_m)
                    LOG.info("GPS_READY mission=%s", plan['id'])
                    runtime.engine.gps_navigation = navigation
                deadline = time.monotonic()+660
                while time.monotonic() < deadline:
                    response = runtime.engine.ready()
                    if response["state"] == "READY_TO_START":
                        print(json.dumps(runtime.engine.launch(operator_confirmed=True)))
                        break
                    if response["state"] not in ("AWAITING_CONFIRMATION","WAITING_FOR_TIME","WAITING_FOR_GATEWAY"):
                        raise MissionError("mission is no longer eligible")
                    time.sleep(5)
                else:
                    raise MissionError("no fresh launch approval in operator window")
            else:
                runtime.listen()
                runtime.start_gps_log()
                stop = threading.Event()
                for sig in (signal.SIGTERM,signal.SIGINT):
                    signal.signal(sig,lambda *_:stop.set())
                while not stop.is_set():
                    runtime.tick()
                    stop.wait(1)
        finally:
            runtime.close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
