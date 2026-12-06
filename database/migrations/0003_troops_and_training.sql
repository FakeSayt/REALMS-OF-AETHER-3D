-- 0003: Troop definitions, character inventories, training, and assignment ledger
-- PostgreSQL 15+

BEGIN;

CREATE TABLE troop_definitions (
    id TEXT PRIMARY KEY,
    display_name TEXT NOT NULL,
    troop_class TEXT NOT NULL
        CHECK (troop_class IN ('infantry', 'cavalry', 'archer', 'magic')),
    tier SMALLINT NOT NULL CHECK (tier BETWEEN 1 AND 10),
    barracks_level_required SMALLINT NOT NULL
        CHECK (barracks_level_required BETWEEN 1 AND 50),
    attack INTEGER NOT NULL CHECK (attack > 0),
    defense INTEGER NOT NULL CHECK (defense >= 0),
    health INTEGER NOT NULL CHECK (health > 0),
    training_seconds INTEGER NOT NULL CHECK (training_seconds > 0),
    food_cost BIGINT NOT NULL DEFAULT 0 CHECK (food_cost >= 0),
    wood_cost BIGINT NOT NULL DEFAULT 0 CHECK (wood_cost >= 0),
    stone_cost BIGINT NOT NULL DEFAULT 0 CHECK (stone_cost >= 0),
    gold_cost BIGINT NOT NULL DEFAULT 0 CHECK (gold_cost >= 0),
    UNIQUE (troop_class, tier)
);

INSERT INTO troop_definitions
    (id, display_name, troop_class, tier, barracks_level_required,
     attack, defense, health, training_seconds,
     food_cost, wood_cost, stone_cost, gold_cost)
VALUES
    ('infantry_t1', 'Rekruci', 'infantry', 1, 1, 10, 12, 100, 10, 10, 2, 0, 2),
    ('cavalry_t1', 'Jeźdźcy', 'cavalry', 1, 1, 13, 8, 90, 12, 12, 2, 0, 3),
    ('archer_t1', 'Łucznicy', 'archer', 1, 1, 14, 5, 70, 10, 8, 5, 0, 2),
    ('magic_t1', 'Adeptci magii', 'magic', 1, 1, 16, 4, 65, 15, 8, 3, 2, 5),
    ('infantry_t2', 'Wyszkolona piechota', 'infantry', 2, 5, 18, 22, 180, 18, 18, 5, 2, 5),
    ('cavalry_t2', 'Lekka kawaleria', 'cavalry', 2, 5, 23, 15, 160, 20, 20, 5, 2, 6),
    ('archer_t2', 'Wyszkoleni łucznicy', 'archer', 2, 5, 25, 9, 130, 18, 16, 10, 2, 5),
    ('magic_t2', 'Magowie żywiołów', 'magic', 2, 5, 29, 8, 120, 25, 16, 6, 5, 10),
    ('infantry_t3', 'Doświadczona piechota', 'infantry', 3, 10, 30, 36, 280, 30, 30, 10, 5, 10),
    ('cavalry_t3', 'Ciężka kawaleria', 'cavalry', 3, 10, 38, 24, 250, 34, 32, 8, 5, 12),
    ('archer_t3', 'Strzelcy wyborowi', 'archer', 3, 10, 42, 15, 210, 30, 25, 15, 5, 10),
    ('magic_t3', 'Czarodzieje', 'magic', 3, 10, 48, 13, 200, 40, 25, 10, 10, 20);

CREATE TABLE character_troops (
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    troop_id TEXT NOT NULL REFERENCES troop_definitions(id) ON DELETE RESTRICT,
    quantity BIGINT NOT NULL DEFAULT 0 CHECK (quantity >= 0),
    wounded BIGINT NOT NULL DEFAULT 0 CHECK (wounded >= 0),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (character_id, troop_id)
);

-- A soldier can be allocated to only one active March or garrison assignment.
-- The application must lock the character_troops row and ensure total allocations
-- never exceed the healthy quantity before inserting or changing allocations.
CREATE TABLE troop_allocations (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL,
    troop_id TEXT NOT NULL,
    assignment_type TEXT NOT NULL CHECK (assignment_type IN ('march', 'garrison')),
    assignment_id UUID NOT NULL,
    quantity BIGINT NOT NULL CHECK (quantity > 0),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT fk_troop_allocation_inventory
        FOREIGN KEY (character_id, troop_id)
        REFERENCES character_troops(character_id, troop_id)
        ON DELETE CASCADE,
    UNIQUE (character_id, troop_id, assignment_type, assignment_id)
);

CREATE INDEX ix_troop_allocations_assignment
    ON troop_allocations (assignment_type, assignment_id);

CREATE TABLE troop_training_queue (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    troop_id TEXT NOT NULL REFERENCES troop_definitions(id) ON DELETE RESTRICT,
    quantity BIGINT NOT NULL CHECK (quantity > 0),
    started_at TIMESTAMPTZ NOT NULL,
    completes_at TIMESTAMPTZ NOT NULL,
    food_cost BIGINT NOT NULL DEFAULT 0 CHECK (food_cost >= 0),
    wood_cost BIGINT NOT NULL DEFAULT 0 CHECK (wood_cost >= 0),
    stone_cost BIGINT NOT NULL DEFAULT 0 CHECK (stone_cost >= 0),
    gold_cost BIGINT NOT NULL DEFAULT 0 CHECK (gold_cost >= 0),
    command_idempotency_key TEXT NOT NULL UNIQUE,
    CHECK (completes_at > started_at),
    UNIQUE (character_id)
);

CREATE INDEX ix_troop_training_completion
    ON troop_training_queue (completes_at);

CREATE TABLE troop_training_history (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    troop_id TEXT NOT NULL REFERENCES troop_definitions(id) ON DELETE RESTRICT,
    quantity BIGINT NOT NULL CHECK (quantity > 0),
    completed_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    command_idempotency_key TEXT NOT NULL UNIQUE
);

CREATE OR REPLACE FUNCTION initialize_character_troops()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_troops (character_id, troop_id, quantity, wounded)
    SELECT NEW.id, id, 0, 0
      FROM troop_definitions;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_troops
AFTER INSERT ON player_characters
FOR EACH ROW
EXECUTE FUNCTION initialize_character_troops();

COMMIT;
