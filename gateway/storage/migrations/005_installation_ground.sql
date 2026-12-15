CREATE TABLE installation_sessions (
 session_id TEXT PRIMARY KEY, execution_id TEXT NOT NULL UNIQUE,
 origin TEXT NOT NULL, snapshot TEXT NOT NULL, started_at TEXT,
 state TEXT NOT NULL, closed INTEGER NOT NULL DEFAULT 0
);
CREATE UNIQUE INDEX installation_single_open ON installation_sessions(closed) WHERE closed=0;

CREATE TABLE installation_commands (
 request_id TEXT PRIMARY KEY, session_id TEXT NOT NULL REFERENCES installation_sessions(session_id),
 action TEXT NOT NULL, payload TEXT NOT NULL, payload_hash TEXT NOT NULL,
 receipts TEXT, created_at INTEGER NOT NULL
);
CREATE UNIQUE INDEX installation_single_pending ON installation_commands(session_id) WHERE receipts IS NULL;

CREATE TABLE installation_samples (
 session_id TEXT NOT NULL REFERENCES installation_sessions(session_id),
 request_id TEXT NOT NULL REFERENCES installation_commands(request_id),
 sample_key TEXT NOT NULL, device_code TEXT NOT NULL, record_id TEXT NOT NULL,
 source TEXT NOT NULL, node_acked INTEGER NOT NULL DEFAULT 0,
 PRIMARY KEY(session_id,sample_key)
);
CREATE INDEX installation_source ON installation_samples(device_code,record_id);
