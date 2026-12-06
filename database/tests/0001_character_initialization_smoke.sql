-- Disposable-database smoke test for the schema and character initialization triggers.
-- The whole script is rolled back; it leaves the CI database unchanged.

BEGIN;

DO $$
DECLARE
    test_account UUID;
    test_character UUID;
    row_count INTEGER;
    actual_amount BIGINT;
BEGIN
    INSERT INTO accounts (email, status)
    VALUES ('schema-smoke-' || gen_random_uuid()::text || '@example.invalid', 'active')
    RETURNING id INTO test_account;

    SELECT id INTO test_character
      FROM player_characters
     WHERE FALSE;

    INSERT INTO player_characters (account_id, realm_id, nickname)
    SELECT test_account, id, 'SchemaSmoke' || substr(gen_random_uuid()::text, 1, 8)
      FROM realms
     WHERE slug = 'aether-001'
    RETURNING id INTO test_character;

    IF test_character IS NULL THEN
        RAISE EXCEPTION 'Smoke test realm aether-001 was not seeded';
    END IF;


    SELECT count(*) INTO row_count FROM item_definitions;
    IF row_count <> 10 THEN
        RAISE EXCEPTION 'Expected 10 seeded item definitions, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM character_items
     WHERE character_id = test_character;
    IF row_count <> 10 THEN
        RAISE EXCEPTION 'Expected 10 initialized item inventory rows, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM character_resources
     WHERE character_id = test_character;
    IF row_count <> 5 THEN
        RAISE EXCEPTION 'Expected 5 initialized resource rows, found %', row_count;
    END IF;

    SELECT amount INTO actual_amount
      FROM character_resources
     WHERE character_id = test_character AND resource_type = 'food';
    IF actual_amount <> 5000 THEN
        RAISE EXCEPTION 'Expected 5000 starting food, found %', actual_amount;
    END IF;

    SELECT amount INTO actual_amount
      FROM character_resources
     WHERE character_id = test_character AND resource_type = 'wood';
    IF actual_amount <> 2500 THEN
        RAISE EXCEPTION 'Expected 2500 starting wood, found %', actual_amount;
    END IF;

    SELECT count(*) INTO row_count
      FROM resource_transactions
     WHERE character_id = test_character
       AND reason = 'character_starting_grant';
    IF row_count <> 4 THEN
        RAISE EXCEPTION 'Expected 4 auditable starting grants, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM character_buildings
     WHERE character_id = test_character;
    IF row_count <> 20 THEN
        RAISE EXCEPTION 'Expected 20 fixed building slots, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM character_production_state
     WHERE character_id = test_character;
    IF row_count <> 1 THEN
        RAISE EXCEPTION 'Expected one production cursor, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM character_troops
     WHERE character_id = test_character;
    IF row_count <> 40 THEN
        RAISE EXCEPTION 'Expected 40 troop inventory rows across T1-T10, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count FROM troop_definitions;
    IF row_count <> 40 THEN
        RAISE EXCEPTION 'Expected 40 troop definitions (4 classes x 10 tiers), found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM troop_definitions
     WHERE tier BETWEEN 4 AND 10
       AND barracks_level_required <> 15 + ((tier - 4) * 5);
    IF row_count <> 0 THEN
        RAISE EXCEPTION 'Troop tiers T4-T10 have invalid Barracks requirements';
    END IF;

    SELECT count(*) INTO row_count
      FROM character_immortals
     WHERE character_id = test_character;
    IF row_count <> 5 THEN
        RAISE EXCEPTION 'Expected 5 starter Immortals, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM march_immortal_slots slots
      JOIN character_marches marches ON marches.id = slots.march_id
     WHERE slots.character_id = test_character
       AND marches.march_number = 1;
    IF row_count <> 5 THEN
        RAISE EXCEPTION 'Expected March I to start with 5 assigned Immortals, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM character_immortal_skills
     WHERE character_id = test_character;
    IF row_count <> 10 THEN
        RAISE EXCEPTION 'Expected 10 role skills for the five starter Immortals, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count FROM immortal_skill_definitions;
    IF row_count <> 12 THEN
        RAISE EXCEPTION 'Expected 12 role-based Immortal skills, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM character_marches
     WHERE character_id = test_character
       AND march_number = 1 AND is_unlocked = TRUE;
    IF row_count <> 1 THEN
        RAISE EXCEPTION 'Expected March I to be unlocked for a new character';
    END IF;

    SELECT count(*) INTO row_count
      FROM character_research
     WHERE character_id = test_character;
    IF row_count <> 20 THEN
        RAISE EXCEPTION 'Expected 20 initialized research tracks, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count FROM research_definitions;
    IF row_count <> 20 THEN
        RAISE EXCEPTION 'Expected 20 Academy technologies, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count FROM hospital_rules;
    IF row_count <> 1 THEN
        RAISE EXCEPTION 'Expected one configurable hospital rule row, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM hospital_healing_queue
     WHERE character_id = test_character;
    IF row_count <> 0 THEN
        RAISE EXCEPTION 'New character unexpectedly has active hospital healing';
    END IF;

    SELECT count(*) INTO row_count
      FROM construction_queue
     WHERE character_id = test_character;
    IF row_count <> 0 THEN
        RAISE EXCEPTION 'New character unexpectedly has active construction';
    END IF;

    SELECT count(*) INTO row_count
      FROM character_world_positions
     WHERE character_id = test_character;
    IF row_count <> 1 THEN
        RAISE EXCEPTION 'Expected one initialized world position, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM world_objects
     WHERE owner_character_id = test_character AND object_type = 'castle';
    IF row_count <> 1 THEN
        RAISE EXCEPTION 'Expected one initialized world castle, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM world_tiles t
      JOIN character_world_positions p ON p.realm_id = t.realm_id
     WHERE p.character_id = test_character
       AND abs(t.q - p.q) <= 20
       AND abs(t.r - p.r) <= 20
       AND abs((t.q - p.q) + (t.r - p.r)) <= 20;
    IF row_count < 1261 THEN
        RAISE EXCEPTION 'Expected a radius-20 hex map around the castle (1261 tiles), found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM world_objects
     WHERE realm_id = (SELECT realm_id FROM player_characters WHERE id = test_character)
       AND object_type IN ('monster', 'resource_node', 'ruin');
    IF row_count < 7 THEN
        RAISE EXCEPTION 'Expected seeded PvE and resource map objects, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM world_objects
     WHERE realm_id = (SELECT realm_id FROM player_characters WHERE id = test_character)
       AND object_type = 'resource_node'
       AND resource_type IS NOT NULL AND resource_amount > 0;
    IF row_count < 2 THEN
        RAISE EXCEPTION 'Expected at least two gatherable resource nodes, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM march_journeys
     WHERE character_id = test_character;
    IF row_count <> 0 THEN
        RAISE EXCEPTION 'New character unexpectedly has an active March journey';
    END IF;

    SELECT count(*) INTO row_count FROM monster_loot_rules WHERE enabled = TRUE;
    IF row_count <> 3 THEN
        RAISE EXCEPTION 'Expected 3 enabled monster loot rules, found %', row_count;
    END IF;

    SELECT count(*) INTO row_count
      FROM monster_reward_claims
     WHERE character_id = test_character;
    IF row_count <> 0 THEN
        RAISE EXCEPTION 'New character unexpectedly has a monster reward claim';
    END IF;

    SELECT count(*) INTO row_count
      FROM march_gather_claims
     WHERE character_id = test_character;
    IF row_count <> 0 THEN
        RAISE EXCEPTION 'New character unexpectedly has a gather claim';
    END IF;
END;
$$;

ROLLBACK;
