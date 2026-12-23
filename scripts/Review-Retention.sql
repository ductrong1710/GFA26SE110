-- psql -X -v ON_ERROR_STOP=1 -v cutoff=<ISO-8601 timestamp with zone> -f scripts/Review-Retention.sql
-- Aggregate review only. No session identifiers, credentials or video bytes are returned.
BEGIN READ ONLY;
SET LOCAL statement_timeout = '30s';
WITH cutoff AS (
    SELECT :'cutoff'::timestamptz AS at
),
tokens AS (
    SELECT t.replaced_by_token_id IS NOT NULL OR EXISTS (
        SELECT FROM refresh_tokens parent WHERE parent.replaced_by_token_id = t.id
    ) AS in_chain
    FROM refresh_tokens t CROSS JOIN cutoff c
    WHERE c.at < CURRENT_TIMESTAMP AND t.expires_at < c.at
      AND (t.revoked_at IS NULL OR t.revoked_at < c.at)
),
parts AS (
    SELECT u.id, octet_length(p.content) AS bytes
    FROM device_media_uploads u
    JOIN uav_service_requests s ON s.id = u.service_id AND s.mission_id = u.mission_id
    JOIN device_media_chunks p ON p.upload_id = u.id
    CROSS JOIN cutoff c
    WHERE c.at < CURRENT_TIMESTAMP AND u.created_at < c.at AND u.video_id IS NULL
      AND s.acceptance_status = 'ACCEPTED' AND s.status = 'CLOSED'
      AND (SELECT max(h.at) FROM uav_service_history h
           WHERE h.request_id = s.id AND h.action = 'ACCEPTANCE_RECORDED') < c.at
      AND s.upload_status <> 'UPLOADING'
)
SELECT (SELECT at FROM cutoff) AS cutoff,
       (SELECT at < CURRENT_TIMESTAMP FROM cutoff) AS valid_cutoff,
       (SELECT count(*) FROM tokens WHERE NOT in_chain) AS isolated_expired_tokens,
       (SELECT count(*) FROM tokens WHERE in_chain) AS protected_chain_tokens,
       count(DISTINCT id) AS closed_unfinished_uploads,
       count(*) AS remaining_parts,
       coalesce(sum(bytes), 0) AS remaining_bytes
FROM parts;
COMMIT;
