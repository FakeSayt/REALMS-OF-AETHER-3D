-- 0004: Immortals, dragons, March formations, and garrisons
-- PostgreSQL 15+

BEGIN;

CREATE TABLE immortal_definitions (
    id TEXT PRIMARY KEY,
    display_name TEXT NOT NULL,
    role TEXT NOT NULL CHECK (role IN ('tank', 'warrior', 'archer', 'mage', 'healer', 'support')),
    rarity TEXT NOT NULL CHECK (rarity IN ('common', 'rare', 'epic', 'legendary', 'mythic')),
    element TEXT NOT NULL CHECK (element IN ('fire', 'ice', 'lightning', 'earth', 'light', 'shadow')),
    base_attack INTEGER NOT NULL CHECK (base_attack > 0),
    base_defense INTEGER NOT NULL CHECK (base_defense >= 0),
    base_health INTEGER NOT NULL CHECK (base_health > 0),
    UNIQUE (id, role)
);

INSERT INTO immortal_definitions
    (id, display_name, role, rarity, element, base_attack, base_defense, base_health)
VALUES
    ('aeloria', 'Aeloria', 'healer', 'legendary', 'light', 70, 90, 950),
    ('kael', 'Kael', 'warrior', 'legendary', 'fire', 125, 70, 820),
    ('thorne', 'Thorne', 'tank', 'legendary', 'earth', 65, 145, 1300),
    ('nyx', 'Nyx', 'mage', 'legendary', 'shadow', 145, 55, 720),
    ('eir', 'Eir', 'support', 'legendary', 'ice', 85, 100, 900),
    ('vaelor', 'Vaelor', 'archer', 'legendary', 'lightning', 135, 60, 760);

CREATE TABLE character_immortals (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    immortal_definition_id TEXT NOT NULL REFERENCES immortal_definitions(id) ON DELETE RESTRICT,
    level SMALLINT NOT NULL DEFAULT 1 CHECK (level BETWEEN 1 AND 100),
    stars SMALLINT NOT NULL DEFAULT 1 CHECK (stars BETWEEN 1 AND 6),
    experience BIGINT NOT NULL DEFAULT 0 CHECK (experience >= 0),
    acquired_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (character_id, id)
);

CREATE INDEX ix_character_immortals_owner
    ON character_immortals (character_id);

CREATE TABLE dragon_definitions (
    id TEXT PRIMARY KEY,
    display_name TEXT NOT NULL,
    element TEXT NOT NULL CHECK (element IN ('fire', 'ice', 'lightning', 'earth', 'light', 'shadow')),
    base_attack INTEGER NOT NULL CHECK (base_attack > 0),
    base_defense INTEGER NOT NULL CHECK (base_defense >= 0),
    base_health INTEGER NOT NULL CHECK (base_health > 0)
);

INSERT INTO dragon_definitions
    (id, display_name, element, base_attack, base_defense, base_health)
VALUES
    ('ignar', 'Ignar', 'fire', 180, 90, 1500),
    ('glacius', 'Glacius', 'ice', 110, 150, 1700),
    ('voltaris', 'Voltaris', 'lightning', 200, 80, 1350),
    ('terragon', 'Terragon', 'earth', 120, 180, 1900),
    ('solarius', 'Solarius', 'light', 145, 145, 1650),
    ('umbryx', 'Umbryx', 'shadow', 190, 100, 1450);

CREATE TABLE character_dragons (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    dragon_definition_id TEXT NOT NULL REFERENCES dragon_definitions(id) ON DELETE RESTRICT,
    level SMALLINT NOT NULL DEFAULT 1 CHECK (level BETWEEN 1 AND 100),
    stars SMALLINT NOT NULL DEFAULT 1 CHECK (stars BETWEEN 1 AND 6),
    experience BIGINT NOT NULL DEFAULT 0 CHECK (experience >= 0),
    acquired_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (character_id, id)
);

CREATE TABLE character_marches (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    march_number SMALLINT NOT NULL CHECK (march_number BETWEEN 1 AND 5),
    display_name TEXT NOT NULL,
    is_unlocked BOOLEAN NOT NULL DEFAULT FALSE,
    dragon_id UUID NULL,
    status TEXT NOT NULL DEFAULT 'idle'
        CHECK (status IN ('idle', 'marching', 'returning', 'disabled')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT fk_march_dragon_owned_by_character
        FOREIGN KEY (character_id, dragon_id)
        REFERENCES character_dragons(character_id, id)
        ON DELETE SET NULL (dragon_id),
    UNIQUE (character_id, march_number),
    UNIQUE (id, character_id),
    UNIQUE (character_id, dragon_id)
);

CREATE TABLE march_immortal_slots (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    march_id UUID NOT NULL,
    character_id UUID NOT NULL,
    immortal_id UUID NOT NULL,
    slot_position SMALLINT NOT NULL CHECK (slot_position BETWEEN 1 AND 5),
    assigned_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT fk_march_slot_march_owner
        FOREIGN KEY (march_id, character_id)
        REFERENCES character_marches(id, character_id)
        ON DELETE CASCADE,
    CONSTRAINT fk_march_slot_immortal_owner
        FOREIGN KEY (character_id, immortal_id)
        REFERENCES character_immortals(character_id, id)
        ON DELETE CASCADE,
    UNIQUE (march_id, slot_position),
    UNIQUE (character_id, immortal_id)
);

CREATE INDEX ix_march_immortal_slots_march
    ON march_immortal_slots (march_id);

CREATE TABLE character_garrisons (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL UNIQUE REFERENCES player_characters(id) ON DELETE CASCADE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (id, character_id)
);

CREATE OR REPLACE FUNCTION initialize_character_marches_and_garrison()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_marches
        (character_id, march_number, display_name, is_unlocked)
    VALUES
        (NEW.id, 1, 'March I', TRUE),
        (NEW.id, 2, 'March II', FALSE),
        (NEW.id, 3, 'March III', FALSE),
        (NEW.id, 4, 'March IV', FALSE),
        (NEW.id, 5, 'March V', FALSE);

    INSERT INTO character_garrisons (character_id)
    VALUES (NEW.id);

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_marches_and_garrison
AFTER INSERT ON player_characters
FOR EACH ROW
EXECUTE FUNCTION initialize_character_marches_and_garrison();

-- The assignment id is polymorphic, so this trigger verifies that the referenced
-- March or garrison exists and belongs to the same character.
CREATE OR REPLACE FUNCTION validate_troop_allocation_assignment()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
DECLARE
    assignment_exists BOOLEAN;
BEGIN
    IF NEW.assignment_type = 'march' THEN
        SELECT EXISTS (
            SELECT 1
              FROM character_marches
             WHERE id = NEW.assignment_id
               AND character_id = NEW.character_id
               AND is_unlocked = TRUE
        ) INTO assignment_exists;
    ELSE
        SELECT EXISTS (
            SELECT 1
              FROM character_garrisons
             WHERE id = NEW.assignment_id
               AND character_id = NEW.character_id
        ) INTO assignment_exists;
    END IF;

    IF NOT assignment_exists THEN
        RAISE EXCEPTION 'Troop assignment does not exist or belongs to another character'
            USING ERRCODE = 'foreign_key_violation';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_validate_troop_allocation_assignment
BEFORE INSERT OR UPDATE OF character_id, assignment_type, assignment_id
ON troop_allocations
FOR EACH ROW
EXECUTE FUNCTION validate_troop_allocation_assignment();

COMMIT;
