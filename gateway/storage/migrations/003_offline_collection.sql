CREATE TABLE offline_grants (
 mission_id INTEGER PRIMARY KEY REFERENCES missions(id), boot_session_id TEXT NOT NULL,
 origin TEXT NOT NULL, gateway_id INTEGER NOT NULL, anchor_json TEXT NOT NULL,
 midpoint_ns INTEGER NOT NULL, last_ns INTEGER NOT NULL, observed_rtt_ms INTEGER NOT NULL,
 grant_json TEXT, blocked INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE measurement_evidence (
 record_id TEXT PRIMARY KEY REFERENCES measurements(record_id), payload TEXT NOT NULL
);
