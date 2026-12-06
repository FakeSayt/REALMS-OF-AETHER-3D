# Database migrations

Target: PostgreSQL 15 or newer.

Apply SQL migrations in ascending numeric order to a new development database. Each migration is transactional and should be applied once.

Current migrations:

1. 0001_identity_and_characters.sql — accounts, realms, external identities, character slots, resources, and resource ledger.
2. 0002_castle_and_construction.sql — 20 fixed building slots, character building levels, three construction queues, upgrade history, and Warehouse-based offline production caps.
3. 0003_troops_and_training.sql — troop definitions, per-character troop inventories, training queue, training history, and March/garrison allocation records.
4. 0004_immortals_dragons_marches.sql — Immortal and dragon definitions/ownership, five March slots per character, five Immortal positions per March, and garrison ownership.
5. 0005_account_sessions.sql — revocable bearer sessions; only SHA-256 token hashes are persisted.
6. 0006_initial_realm.sql — seeds the first open realm, Aether Realm 001, for the first playable environment.
7. 0007_economy_production_state.sql — persists offline production cursors and fractional resource accrual.
8. 0008_character_starting_resources.sql — grants and records the initial resource pack for new and existing characters.
9. 0009_academy_research.sql — four research branches, per-character levels, one parallel research queue, completion history, and starter technologies.
10. 0010_backfill_character_research.sql — initializes research progress for characters that existed before migration 0009.
11. 0011_hospital_healing.sql — hospital capacity rules, wounded troop recovery queue, and healing history.
12. 0012_battle_reports.sql — immutable battle snapshots, outcomes, round logs, and character report indexes.
13. 0013_battle_casualty_application.sql — per-side troop survivor snapshots and idempotent casualty application ledger.
14. 0014_world_map_and_march_travel.sql — realm hex tiles, world objects, character castle spawns, and idempotent March journeys.
15. 0015_monster_loot_rewards.sql — configurable resource loot and one-time monster reward claims.
16. 0016_local_world_regions.sql — generate a radius-20 playable hex area and nearby PvE/resource objects around every character castle.
17. 0017_march_gathering.sql — one-time gather claims for resource-node journeys.
18. 0018_character_starter_immortals.sql — adds five common starter Immortals, assigns them to March I for new characters, and backfills existing characters with no Immortal collection.
19. 0019_troop_tiers_4_to_10.sql — adds T4-T10 for all four troop classes, Barracks level gates, initial scaling for combat stats/costs/training time, and inventory rows for existing characters.
20. 0020_immortal_skill_progression.sql — adds six role-based skill paths (two skills per role), per-Immortal skill levels, automatic initialization for new Immortals, and safe backfill for existing collections.
21. 0021_immortal_skill_upgrade_history.sql — adds immutable idempotency/audit records for transactional skill upgrades.
22. 0022_immortal_experience_ledger.sql — adds exact-once battle XP grants per report, character and participating Immortal.
23. 0023_admin_rbac_and_chat.sql — admin roles, append-only audit log and realm chat.
24. 0024_item_inventory_and_ledger.sql — item definitions, starter item catalog, per-character inventory and item transaction ledger.
25. 0025_troop_inventory_ledger.sql — idempotent audit ledger for admin troop grants and future reward sources.
26. 0026_realm_chat_moderation.sql — realm-scoped timed chat mutes, reason and moderator attribution.
27. 0027_admin_dragon_grants.sql — idempotent audited admin Dragon grants and character Dragon linkage.
28. 0028_admin_immortal_grants.sql — idempotent audited admin Immortal grants and automatic skill initialization.
29. 0029_admin_game_events.sql — event definitions, scheduling windows, status and admin attribution.
30. 0030_admin_troop_allocations_and_reward_bundles.sql — audited admin troop allocation changes, reusable resource/item/troop reward bundles and exact-once bundle grants.
31. 0031_global_maintenance_mode.sql — persistent global maintenance switch and player-facing message.

Migrations 0001–0031 are checked by the disposable PostgreSQL service used by GitHub Actions; they have not been applied to a live or production database. Back up the database before applying migrations to any non-disposable environment. Never edit an applied migration; add a new numbered migration for changes.

Important:
- Troop progression now contains T1–T10 for infantry, cavalry, archers, and magic. T4–T10 stat, cost, and training curves are initial balance values and should be tuned using combat and economy telemetry.
- Each new character receives five March records, with March I unlocked and Marches II–V locked until progression unlocks them.
- Migration 0018 grants five common starter Immortals (Rowan, Darius, Mira, Sylvi, Orin) and fills March I. The exact starting lineup is initial game content and can be rebalanced in later data migrations.
- March formation rows and dragon/Immortal ownership are constrained by database keys.
- Troop allocation limits must be enforced inside a database transaction by the application; the schema stores the assignment ledger but does not itself enforce the aggregate allocation sum.
- The application must validate that a March has a legal formation before dispatching it.
