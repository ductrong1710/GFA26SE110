-- All pre-upgrade samples retain their original ESP queue ACK obligation.
ALTER TABLE installation_samples ADD COLUMN node_ack_required INTEGER NOT NULL DEFAULT 1
    CHECK (node_ack_required IN (0, 1));
