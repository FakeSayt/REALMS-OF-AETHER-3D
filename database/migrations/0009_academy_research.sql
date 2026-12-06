-- 0009: Academy research definitions, per-character progress, and one parallel research queue
-- PostgreSQL 15+

BEGIN;

CREATE TABLE research_definitions (
    id TEXT PRIMARY KEY,
    display_name TEXT NOT NULL,
    branch TEXT NOT NULL CHECK (branch IN ('economy', 'military', 'defense', 'dragons')),
    max_level SMALLINT NOT NULL DEFAULT 10 CHECK (max_level BETWEEN 1 AND 50),
    academy_level_required SMALLINT NOT NULL DEFAULT 1 CHECK (academy_level_required BETWEEN 1 AND 50),
    prerequisite_research_id TEXT REFERENCES research_definitions(id) ON DELETE RESTRICT,
    prerequisite_level SMALLINT NOT NULL DEFAULT 0 CHECK (prerequisite_level BETWEEN 0 AND 50),
    food_base_cost BIGINT NOT NULL DEFAULT 100 CHECK (food_base_cost >= 0),
    wood_base_cost BIGINT NOT NULL DEFAULT 100 CHECK (wood_base_cost >= 0),
    stone_base_cost BIGINT NOT NULL DEFAULT 50 CHECK (stone_base_cost >= 0),
    gold_base_cost BIGINT NOT NULL DEFAULT 50 CHECK (gold_base_cost >= 0),
    base_duration_seconds INTEGER NOT NULL DEFAULT 300 CHECK (base_duration_seconds > 0),
    effect_key TEXT NOT NULL,
    effect_per_level NUMERIC(12,4) NOT NULL DEFAULT 0,
    UNIQUE (branch, display_name),
    CHECK ((prerequisite_research_id IS NULL AND prerequisite_level = 0)
        OR (prerequisite_research_id IS NOT NULL AND prerequisite_level > 0))
);

INSERT INTO research_definitions
    (id, display_name, branch, academy_level_required, prerequisite_research_id,
     prerequisite_level, food_base_cost, wood_base_cost, stone_base_cost,
     gold_base_cost, base_duration_seconds, effect_key, effect_per_level)
VALUES
    ('efficient_farming', 'Efektywne rolnictwo', 'economy', 1, NULL, 0, 100, 120, 40, 30, 300, 'food_production_pct', 0.02),
    ('advanced_logging', 'Zaawansowana wycinka', 'economy', 2, 'efficient_farming', 1, 150, 180, 60, 40, 420, 'wood_production_pct', 0.02),
    ('stone_masonry', 'Kamieniarstwo', 'economy', 3, 'advanced_logging', 1, 220, 220, 120, 60, 600, 'stone_production_pct', 0.02),
    ('gold_extraction', 'Wydobycie złota', 'economy', 4, 'stone_masonry', 1, 300, 280, 180, 100, 900, 'gold_production_pct', 0.02),
    ('warehouse_logistics', 'Logistyka magazynowa', 'economy', 5, 'gold_extraction', 1, 400, 400, 250, 150, 1200, 'offline_storage_pct', 0.05),
    ('march_drills', 'Musztra marszowa', 'military', 1, NULL, 0, 120, 100, 50, 40, 360, 'march_speed_pct', 0.01),
    ('weapon_craft', 'Wytwarzanie broni', 'military', 2, 'march_drills', 1, 180, 180, 100, 70, 540, 'troop_attack_pct', 0.01),
    ('armor_training', 'Szkolenie pancerne', 'military', 3, 'weapon_craft', 1, 240, 220, 160, 90, 720, 'troop_defense_pct', 0.01),
    ('field_medicine', 'Medycyna polowa', 'military', 4, 'armor_training', 1, 300, 260, 200, 120, 960, 'hospital_capacity_pct', 0.03),
    ('rapid_training', 'Szybkie szkolenie', 'military', 5, 'field_medicine', 1, 420, 350, 240, 160, 1500, 'training_speed_pct', 0.01),
    ('reinforced_walls', 'Wzmocnione mury', 'defense', 1, NULL, 0, 100, 150, 100, 40, 360, 'wall_defense_pct', 0.02),
    ('tower_engineering', 'Inżynieria wież', 'defense', 2, 'reinforced_walls', 1, 160, 200, 150, 60, 540, 'tower_damage_pct', 0.02),
    ('garrison_discipline', 'Dyscyplina garnizonu', 'defense', 3, 'tower_engineering', 1, 220, 240, 180, 90, 720, 'garrison_health_pct', 0.02),
    ('siege_resistance', 'Odporność oblężnicza', 'defense', 4, 'garrison_discipline', 1, 300, 300, 240, 130, 1020, 'siege_resistance_pct', 0.02),
    ('emergency_repairs', 'Naprawy awaryjne', 'defense', 5, 'siege_resistance', 1, 400, 360, 300, 180, 1440, 'wall_repair_speed_pct', 0.03),
    ('dragon_bond', 'Więź ze smokiem', 'dragons', 1, NULL, 0, 150, 120, 80, 100, 600, 'dragon_health_pct', 0.01),
    ('elemental_attunement', 'Zestrojenie żywiołów', 'dragons', 2, 'dragon_bond', 1, 220, 180, 120, 140, 840, 'dragon_skill_damage_pct', 0.01),
    ('dragon_scales', 'Smocze łuski', 'dragons', 3, 'elemental_attunement', 1, 300, 240, 180, 180, 1080, 'dragon_defense_pct', 0.02),
    ('ancient_wisdom', 'Starożytna wiedza', 'dragons', 4, 'dragon_scales', 1, 400, 320, 240, 240, 1440, 'dragon_xp_pct', 0.02),
    ('dragon_mastery', 'Mistrzostwo smoków', 'dragons', 5, 'ancient_wisdom', 1, 550, 420, 320, 320, 1800, 'dragon_attack_pct', 0.02);

