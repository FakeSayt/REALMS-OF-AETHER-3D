-- 0007: Persistent production cursor and fractional accrual
-- The existing resource ledger and Warehouse offline-cap table are reused.

BEGIN;

CREATE TABLE character_production_state (
    character_id UUID PRIMARY KEY REFERENCES player_characters(id) ON DELETE CASCADE,
    last_calculated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    food_remainder NUMERIC(18,8) NOT NULL DEFAULT 0 CHECK (food_remainder >= 0 AND food_remainder < 1),
    wood_remainder NUMERIC(18,8) NOT NULL DEFAULT 0 CHECK (wood_remainder >= 0 AND wood_remainder < 1),
    stone_remainder NUMERIC(18,8) NOT NULL DEFAULT 0 CHECK (stone_remainder >= 0 AND stone_remainder < 1),
    gold_remainder NUMERIC(18,8) NOT NULL DEFAULT 0 CHECK (gold_remainder >= 0 AND gold_remainder < 1),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE OR REPLACE FUNCTION initialize_character_production_state()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_production_state (character_id)
    VALUES (NEW.id)
    ON CONFLICT (character_id) DO NOTHING;
    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_production_state
AFTER INSERT ON player_characters
FOR EACH ROW
EXECUTE FUNCTION initialize_character_production_state();

INSERT INTO character_production_state (character_id)
SELECT id FROM player_characters
ON CONFLICT (character_id) DO NOTHING;

COMMIT;
