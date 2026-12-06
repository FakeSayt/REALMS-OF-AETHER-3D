-- 0008: Starting resource grant
-- Each character receives a small, auditable starter stock so the first
-- economy buildings can be upgraded before production buildings are active.

BEGIN;

CREATE OR REPLACE FUNCTION initialize_character_resources()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_resources (character_id, resource_type, amount)
    VALUES
        (NEW.id, 'food', 5000),
        (NEW.id, 'wood', 2500),
        (NEW.id, 'stone', 1000),
        (NEW.id, 'gold', 500),
        (NEW.id, 'crystals', 0);

    INSERT INTO resource_transactions
        (character_id, resource_type, delta, reason, idempotency_key)
    VALUES
        (NEW.id, 'food', 5000, 'character_starting_grant', 'initial:' || NEW.id::text || ':food'),
        (NEW.id, 'wood', 2500, 'character_starting_grant', 'initial:' || NEW.id::text || ':wood'),
        (NEW.id, 'stone', 1000, 'character_starting_grant', 'initial:' || NEW.id::text || ':stone'),
        (NEW.id, 'gold', 500, 'character_starting_grant', 'initial:' || NEW.id::text || ':gold');

    RETURN NEW;
END;
$$;

-- Existing characters from an early development database receive the same
-- starter stock only when they have never recorded a resource transaction.
WITH eligible AS (
    SELECT pc.id
      FROM player_characters pc
     WHERE NOT EXISTS (
         SELECT 1 FROM resource_transactions rt WHERE rt.character_id = pc.id
     )
)
UPDATE character_resources cr
   SET amount = CASE cr.resource_type
       WHEN 'food' THEN 5000
       WHEN 'wood' THEN 2500
       WHEN 'stone' THEN 1000
       WHEN 'gold' THEN 500
       ELSE 0
   END,
       updated_at = now()
  FROM eligible
 WHERE cr.character_id = eligible.id;

INSERT INTO resource_transactions
    (character_id, resource_type, delta, reason, idempotency_key)
SELECT pc.id, seed.resource_type, seed.amount, 'character_starting_grant',
       'initial:' || pc.id::text || ':' || seed.resource_type
  FROM player_characters pc
 CROSS JOIN (VALUES
     ('food', 5000::bigint),
     ('wood', 2500::bigint),
     ('stone', 1000::bigint),
     ('gold', 500::bigint)
 ) AS seed(resource_type, amount)
 WHERE NOT EXISTS (
     SELECT 1 FROM resource_transactions rt WHERE rt.character_id = pc.id
 );

COMMIT;
