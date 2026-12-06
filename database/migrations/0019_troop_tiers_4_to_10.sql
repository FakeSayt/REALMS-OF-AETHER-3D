-- 0019: Complete troop progression from T1 through T10.
-- T4-T10 values are initial balance data and may be tuned after combat telemetry.

BEGIN;

WITH tier_curve(tier, barracks_level, stat_multiplier, economy_multiplier, time_multiplier) AS (
    VALUES
        (4, 15, 1.45::numeric, 1.55::numeric, 1.40::numeric),
        (5, 20, 2.05::numeric, 2.40::numeric, 1.95::numeric),
        (6, 25, 2.90::numeric, 3.70::numeric, 2.75::numeric),
        (7, 30, 4.10::numeric, 5.70::numeric, 3.85::numeric),
        (8, 35, 5.80::numeric, 8.80::numeric, 5.40::numeric),
        (9, 40, 8.20::numeric, 13.60::numeric, 7.55::numeric),
        (10, 45, 11.60::numeric, 21.00::numeric, 10.60::numeric)
)
INSERT INTO troop_definitions
    (id, display_name, troop_class, tier, barracks_level_required,
     attack, defense, health, training_seconds,
     food_cost, wood_cost, stone_cost, gold_cost)
SELECT
    split_part(base.id, '_t', 1) || '_t' || curve.tier,
    base.display_name || ' T' || curve.tier,
    base.troop_class,
    curve.tier,
    curve.barracks_level,
    GREATEST(1, round(base.attack * curve.stat_multiplier)::integer),
    GREATEST(0, round(base.defense * curve.stat_multiplier)::integer),
    GREATEST(1, round(base.health * curve.stat_multiplier)::integer),
    GREATEST(1, ceil(base.training_seconds * curve.time_multiplier)::integer),
    ceil(base.food_cost * curve.economy_multiplier)::bigint,
    ceil(base.wood_cost * curve.economy_multiplier)::bigint,
    ceil(base.stone_cost * curve.economy_multiplier)::bigint,
    ceil(base.gold_cost * curve.economy_multiplier)::bigint
FROM troop_definitions base
CROSS JOIN tier_curve curve
WHERE base.tier = 3;

-- Existing characters also receive inventory rows for every newly introduced troop.
-- New characters are covered by the existing initialize_character_troops trigger.
INSERT INTO character_troops (character_id, troop_id, quantity, wounded)
SELECT pc.id, td.id, 0, 0
  FROM player_characters pc
 CROSS JOIN troop_definitions td
 WHERE td.tier BETWEEN 4 AND 10
ON CONFLICT (character_id, troop_id) DO NOTHING;

COMMIT;
