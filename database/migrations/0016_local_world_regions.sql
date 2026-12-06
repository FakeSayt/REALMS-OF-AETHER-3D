-- 0016: Generate local playable hex regions around every character castle
-- PostgreSQL 15+

BEGIN;

CREATE OR REPLACE FUNCTION initialize_character_world_position()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
DECLARE
    spawn_q INTEGER;
    spawn_r INTEGER := 1000;
    castle_id UUID;
BEGIN
    spawn_q := nextval('realm_spawn_coordinate_seq')::INTEGER;

    INSERT INTO character_world_positions (character_id, realm_id, q, r)
    VALUES (NEW.id, NEW.realm_id, spawn_q, spawn_r);

    INSERT INTO world_tiles (realm_id, q, r, terrain)
    SELECT NEW.realm_id, spawn_q + q_offset, spawn_r + r_offset,
           CASE WHEN (q_offset + r_offset) % 13 = 0 THEN 'forest'
                WHEN (q_offset - r_offset) % 17 = 0 THEN 'mountain'
                ELSE 'plains' END
      FROM generate_series(-20, 20) AS qs(q_offset)
      CROSS JOIN generate_series(-20, 20) AS rs(r_offset)
     WHERE abs(q_offset) <= 20
       AND abs(r_offset) <= 20
       AND abs(q_offset + r_offset) <= 20
    ON CONFLICT DO NOTHING;

    INSERT INTO world_objects
        (realm_id, object_type, display_name, q, r, owner_character_id)
    VALUES (NEW.realm_id, 'castle', NEW.nickname || '''s Castle',
            spawn_q, spawn_r, NEW.id)
    RETURNING id INTO castle_id;

    INSERT INTO world_objects
        (realm_id, object_type, display_name, q, r, level)
    VALUES
        (NEW.realm_id, 'monster', 'Shadow Wolf Pack', spawn_q + 3, spawn_r + 2, 1),
        (NEW.realm_id, 'monster', 'Fire Golem', spawn_q - 4, spawn_r + 3, 3),
        (NEW.realm_id, 'ruin', 'Forgotten Ruins', spawn_q - 8, spawn_r + 6, 2)
    ON CONFLICT DO NOTHING;

    INSERT INTO world_objects
        (realm_id, object_type, display_name, q, r, level, resource_type, resource_amount)
    VALUES
        (NEW.realm_id, 'resource_node', 'Food Grove', spawn_q + 2, spawn_r - 3, 1, 'food', 50000),
        (NEW.realm_id, 'resource_node', 'Ancient Sawmill', spawn_q - 5, spawn_r - 2, 1, 'wood', 50000)
    ON CONFLICT DO NOTHING;

    RETURN NEW;
END;
$$;

-- Backfill terrain and nearby PvE/resource destinations for all existing castles.
INSERT INTO world_tiles (realm_id, q, r, terrain)
SELECT p.realm_id, p.q + q_offset, p.r + r_offset,
       CASE WHEN (q_offset + r_offset) % 13 = 0 THEN 'forest'
            WHEN (q_offset - r_offset) % 17 = 0 THEN 'mountain'
            ELSE 'plains' END
  FROM character_world_positions p
 CROSS JOIN generate_series(-20, 20) AS qs(q_offset)
 CROSS JOIN generate_series(-20, 20) AS rs(r_offset)
 WHERE abs(q_offset) <= 20
   AND abs(r_offset) <= 20
   AND abs(q_offset + r_offset) <= 20
ON CONFLICT DO NOTHING;

INSERT INTO world_objects
    (realm_id, object_type, display_name, q, r, level)
SELECT p.realm_id, 'monster', 'Shadow Wolf Pack', p.q + 3, p.r + 2, 1
  FROM character_world_positions p
UNION ALL
SELECT p.realm_id, 'monster', 'Fire Golem', p.q - 4, p.r + 3, 3
  FROM character_world_positions p
UNION ALL
SELECT p.realm_id, 'ruin', 'Forgotten Ruins', p.q - 8, p.r + 6, 2
  FROM character_world_positions p
ON CONFLICT DO NOTHING;

INSERT INTO world_objects
    (realm_id, object_type, display_name, q, r, level, resource_type, resource_amount)
SELECT p.realm_id, 'resource_node', 'Food Grove', p.q + 2, p.r - 3, 1, 'food', 50000
  FROM character_world_positions p
UNION ALL
SELECT p.realm_id, 'resource_node', 'Ancient Sawmill', p.q - 5, p.r - 2, 1, 'wood', 50000
  FROM character_world_positions p
ON CONFLICT DO NOTHING;

COMMIT;
