-- 0002: Castle buildings, fixed slots, construction queues, and offline storage caps
-- PostgreSQL 15+

BEGIN;

CREATE TABLE building_definitions (
    id TEXT PRIMARY KEY,
    display_name TEXT NOT NULL,
    slot_index SMALLINT NOT NULL UNIQUE CHECK (slot_index BETWEEN 1 AND 20),
    category TEXT NOT NULL,
    max_level SMALLINT NOT NULL DEFAULT 50 CHECK (max_level = 50),
    required_castle_level SMALLINT NOT NULL DEFAULT 1
        CHECK (required_castle_level BETWEEN 1 AND 50),
    is_available_in_initial_release BOOLEAN NOT NULL DEFAULT TRUE
);

INSERT INTO building_definitions
    (id, display_name, slot_index, category, required_castle_level)
VALUES
    ('main_castle', 'Main Castle', 1, 'core', 1),
    ('barracks', 'Barracks', 2, 'military', 1),
    ('academy', 'Academy', 3, 'research', 1),
    ('farm', 'Farm', 4, 'economy', 1),
    ('sawmill', 'Sawmill', 5, 'economy', 1),
    ('quarry', 'Quarry', 6, 'economy', 1),
    ('gold_mine', 'Gold Mine', 7, 'economy', 1),
    ('dragon_sanctuary', 'Dragon Sanctuary', 8, 'dragons', 5),
    ('hospital', 'Hospital', 9, 'military', 1),
    ('embassy', 'Embassy', 10, 'alliance', 3),
    ('warehouse', 'Warehouse', 11, 'economy', 1),
    ('workshop', 'Workshop', 12, 'crafting', 3),
    ('market', 'Market', 13, 'economy', 3),
    ('forge', 'Forge', 14, 'crafting', 5),
    ('castle_walls', 'Castle Walls', 15, 'defense', 1),
    ('defense_towers', 'Defense Towers', 16, 'defense', 3),
    ('technology_obelisk', 'Technology Obelisk', 17, 'research', 10),
    ('harbor', 'Harbor', 18, 'special', 15),
    ('magic_portal', 'Magic Portal', 19, 'special', 20),
    ('event_buildings', 'Event Buildings', 20, 'event', 1);

CREATE TABLE character_buildings (
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    building_id TEXT NOT NULL REFERENCES building_definitions(id) ON DELETE RESTRICT,
    level SMALLINT NOT NULL DEFAULT 0 CHECK (level BETWEEN 0 AND 50),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (character_id, building_id)
);

CREATE TABLE construction_queue (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL,
    building_id TEXT NOT NULL,
    queue_slot SMALLINT NOT NULL CHECK (queue_slot BETWEEN 1 AND 3),
    target_level SMALLINT NOT NULL CHECK (target_level BETWEEN 1 AND 50),
    started_at TIMESTAMPTZ NOT NULL,
    completes_at TIMESTAMPTZ NOT NULL,
    food_cost BIGINT NOT NULL DEFAULT 0 CHECK (food_cost >= 0),
    wood_cost BIGINT NOT NULL DEFAULT 0 CHECK (wood_cost >= 0),
    stone_cost BIGINT NOT NULL DEFAULT 0 CHECK (stone_cost >= 0),
    gold_cost BIGINT NOT NULL DEFAULT 0 CHECK (gold_cost >= 0),
    command_idempotency_key TEXT NOT NULL UNIQUE,
    CONSTRAINT fk_construction_building
        FOREIGN KEY (character_id, building_id)
        REFERENCES character_buildings(character_id, building_id)
        ON DELETE CASCADE,
    CONSTRAINT ck_construction_time CHECK (completes_at > started_at),
    UNIQUE (character_id, queue_slot),
    UNIQUE (character_id, building_id)
);

CREATE INDEX ix_construction_queue_completion
    ON construction_queue (completes_at);

CREATE TABLE building_upgrade_history (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    building_id TEXT NOT NULL REFERENCES building_definitions(id) ON DELETE RESTRICT,
    from_level SMALLINT NOT NULL CHECK (from_level BETWEEN 0 AND 49),
    to_level SMALLINT NOT NULL CHECK (to_level BETWEEN 1 AND 50),
    completed_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    command_idempotency_key TEXT NOT NULL UNIQUE,
    CHECK (to_level = from_level + 1)
);

CREATE INDEX ix_building_upgrade_history_character
    ON building_upgrade_history (character_id, completed_at DESC);

CREATE TABLE warehouse_offline_caps (
    min_warehouse_level SMALLINT PRIMARY KEY CHECK (min_warehouse_level BETWEEN 1 AND 50),
    max_warehouse_level SMALLINT NOT NULL CHECK (max_warehouse_level BETWEEN min_warehouse_level AND 50),
    offline_hours SMALLINT NOT NULL CHECK (offline_hours > 0),
    UNIQUE (max_warehouse_level)
);

INSERT INTO warehouse_offline_caps (min_warehouse_level, max_warehouse_level, offline_hours)
VALUES
    (1, 4, 4),
    (5, 9, 6),
    (10, 14, 8),
    (15, 19, 12),
    (20, 24, 16),
    (25, 29, 20),
    (30, 34, 24),
    (35, 39, 30),
    (40, 44, 36),
    (45, 49, 42),
    (50, 50, 48);

CREATE OR REPLACE FUNCTION initialize_character_buildings()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_buildings (character_id, building_id, level)
    SELECT NEW.id, id, CASE WHEN id = 'main_castle' THEN 1 ELSE 0 END
      FROM building_definitions;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_buildings
AFTER INSERT ON player_characters
FOR EACH ROW
EXECUTE FUNCTION initialize_character_buildings();

COMMIT;
