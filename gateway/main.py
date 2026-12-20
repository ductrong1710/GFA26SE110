"""Run ground collection, diagnostics and durable delivery; aircraft control is unavailable."""
import argparse
import json
import logging
from pathlib import Path
import signal
import sys
import threading
import time
from gateway.backend.delivery import BackendClient
from gateway.core.config import Settings
from gateway.core.runtime import Runtime, exclusive
from gateway.missions.engine import MissionError
from gateway.network.routing import RoutedHttp, diagnose, clock_is_synced
from gateway.aircraft.safety import SafetyController as Aircraft, NOT_CONFIGURED
from gateway.storage.database import Store


def status(store):
    report = {'aircraft': NOT_CONFIGURED}
    for table,key in (("missions","state"),("telemetry","state"),("videos","state"),("outbox","state"),("measurements","synced")):
        report[table] = {row[0]:row[1] for row in store.query(f"SELECT {key},COUNT(*) FROM {table} GROUP BY {key}")}
    report['installation_ground'] = dict(store.query('''SELECT
        (SELECT COUNT(*) FROM installation_sessions WHERE closed=0) AS open_sessions,
        (SELECT COUNT(*) FROM installation_samples) AS records,
        (SELECT COUNT(*) FROM installation_commands WHERE receipts IS NULL) AS unconfirmed_commands,
        (SELECT COUNT(*) FROM installation_commands WHERE action='complete' AND delivery_state='RECEIVED') AS sealed
        ''')[0])
    report['installation_outbox'] = {
        'counts': dict(store.query("SELECT delivery_state,COUNT(*) FROM installation_commands GROUP BY delivery_state")),
        'unconfirmed': [dict(row) for row in store.query("""
            SELECT c.session_id,s.execution_id,c.request_id,c.action,c.delivery_state,c.attempts,c.last_error,
                   c.last_attempt_at,c.next_attempt,s.state AS session_state,s.closed
            FROM installation_commands c JOIN installation_sessions s ON s.session_id=c.session_id
            WHERE c.receipts IS NULL ORDER BY s.closed,c.created_at DESC LIMIT 20""")]
    }
    return report


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config",default="/etc/pi-gateway/gateway.json")
    subs = parser.add_subparsers(dest="action")
    setup = subs.add_parser('publish-setup', help='publish existing trusted ESP bootstrap credentials over authenticated HTTPS')
    setup.add_argument('device_code')
    setup.add_argument('--job-id', type=int, help='explicit installation setup scope; does not authorize collection')
    for action in ("simulate","dry-run","service","status","diagnose","gps-status","camera-status"):
        subs.add_parser(action)
    record = subs.add_parser('record-video',help='explicit bounded ground recording; never starts an aircraft')
    record.add_argument('mission_id',type=int)
    record.add_argument('--seconds',type=int,default=10)
    bench = subs.add_parser('bench')
    bench.add_argument('--video-mission',type=int,help='persisted mission that explicitly requests recording')
    bench.add_argument('--seconds',type=int,default=10,help='ground capture duration, 1-30 seconds')
    backup = subs.add_parser("backup")
    backup.add_argument("destination",type=Path)
    for action in ("flight","reconcile"):
        sub = subs.add_parser(action)
        sub.add_argument("mission_id",type=int)
        sub.add_argument("--confirm",required=True,help="exact local confirmation phrase from README")
    installation = subs.add_parser('retry-installation', help='release a held original request for online reconciliation')
    installation.add_argument('request_id')
    retry = subs.add_parser("retry-held")
    retry.add_argument("outbox_id",type=int)
    retry.add_argument('--kind',choices=('outbox','telemetry','video'),default='outbox')
    cancel = subs.add_parser('cancel')
    cancel.add_argument('mission_id',type=int)
    cancel.add_argument('--reason',required=True)
    args = parser.parse_args(argv)
    if args.action in (None,"simulate","dry-run"):
        from mocks.demo import run
        run(dry_run=args.action == "dry-run")
        return 0
    if args.action == 'flight':
        print(NOT_CONFIGURED, file=sys.stderr)
        return 2
    logging.basicConfig(level=logging.INFO,format="%(asctime)s %(levelname)s %(message)s")
    if args.action == 'service':
        cfg = Settings.load(args.config, preparing=True)
        if not cfg.api_key:
            from gateway.backend.pairing import wait_for_pairing
            with exclusive(cfg.data_dir):
                cfg = Settings.load(args.config, preparing=True)
                if cfg.gateway_id is None:
                    from gateway.backend.discovery import wait_for_discovery
                    wait_for_discovery(cfg, RoutedHttp.for_wan(cfg))
                    cfg = Settings.load(args.config, preparing=True)
                if not cfg.api_key:
                    wait_for_pairing(cfg, args.config, RoutedHttp.for_wan(cfg))
            cfg = Settings.load(args.config)
    else:
        cfg = Settings.load(args.config)
    if args.action == 'publish-setup':
        from gateway.backend.bootstrap import publish_setup
        backend = BackendClient(cfg.backend_url, cfg.gateway_id, cfg.gateway_code, cfg.api_key,
                                RoutedHttp.for_wan(cfg))
        try:
            publish_setup(cfg, backend, args.device_code, job_id=args.job_id)
        except Exception:
            print('Bootstrap publication failed. Check trusted-node scope, AP environment and Backend configuration.', file=sys.stderr)
            return 2
        print('Bootstrap published. Authorized users in the selected scope may copy it for 24 hours; credentials were not rotated.')
        return 0
    if args.action == 'diagnose':
        backend = BackendClient(cfg.backend_url,cfg.gateway_id,cfg.gateway_code,cfg.api_key,
                                RoutedHttp.for_wan(cfg))
        report = diagnose(cfg,backend)
        print(json.dumps(report,indent=2))
        return 0 if report.get('groundConnectivity') == 'AVAILABLE' else 1
    if args.action == 'retry-installation':
        from gateway.backend.installation_outbox import InstallationOutbox
        if not cfg.installation_ground_test_enabled:
            print('Installation testing is disabled.', file=sys.stderr)
            return 2
        origin = cfg.backend_url.rstrip('/') + f'/api/device/gateways/{cfg.gateway_id}'
        with exclusive(cfg.data_dir):
            store = Store(cfg.data_dir/"gateway.db", cfg.db_max_bytes, cfg.min_free_bytes)
            try:
                if not InstallationOutbox(store, time.time).release(args.request_id, origin):
                    print('No matching held command in an open session.', file=sys.stderr)
                    return 2
            finally:
                store.close()
        print('Original command queued for online verification on the next service tick.')
        return 0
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
            if args.action == 'camera-status':
                if runtime.camera is None: raise ValueError('CAMERA_DISABLED')
                print(json.dumps(runtime.camera.detect()))
                return 0
            if args.action == 'record-video':
                from gateway.video.policy import recording_policy
                if runtime.camera is None: raise ValueError('CAMERA_DISABLED')
                if runtime.safety.airborne_possible: raise MissionError('Resolve recovery before ground recording')
                if not clock_is_synced(): raise ValueError('Synchronize system time before recording')
                rows=runtime.store.query("SELECT plan FROM missions WHERE id=? AND state IN ('READY','EXECUTING') AND result IS NULL",(args.mission_id,))
                if not rows: raise ValueError('A current persisted mission is required')
                policy=recording_policy(runtime.media_client,json.loads(rows[0]['plan']),cfg.gateway_id,args.seconds)
                media_id=runtime.recorder.start(args.mission_id,requested=True,
                    metadata={k:policy[k] for k in ('serviceId','planRevision')},max_bytes=policy['maxBytes'])
                stopped=threading.Event()
                failures=[]
                def finish():
                    try: runtime.recorder.stop()
                    except Exception as exc: failures.append(type(exc).__name__)
                    finally: stopped.set()
                timer=threading.Timer(args.seconds,finish); timer.start()
                try:
                    runtime.listen()
                    while not stopped.is_set():
                        runtime.tick()
                        stopped.wait(.2)
                finally:
                    timer.cancel(); timer.join()
                    runtime.recorder.stop(reason='Recording command interrupted')
                row=runtime.store.query('SELECT state FROM videos WHERE id=?',(media_id,))[0]
                if failures or row['state'] not in ('FINALIZED','UPLOADING','UPLOADED','HELD'): raise RuntimeError('Recording failed; inspect retained video status')
                print(json.dumps({'mediaId':media_id,'state':row['state'],'aircraft':NOT_CONFIGURED}))
                return 0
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
                if args.video_mission is not None and runtime.camera is not None:
                    raise ValueError('Use record-video with fresh Backend policy for CSI capture')
                if not 1 <= args.seconds <= 30:
                    raise ValueError('ground capture duration must be 1-30 seconds')
                if args.video_mission is not None:
                    rows = runtime.store.query('SELECT plan FROM missions WHERE id=?',(args.video_mission,))
                    if not rows or json.loads(rows[0]['plan']).get('recordVideo') is not True:
                        raise ValueError('ground video requires a persisted mission with recordVideo=true')
                if runtime.safety.airborne_possible:
                    raise MissionError('resolve recovery before ground testing')
                print(json.dumps(runtime.safety.snapshot()))
                if args.video_mission is not None:
                    try:
                        runtime.recorder.start(args.video_mission,requested=True)
                        time.sleep(args.seconds)
                    finally:
                        runtime.recorder.stop()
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
