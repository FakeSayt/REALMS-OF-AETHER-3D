-- 0014: Persistent world positions, map objects, and March travel
-- PostgreSQL 15+

BEGIN;

CREATE SEQUENCE realm_spawn_coordinate_seq START WITH 1000;

CREATE TABLE world_tiles (
    realm_id UUID NOT NULL REFERENCES realms(id) ON DELETE CASCADE,
    q INTEGER NOT NULL,
    r INTEGER NOT NULL,
    terrain TEXT NOT NULL CHECK (terrain IN
        ('plains', 'forest', 'mountain', 'volcano', 'tundra', 'shadowlands', 'water')),
    PRIMARY KEY (realm_id, q, r)
);

CREATE TABLE world_objects (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    realm_id UUID NOT NULL REFERENCES realms(id) ON DELETE CASCADE,
    object_type TEXT NOT NULL CHECK (object_type IN
        ('castle', 'monster', 'resource_node', 'ruin', 'temple', 'portal', 'fort', 'capital')),
    display_name TEXT NOT NULL,
    q INTEGER NOT NULL,
    r INTEGER NOT NULL,
    level SMALLINT NOT NULL DEFAULT 1 CHECK (level BETWEEN 1 AND 100),
    owner_character_id UUID NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    state TEXT NOT NULL DEFAULT 'active' CHECK (state IN ('active', 'depleted', 'protected', 'inactive')),
    resource_type TEXT NULL CHECK (resource_type IN ('food', 'wood', 'stone', 'gold')),
    resource_amount BIGINT NULL CHECK (resource_amount IS NULL OR resource_amount >= 0),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CHECK ((object_type = 'castle') = (owner_character_id IS NOT NULL)),
    UNIQUE (id, realm_id),
    UNIQUE (realm_id, q, r)
);

CREATE UNIQUE INDEX ux_world_objects_character_castle
    ON world_objects(owner_character_id) WHERE object_type = 'castle';

CREATE INDEX ix_world_objects_realm_coords
    ON world_objects(realm_id, q, r);

CREATE TABLE character_world_positions (
    character_id UUID PRIMARY KEY REFERENCES player_characters(id) ON DELETE CASCADE,
    realm_id UUID NOT NULL REFERENCES realms(id) ON DELETE CASCADE,
    q INTEGER NOT NULL,
    r INTEGER NOT NULL,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (realm_id, q, r)
);

CREATE OR REPLACE FUNCTION initialize_character_world_position()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
DECLARE
    spawn_q INTEGER;
    castle_id UUID;
BEGIN
    spawn_q := nextval('realm_spawn_coordinate_seq')::INTEGER;
    INSERT INTO world_tiles (realm_id, q, r, terrain)
    VALUES (NEW.realm_id, spawn_q, 1000, 'plains')
    ON CONFLICT DO NOTHING;

    INSERT INTO character_world_positions (character_id, realm_id, q, r)
    VALUES (NEW.id, NEW.realm_id, spawn_q, 1000);

    INSERT INTO world_objects
        (realm_id, object_type, display_name, q, r, owner_character_id)
    VALUES (NEW.realm_id, 'castle', NEW.nickname || '''s Castle', spawn_q, 1000, NEW.id)
    RETURNING id INTO castle_id;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_world_position
AFTER INSERT ON player_characters
FOR EACH ROW
EXECUTE FUNCTION initialize_character_world_position();

-- Give characters that existed before this migration a persistent castle location.
INSERT INTO character_world_positions (character_id, realm_id, q, r)
SELECT id, realm_id, nextval('realm_spawn_coordinate_seq')::INTEGER, 1000
  FROM player_characters
ON CONFLICT (character_id) DO NOTHING;

INSERT INTO world_tiles (realm_id, q, r, terrain)
SELECT realm_id, q, r, 'plains'
  FROM character_world_positions
ON CONFLICT DO NOTHING;

INSERT INTO world_objects
    (realm_id, object_type, display_name, q, r, owner_character_id)
SELECT p.realm_id, 'castle', c.nickname || '''s Castle', p.q, p.r, c.id
  FROM character_world_positions p
  JOIN player_characters c ON c.id = p.character_id
ON CONFLICT DO NOTHING;

CREATE TABLE march_journeys (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    realm_id UUID NOT NULL REFERENCES realms(id) ON DELETE RESTRICT,
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    march_id UUID NOT NULL REFERENCES character_marches(id) ON DELETE RESTRICT,
    target_object_id UUID NOT NULL REFERENCES world_objects(id) ON DELETE RESTRICT,
    mission TEXT NOT NULL CHECK (mission IN ('attack', 'gather', 'scout', 'reinforce', 'hunt')),
    command_idempotency_key TEXT NOT NULL UNIQUE,
    state TEXT NOT NULL DEFAULT 'outbound'
        CHECK (state IN ('outbound', 'at_target', 'returning', 'completed', 'cancelled')),
    origin_q INTEGER NOT NULL,
    origin_r INTEGER NOT NULL,
    target_q INTEGER NOT NULL,
    target_r INTEGER NOT NULL,
    distance_hexes INTEGER NOT NULL CHECK (distance_hexes > 0),
    started_at TIMESTAMPTZ NOT NULL,
    arrives_at TIMESTAMPTZ NOT NULL,
    returned_at TIMESTAMPTZ NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CHECK (arrives_at > started_at),
    UNIQUE (id, character_id),
    CONSTRAINT fk_journey_march_owner
        FOREIGN KEY (march_id, character_id)
        REFERENCES character_marches(id, character_id)
);

CREATE UNIQUE INDEX ux_march_journeys_active_march
    ON march_journeys(march_id)
    WHERE state IN ('outbound', 'at_target', 'returning');

CREATE INDEX ix_march_journeys_due_arrival
    ON march_journeys(arrives_at) WHERE state IN ('outbound', 'returning');

-- Seed a small first-world test area with neutral PvE and resource destinations.
INSERT INTO world_tiles (realm_id, q, r, terrain)
SELECT id, q, r,
       CASE WHEN (q + r) % 7 = 0 THEN 'forest'
            WHEN (q - r) % 11 = 0 THEN 'mountain'
            ELSE 'plains' END
  FROM realms
 CROSS JOIN generate_series(980, 1020) AS qs(q)
 CROSS JOIN generate_series(980, 1020) AS rs(r)
 WHERE abs((q - 1000) + (r - 1000)) <= 20;

INSERT INTO world_objects
    (realm_id, object_type, display_name, q, r, level, resource_type, resource_amount)
SELECT id, 'monster', 'Shadow Wolf Pack', 1003, 1002, 1, NULL::TEXT, NULL::BIGINT FROM realms
UNION ALL
SELECT id, 'monster', 'Fire Golem', 996, 1003, 3, NULL::TEXT, NULL::BIGINT FROM realms
UNION ALL
SELECT id, 'monster', 'Ice Giant', 1007, 995, 5, NULL::TEXT, NULL::BIGINT FROM realms
UNION ALL
SELECT id, 'resource_node', 'Food Grove', 1002, 997, 1, 'food', 50000 FROM realms
UNION ALL
SELECT id, 'resource_node', 'Ancient Sawmill', 995, 998, 1, 'wood', 50000 FROM realms
UNION ALL
SELECT id, 'resource_node', 'Stone Quarry', 1006, 1004, 1, 'stone', 50000 FROM realms
UNION ALL
SELECT id, 'ruin', 'Forgotten Ruins', 992, 1006, 2, NULL::TEXT, NULL::BIGINT FROM realms
ON CONFLICT (realm_id, q, r) DO NOTHING;

COMMIT;
