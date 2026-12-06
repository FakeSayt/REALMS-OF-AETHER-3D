-- 0020: Immortal skill catalogue and per-Immortal skill progression.
-- Skills are server-owned data. Combat effects are wired by the next progression step.

BEGIN;

CREATE TABLE immortal_skill_definitions (
    id TEXT PRIMARY KEY,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL,
    role TEXT NOT NULL CHECK (role IN ('tank', 'warrior', 'archer', 'mage', 'healer', 'support')),
    effect_key TEXT NOT NULL,
    effect_per_level NUMERIC(8,4) NOT NULL CHECK (effect_per_level >= 0),
    max_level SMALLINT NOT NULL DEFAULT 10 CHECK (max_level BETWEEN 1 AND 10),
    unlock_immortal_level SMALLINT NOT NULL DEFAULT 1
        CHECK (unlock_immortal_level BETWEEN 1 AND 100)
);

INSERT INTO immortal_skill_definitions
    (id, display_name, description, role, effect_key, effect_per_level, max_level, unlock_immortal_level)
VALUES
    ('tank_guardian_aegis', 'Guardian Aegis', 'Increases the Immortal''s defensive strength.', 'tank', 'defense_pct', 0.0250, 10, 1),
    ('tank_steadfast_core', 'Steadfast Core', 'Increases the Immortal''s maximum health.', 'tank', 'health_pct', 0.0300, 10, 1),
    ('warrior_warcraft', 'Warcraft', 'Increases the Immortal''s attack power.', 'warrior', 'attack_pct', 0.0300, 10, 1),
    ('warrior_executioner', 'Executioner', 'Increases damage dealt to weakened enemies.', 'warrior', 'execute_damage_pct', 0.0200, 10, 20),
    ('archer_precision', 'Precision', 'Increases ranged attack power.', 'archer', 'attack_pct', 0.0300, 10, 1),
    ('archer_deadeye', 'Deadeye', 'Increases damage against back-row targets.', 'archer', 'back_row_damage_pct', 0.0200, 10, 20),
    ('mage_arcane_mastery', 'Arcane Mastery', 'Increases magical attack power.', 'mage', 'attack_pct', 0.0350, 10, 1),
    ('mage_overload', 'Overload', 'Increases skill burst damage.', 'mage', 'skill_damage_pct', 0.0250, 10, 20),
    ('healer_restoration', 'Restoration', 'Improves healing output.', 'healer', 'healing_pct', 0.0350, 10, 1),
    ('healer_sanctuary', 'Sanctuary', 'Increases allied durability.', 'healer', 'ally_health_pct', 0.0150, 10, 20),
    ('support_inspiration', 'Inspiration', 'Increases allied attack power.', 'support', 'ally_attack_pct', 0.0150, 10, 1),
    ('support_resolve', 'Resolve', 'Increases allied defensive strength.', 'support', 'ally_defense_pct', 0.0150, 10, 20);

CREATE TABLE character_immortal_skills (
    character_id UUID NOT NULL,
    immortal_id UUID NOT NULL,
    skill_id TEXT NOT NULL REFERENCES immortal_skill_definitions(id) ON DELETE RESTRICT,
    level SMALLINT NOT NULL DEFAULT 0 CHECK (level BETWEEN 0 AND 10),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (character_id, immortal_id, skill_id),
    CONSTRAINT fk_character_immortal_skill_owner
        FOREIGN KEY (character_id, immortal_id)
        REFERENCES character_immortals(character_id, id)
        ON DELETE CASCADE
);

CREATE INDEX ix_character_immortal_skills_owner
    ON character_immortal_skills(character_id, immortal_id);

CREATE OR REPLACE FUNCTION initialize_character_immortal_skills()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
DECLARE
    immortal_role TEXT;
BEGIN
    SELECT role INTO immortal_role
      FROM immortal_definitions
     WHERE id = NEW.immortal_definition_id;

    INSERT INTO character_immortal_skills (character_id, immortal_id, skill_id)
    SELECT NEW.character_id, NEW.id, skill.id
      FROM immortal_skill_definitions skill
     WHERE skill.role = immortal_role
    ON CONFLICT (character_id, immortal_id, skill_id) DO NOTHING;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_immortal_skills
AFTER INSERT ON character_immortals
FOR EACH ROW
EXECUTE FUNCTION initialize_character_immortal_skills();

-- Backfill existing collections without changing Immortal levels, stars, XP, or formations.
INSERT INTO character_immortal_skills (character_id, immortal_id, skill_id)
SELECT ci.character_id, ci.id, skill.id
  FROM character_immortals ci
  JOIN immortal_definitions definition
    ON definition.id = ci.immortal_definition_id
  JOIN immortal_skill_definitions skill
    ON skill.role = definition.role
ON CONFLICT (character_id, immortal_id, skill_id) DO NOTHING;

COMMIT;
