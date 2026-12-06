-- 0018: Grant a balanced starter Immortal team and fill March I
-- PostgreSQL 15+
--
-- Every new character receives five common Immortals so the first March is
-- usable immediately. Existing characters without Immortals are backfilled.

BEGIN;

INSERT INTO immortal_definitions
    (id, display_name, role, rarity, element, base_attack, base_defense, base_health)
VALUES
    ('rowan', 'Rowan', 'tank', 'common', 'earth', 42, 105, 920),
    ('darius', 'Darius', 'warrior', 'common', 'fire', 82, 58, 660),
    ('mira', 'Mira', 'healer', 'common', 'light', 48, 78, 730),
    ('sylvi', 'Sylvi', 'archer', 'common', 'lightning', 92, 42, 540),
    ('orin', 'Orin', 'mage', 'common', 'shadow', 96, 38, 500)
ON CONFLICT (id) DO NOTHING;

CREATE OR REPLACE FUNCTION initialize_character_starter_immortals()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_immortals (character_id, immortal_definition_id)
    VALUES
        (NEW.id, 'rowan'),
        (NEW.id, 'darius'),
        (NEW.id, 'mira'),
        (NEW.id, 'sylvi'),
        (NEW.id, 'orin');

    INSERT INTO march_immortal_slots
        (march_id, character_id, immortal_id, slot_position)
    SELECT cm.id, NEW.id, ci.id,
           CASE ci.immortal_definition_id
               WHEN 'rowan' THEN 1
               WHEN 'darius' THEN 2
               WHEN 'mira' THEN 3
               WHEN 'sylvi' THEN 4
               WHEN 'orin' THEN 5
           END
      FROM character_immortals ci
      JOIN character_marches cm
        ON cm.character_id = ci.character_id AND cm.march_number = 1
     WHERE ci.character_id = NEW.id
       AND ci.immortal_definition_id IN ('rowan', 'darius', 'mira', 'sylvi', 'orin');

    RETURN NEW;
END;
$$;

-- The z_ prefix ensures the March/garrison initialization trigger runs first.
CREATE TRIGGER trg_z_initialize_character_starter_immortals
AFTER INSERT ON player_characters
FOR EACH ROW
EXECUTE FUNCTION initialize_character_starter_immortals();

-- Backfill characters created before this migration only when they have no
-- Immortals at all. Never overwrite an existing collection or formation.
WITH characters_to_seed AS (
    SELECT pc.id
      FROM player_characters pc
     WHERE NOT EXISTS (
         SELECT 1 FROM character_immortals ci WHERE ci.character_id = pc.id
     )
)
INSERT INTO character_immortals (character_id, immortal_definition_id)
SELECT c.id, starter.immortal_id
  FROM characters_to_seed c
 CROSS JOIN (VALUES
     ('rowan'),
     ('darius'),
     ('mira'),
     ('sylvi'),
     ('orin')
 ) AS starter(immortal_id);

INSERT INTO march_immortal_slots
    (march_id, character_id, immortal_id, slot_position)
SELECT cm.id, ci.character_id, ci.id,
       CASE ci.immortal_definition_id
           WHEN 'rowan' THEN 1
           WHEN 'darius' THEN 2
           WHEN 'mira' THEN 3
           WHEN 'sylvi' THEN 4
           WHEN 'orin' THEN 5
       END
  FROM character_immortals ci
  JOIN character_marches cm
    ON cm.character_id = ci.character_id AND cm.march_number = 1
 WHERE ci.immortal_definition_id IN ('rowan', 'darius', 'mira', 'sylvi', 'orin')
   AND NOT EXISTS (
       SELECT 1 FROM march_immortal_slots existing
        WHERE existing.character_id = ci.character_id
          AND existing.immortal_id = ci.id
   );

COMMIT;