CREATE TABLE character_research (
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    research_id TEXT NOT NULL REFERENCES research_definitions(id) ON DELETE RESTRICT,
    level SMALLINT NOT NULL DEFAULT 0 CHECK (level BETWEEN 0 AND 50),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (character_id, research_id)
);

CREATE TABLE research_queue (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL UNIQUE REFERENCES player_characters(id) ON DELETE CASCADE,
    research_id TEXT NOT NULL REFERENCES research_definitions(id) ON DELETE RESTRICT,
    target_level SMALLINT NOT NULL CHECK (target_level BETWEEN 1 AND 50),
    started_at TIMESTAMPTZ NOT NULL,
    completes_at TIMESTAMPTZ NOT NULL,
    food_cost BIGINT NOT NULL DEFAULT 0 CHECK (food_cost >= 0),
    wood_cost BIGINT NOT NULL DEFAULT 0 CHECK (wood_cost >= 0),
    stone_cost BIGINT NOT NULL DEFAULT 0 CHECK (stone_cost >= 0),
    gold_cost BIGINT NOT NULL DEFAULT 0 CHECK (gold_cost >= 0),
    command_idempotency_key TEXT NOT NULL UNIQUE,
    CHECK (completes_at > started_at),
    FOREIGN KEY (character_id, research_id)
        REFERENCES character_research(character_id, research_id) ON DELETE CASCADE
);

CREATE INDEX ix_research_queue_completion ON research_queue(completes_at);

CREATE TABLE research_history (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    research_id TEXT NOT NULL REFERENCES research_definitions(id) ON DELETE RESTRICT,
    from_level SMALLINT NOT NULL CHECK (from_level BETWEEN 0 AND 49),
    to_level SMALLINT NOT NULL CHECK (to_level BETWEEN 1 AND 50),
    completed_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    command_idempotency_key TEXT NOT NULL UNIQUE,
    CHECK (to_level = from_level + 1)
);

CREATE OR REPLACE FUNCTION initialize_character_research()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_research (character_id, research_id, level)
    SELECT NEW.id, id, 0 FROM research_definitions;
    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_research
AFTER INSERT ON player_characters
FOR EACH ROW EXECUTE FUNCTION initialize_character_research();

COMMIT;
