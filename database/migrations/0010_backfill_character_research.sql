-- 0010: Backfill Academy research progress for characters created before migration 0009
-- PostgreSQL 15+

BEGIN;

INSERT INTO character_research (character_id, research_id, level)
SELECT pc.id, rd.id, 0
  FROM player_characters pc
 CROSS JOIN research_definitions rd
ON CONFLICT (character_id, research_id) DO NOTHING;

COMMIT;
