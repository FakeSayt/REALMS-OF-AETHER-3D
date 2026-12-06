-- 0024: Item catalog, character inventory, and item transaction ledger.
-- Item use/consumption is intentionally separate from admin inventory grants.
BEGIN;

CREATE TABLE item_definitions (
    id TEXT PRIMARY KEY CHECK (id ~ '^[a-z0-9][a-z0-9_-]{2,63}$'),
    display_name TEXT NOT NULL CHECK (length(display_name) BETWEEN 3 AND 80),
    description TEXT NOT NULL DEFAULT '' CHECK (length(description) <= 500),
    item_type TEXT NOT NULL CHECK (item_type IN
        ('speedup','protection','teleport','experience','resource_pack','misc')),
    max_stack BIGINT NOT NULL DEFAULT 1000000 CHECK (max_stack BETWEEN 1 AND 1000000000),
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE character_items (
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    item_id TEXT NOT NULL REFERENCES item_definitions(id) ON DELETE RESTRICT,
    quantity BIGINT NOT NULL DEFAULT 0 CHECK (quantity >= 0),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (character_id, item_id)
);

CREATE TABLE item_transactions (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    item_id TEXT NOT NULL REFERENCES item_definitions(id) ON DELETE RESTRICT,
    delta BIGINT NOT NULL CHECK (delta <> 0),
    reason TEXT NOT NULL,
    reference_id UUID NULL,
    idempotency_key TEXT NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX ix_item_transactions_character_created
    ON item_transactions(character_id, created_at DESC);

INSERT INTO item_definitions (id, display_name, description, item_type, max_stack) VALUES
('building_speedup_5m', 'Building Speedup 5m', 'Reduces an active building upgrade timer by five minutes.', 'speedup', 1000000),
('research_speedup_5m', 'Research Speedup 5m', 'Reduces an active research timer by five minutes.', 'speedup', 1000000),
('training_speedup_5m', 'Training Speedup 5m', 'Reduces an active troop training timer by five minutes.', 'speedup', 1000000),
('healing_speedup_5m', 'Healing Speedup 5m', 'Reduces an active hospital healing timer by five minutes.', 'speedup', 1000000),
('peace_shield_8h', 'Peace Shield 8h', 'A future-use protection item for kingdom defence.', 'protection', 100000),
('teleport_scroll', 'Teleport Scroll', 'A future-use relocation item for the world map.', 'teleport', 100000),
('immortal_exp_1000', 'Immortal EXP 1,000', 'Grants 1,000 Immortal experience when item use is implemented.', 'experience', 1000000),
('dragon_exp_1000', 'Dragon EXP 1,000', 'Grants 1,000 Dragon experience when item use is implemented.', 'experience', 1000000),
('resource_chest_small', 'Small Resource Chest', 'A future-use bundle containing basic kingdom resources.', 'resource_pack', 100000),
('rename_token', 'Rename Token', 'A future-use character rename token.', 'misc', 100000);

CREATE OR REPLACE FUNCTION initialize_character_items()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_items (character_id, item_id, quantity)
    SELECT NEW.id, id, 0 FROM item_definitions
    ON CONFLICT (character_id, item_id) DO NOTHING;
    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_items
AFTER INSERT ON player_characters
FOR EACH ROW
EXECUTE FUNCTION initialize_character_items();

INSERT INTO character_items (character_id, item_id, quantity)
SELECT pc.id, item.id, 0
  FROM player_characters pc
 CROSS JOIN item_definitions item
 WHERE pc.deleted_at IS NULL
ON CONFLICT (character_id, item_id) DO NOTHING;

COMMIT;
