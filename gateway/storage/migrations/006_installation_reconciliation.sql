-- Retain the original v5 command and sample rows, including ambiguous unconfirmed work.
ALTER TABLE installation_commands ADD COLUMN delivery_state TEXT NOT NULL DEFAULT 'PENDING'
    CHECK(delivery_state IN ('PENDING','SENDING','RETRY','HELD','RECEIVED'));
ALTER TABLE installation_commands ADD COLUMN attempts INTEGER NOT NULL DEFAULT 0;
ALTER TABLE installation_commands ADD COLUMN last_attempt_at INTEGER;
ALTER TABLE installation_commands ADD COLUMN next_attempt INTEGER NOT NULL DEFAULT 0;
ALTER TABLE installation_commands ADD COLUMN last_error TEXT;
ALTER TABLE installation_commands ADD COLUMN confirmed_at INTEGER;
ALTER TABLE installation_samples ADD COLUMN ack_requested INTEGER NOT NULL DEFAULT 0;

UPDATE installation_commands SET delivery_state='RECEIVED' WHERE receipts IS NOT NULL;
UPDATE installation_commands SET delivery_state='HELD',last_error='SESSION_CLOSED'
 WHERE receipts IS NULL AND session_id IN (SELECT session_id FROM installation_sessions WHERE closed=1);

-- Locally immutable identities. A retry may update only delivery metadata.
CREATE TRIGGER installation_fixed_scope
BEFORE UPDATE OF session_id,execution_id,origin,snapshot ON installation_sessions
BEGIN SELECT RAISE(ABORT,'immutable installation scope'); END;

CREATE TRIGGER installation_fixed_command
BEFORE UPDATE OF request_id,session_id,action,payload,payload_hash,created_at ON installation_commands
BEGIN SELECT RAISE(ABORT,'immutable installation command'); END;

CREATE TRIGGER installation_confirmed
BEFORE UPDATE ON installation_commands WHEN OLD.receipts IS NOT NULL
BEGIN SELECT RAISE(ABORT,'immutable installation receipt'); END;

CREATE TRIGGER installation_fixed_source
BEFORE UPDATE OF session_id,request_id,sample_key,device_code,record_id,source ON installation_samples
BEGIN SELECT RAISE(ABORT,'immutable installation source'); END;

CREATE TRIGGER installation_source_owner
BEFORE INSERT ON installation_samples
WHEN NOT EXISTS (SELECT 1 FROM installation_commands
                 WHERE request_id=NEW.request_id AND session_id=NEW.session_id
                   AND action='records' AND receipts IS NULL)
  OR EXISTS (SELECT 1 FROM installation_samples
             WHERE device_code=NEW.device_code AND record_id=NEW.record_id)
  OR EXISTS (SELECT 1 FROM installation_samples WHERE sample_key=NEW.sample_key)
BEGIN SELECT RAISE(ABORT,'installation source conflict'); END;

CREATE INDEX installation_receipt_lookup ON installation_samples(sample_key);
CREATE INDEX installation_request_lookup ON installation_samples(request_id);

-- Read-only per-channel audit. Derive IDs from the exact saved scope, never today's wiring.
CREATE VIEW installation_evidence AS
SELECT s.session_id,s.execution_id,c.request_id,c.payload_hash,c.delivery_state,c.attempts,
       a.sample_key,a.device_code,a.record_id,a.node_acked,
       json_extract(r.value,'$.sequence') AS sequence,
       json_extract(r.value,'$.registrationId') AS registration_id,
       json_extract(r.value,'$.configurationId') AS configuration_id,
       json_extract(r.value,'$.configurationVersion') AS configuration_version,
       json_extract(r.value,'$.configurationHash') AS configuration_hash,
       json_extract(r.value,'$.measuredAt') AS measured_at,
       json_extract(r.value,'$.collectedAt') AS collected_at,
       json_extract(d.value,'$.serialId') AS serial_id,
       json_extract(d.value,'$.serial') AS serial,
       json_extract(ch.value,'$.channelId') AS channel_id,
       json_extract(m.value,'$.channelCode') AS channel_code,
       json_extract(m.value,'$.qualityStatus') AS quality_status,
       json_extract(m.value,'$.value') AS value,
       receipt.value AS receipt_key
FROM installation_sessions s
JOIN installation_commands c ON c.session_id=s.session_id AND c.action='records'
JOIN installation_samples a ON a.session_id=s.session_id AND a.request_id=c.request_id
JOIN json_each(c.payload,'$.records') r ON json_extract(r.value,'$.recordId')=a.record_id
JOIN json_each(s.snapshot,'$.scope.targets') t
  ON json_extract(t.value,'$.registrationId')=json_extract(r.value,'$.registrationId')
JOIN json_each(r.value,'$.measurements') m
JOIN json_each(t.value,'$.sensors') d
  ON json_extract(d.value,'$.serial')=json_extract(m.value,'$.sensorInstanceCode')
JOIN json_each(d.value,'$.channels') ch
  ON json_extract(ch.value,'$.channelCode')=json_extract(m.value,'$.channelCode')
LEFT JOIN json_each(c.receipts) receipt ON receipt.value=a.sample_key;
