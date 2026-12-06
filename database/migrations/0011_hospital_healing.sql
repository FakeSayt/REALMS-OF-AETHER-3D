-- 0011: Hospital healing queue, configurable initial balance rules, and history
-- PostgreSQL 15+

BEGIN;

CREATE TABLE hospital_rules (
    id SMALLINT PRIMARY KEY CHECK (id = 1),
    capacity_per_hospital_level BIGINT NOT NULL CHECK (capacity_per_hospital_level > 0),
    food_cost_per_troop BIGINT NOT NULL CHECK (food_cost_per_troop >= 0),
    gold_cost_per_troop BIGINT NOT NULL CHECK (gold_cost_per_troop >= 0),
    seconds_per_troop INTEGER NOT NULL CHECK (seconds_per_troop > 0)
);

-- Initial tuning values are deliberately data-driven and can be rebalanced without
-- changing service code. Capacity is the maximum wounded count in one healing batch.
INSERT INTO hospital_rules
    (id, capacity_per_hospital_level, food_cost_per_troop, gold_cost_per_troop, seconds_per_troop)
VALUES (1, 1000, 1, 1, 2);

CREATE TABLE hospital_healing_queue (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    troop_id TEXT NOT NULL,
    quantity BIGINT NOT NULL CHECK (quantity > 0),
    started_at TIMESTAMPTZ NOT NULL,
    completes_at TIMESTAMPTZ NOT NULL,
    food_cost BIGINT NOT NULL CHECK (food_cost >= 0),
    gold_cost BIGINT NOT NULL CHECK (gold_cost >= 0),
    command_idempotency_key TEXT NOT NULL UNIQUE,
    FOREIGN KEY (character_id, troop_id)
        REFERENCES character_troops(character_id, troop_id) ON DELETE CASCADE,
    CHECK (completes_at > started_at),
    UNIQUE (character_id)
);

CREATE INDEX ix_hospital_healing_completion
    ON hospital_healing_queue (completes_at);

CREATE TABLE hospital_healing_history (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    troop_id TEXT NOT NULL REFERENCES troop_definitions(id) ON DELETE RESTRICT,
    quantity BIGINT NOT NULL CHECK (quantity > 0),
    completed_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    command_idempotency_key TEXT NOT NULL UNIQUE
);

CREATE INDEX ix_hospital_healing_history_character
    ON hospital_healing_history (character_id, completed_at DESC);

COMMIT;
