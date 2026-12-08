CREATE TABLE ground_attempt_intents (
 mission_id INTEGER NOT NULL REFERENCES missions(id), sensor_node_id INTEGER NOT NULL,
 attempt_no INTEGER NOT NULL, started_at TEXT NOT NULL,
 PRIMARY KEY(mission_id,sensor_node_id,attempt_no)
);
