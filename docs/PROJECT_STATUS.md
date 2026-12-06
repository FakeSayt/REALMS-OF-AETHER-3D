# REALMS OF AETHER 3D — Project Status

Last verified: 2026-12-06
Repository: https://github.com/FakeSayt/REALMS-OF-AETHER-3D
Canonical plan: [MASTER_GAME_PLAN.md](MASTER_GAME_PLAN.md)
Recovery instructions: [RECOVERY_RUNBOOK.md](RECOVERY_RUNBOOK.md)

## Status summary

- Backend source: substantial first vertical slice implemented.
- Database migrations: 0001–0031 committed.
- Latest backend CI: run 47673387294, commit 9fb3558001b3ed4b98d86d14bb27d5216edc058d, completed successfully: migrations 0001–0031 applied to disposable PostgreSQL 17, schema smoke checks passed, Release build succeeded and all 63 tests passed. Integration coverage includes resource/item/troop grants, Immortal/Dragon grants and progression editing, Castle/realm management, event scheduling, admin troop allocation, atomic reward bundles, chat moderation and audit/idempotency. Unity scripts are not compiled by this backend workflow.
- Unity: account/castle/world-map/March gameplay flow is wired in source. Added a Windows x86_64 build entry point, PowerShell local playtest helpers, and manual GitHub Actions workflow `.github/workflows/unity-windows-playtest.yml` to build and upload a Windows artifact on a licensed self-hosted Windows x64 runner labelled `unity6`. The runner has not yet been registered/verified, so Unity Editor import, compile, runtime and Windows build remain unverified; no executable exists yet. Setup is documented in `docs/PLAYTEST_GUIDE.md` and `docs/RECOVERY_RUNBOOK.md`.
- Production: no production database, public game server, player website, admin website or live payment delivery is deployed.

Important distinction: CI success verifies the tested commit and pipeline. It does not prove production deployment, live service operation, Unity runtime behavior or complete end-to-end gameplay.

## Confirmed product decisions

- Unity 6; Windows 10/11 PC first.
- Semi-realistic stylized fantasy with subtle anime influence.
- Hybrid PvE/PvP with server-authoritative automated combat.
- March: exactly five Immortals (3 front, 2 back), one dragon and troops.
- Target five March slots, progression unlocks.
- Castle/building cap 50; three construction queues; one parallel research queue.
- Fixed building slots; online/offline production; Warehouse-based offline cap.
- Slow progression and fair F2P; purchases mainly convenience/cosmetics, no exclusive paid combat power.
- Twenty fixed buildings; see master plan.
- Email/password initial auth; Google/Steam planned.
- Maximum three active characters per account per realm; independent economies.
- Player website shop with manual PayPal.Me verification; no PayPal API configured.
- Full admin role and operations model planned.

## Implemented in source

### Backend and accounts
- .NET 10 solution with API, Core, Infrastructure and Tests.
- ASP.NET Core API, Npgsql, PostgreSQL integration and health/readiness endpoints.
- Email/password register/login/logout; Identity password hashing; random bearer sessions stored as SHA-256 token hashes; 14-day expiry; logout revocation.
- Authentication rate limit of 10 requests/minute/IP.
- Realm discovery and account-owned character create/list/select.
- Three active characters per account per realm enforced by database.

### Castle, economy and research
- Resource domain models and production/building calculators.
- Warehouse-capped offline production calculation and fractional carry.
- Castle state, fixed building slots, transactional upgrades, three queues, resource ledger and idempotency.
- Academy with 20 starter research definitions in four branches, one queue, prerequisites, server-side cost/duration and completion history.

### Troops and hospital
- Troop training calculator/service/API, one active queue, barracks requirements, research training-speed bonus, ledger and completion history.
- Troop allocation service/API for March/garrison with ownership and available-inventory checks.
- Hospital/healing service/API with wounded troops and one healing queue.
- Troop progression includes T1–T10 for infantry, cavalry, archers and magic. T4–T10 combat/cost/training curves are initial balance data and require later telemetry tuning.
- Hospital balance values are provisional.

### Combat and reports
- Deterministic C# battle simulator.
- Five-Immortal formation (3 front/2 back), troop groups and optional Dragon.
- Back-row protection and bounded rounds.
- Immutable battle report snapshots and round log.
- March-vs-March PvP resolution requires both Marches at same hex.
- Casualty calculator and idempotent application to troop inventory, wounded counts and March allocations. Default 70% wounded/30% permanent losses is provisional.
- PvE ordinary-monster resolution for a March that has arrived at its target on attack/hunt mission.
- Configurable Food/Wood/Gold monster rewards and unique reward claims.
- Concurrent PvE same-command retry and concurrent gather claim tests now exercise idempotency against PostgreSQL. Further PvP and failure-injection coverage is still required. Report save, casualties and rewards are not one end-to-end atomic operation.

### Immortals and skills
- Migration 0020 adds two role-based skills for each of six Immortal roles (12 skill definitions total), per-owned-Immortal skill levels, automatic initialization for new Immortals and safe backfill for existing collections.
- Authenticated `GET /api/v1/characters/{characterId}/immortals` returns the owned roster, base stats, level, stars, experience and skill progress; account ownership is checked server-side.
- Unity `ImmortalApiClient` can request and deserialize the roster and submit server-authoritative skill upgrades with a caller-reused idempotency key. A finished roster/skill UI and Unity Editor validation remain outstanding.
- Migration 0021 adds immutable skill-upgrade history and unique command idempotency.
- `ImmortalSkillUpgradeService` and authenticated `POST /api/v1/characters/{characterId}/immortals/{immortalId}/skills/{skillId}/upgrade` implement server-side role/level checks, a provisional Gold cost, transactional wallet/ledger updates, and exact-once retry behavior.
- Migration 0022 adds an exact-once battle XP ledger. `ImmortalExperienceService` awards server-defined participation XP from immutable battle snapshots to every participating Immortal; PvP/PvE retries can safely recover missing awards. Current provisional award is 50 XP for participation plus 25 XP for the winning side. XP is cumulative; automatic level-up uses a provisional next-level threshold of 100 × current level² total XP, capped at level 100.
- `MarchBattleService` applies unlocked personal `attack_pct`, `defense_pct`, `health_pct`, `back_row_damage_pct`, `execute_damage_pct`, plus allied `ally_attack_pct`, `ally_defense_pct`, and `ally_health_pct` auras before simulation. Healing and active `skill_damage_pct` effects are not wired yet.
- PostgreSQL tests verify skill upgrade spends Gold once, attack skill changes the battle snapshot, PvE/PvP retries award XP to both sides exactly once, and battle XP can trigger a level-up. Run 47657417436 passed all 45 tests.

### World map and Marches
- Migrations 0014–0017 add axial map, world objects, castle coordinates, March journeys, local radius-20 areas, monster/resource/ruin objects and gather claims. Migration 0018 grants five common starter Immortals and fills the first March formation.
- WorldMapService and authenticated routes for map, authenticated March overview (`GET /api/v1/characters/{characterId}/world/marches`), March dispatch, journey refresh/arrival processing, return and resource gathering.
- Gather limit is 5,000 units per journey (provisional); claim, node stock, ledger and wallet are updated transactionally.
- Monster rewards are configurable per level (provisional).
- Basic travel timing exists; advanced troop/research/terrain speed modifiers are not wired.
- Arrival processing is request-driven; background workers are not implemented.

### Unity
- Unity 6 project baseline 6000.0.0f1.
- Castle camera/HUD and editor scene generator.
- Hex world layout, world map camera/renderer, authenticated world-map API client, March timestamp animator/binding and world map scene generator.
- New AccountApiClient supports email/password registration/login, realm list, character list/create/select and logout.
- New CastleApiClient loads server castle state and starts building upgrades; temporary HUD displays resources, building levels and construction queue count.
- GameSession stores access token and selected character in memory only; no PlayerPrefs or serialized token persistence.
- WorldMapApiClient can configure itself from the authenticated GameSession and load the owned character's five March slots.
- AccountPrototypeHud now lists active server world targets and Marches, dispatches mission-specific hunt/gather/scout commands, restores in-progress journeys after login/character selection, refreshes journey status, prevents duplicate PvE button use, resolves monster battles at the destination, gathers resources, returns Marches, and displays the saved battle winner/round summary. It loads the Immortal roster, displays stats/skills, submits skill upgrades, and refreshes XP, resources and map state after rewards. The renderer replaces the offline preview with server-rendered hex tiles and world objects. This is a functional development HUD flow in source, not yet validated in Unity Editor.
- WorldMapPrototypeSceneBuilder now wires the account API, world API, development login/character HUD, server map renderer and March journey binding into the generated scene. Offline preview geometry is grouped and hidden after the server map loads.
- Added `BuildWindowsPlaytest()` to generate the scene and build `Builds/Windows/REALMS_OF_AETHER_3D.exe` through Unity BuildPipeline.
- Fixed generated-scene component initialization order: the HUD GameObject stays inactive until API clients, renderer and March binding references are assigned, then activates so Unity `Awake`/`OnEnable` callbacks subscribe with valid dependencies.
- Hardened the scene generator so missing, incompatible or null serialized component references fail the build immediately with a clear Unity `BuildFailedException` instead of silently logging a warning and producing a broken scene.
- Replaced generic `JsonArrayEnvelope<T>` DTOs with concrete `[Serializable]` array envelopes for realms, characters and March slots. Unity `JsonUtility` relies on Unity serialization and does not reliably support generic wrapper classes; the concrete DTOs avoid a runtime deserialization trap in the login/realm/character/March flow.
- Added `docker-compose.playtest.yml`, `scripts/Start-Local-Playtest.ps1`, and `scripts/Build-Windows-Playtest.ps1` to automate a local disposable PostgreSQL 17 database, API startup, and Windows x86_64 build. These scripts have been committed but not executed in this environment.
- Unity Editor import, generated scenes, end-to-end API connection and Windows build are NOT verified. Follow [PLAYTEST_GUIDE.md](PLAYTEST_GUIDE.md) for the local setup sequence.

## Administration and social systems

The current admin console, role controls, player management, grants, progression tools, realm lifecycle and chat moderation are documented in the **Admin console and in-game chat** section below. Keep that section and the Recovery Runbook synchronized with verified implementation.

## Recent hardening completed (source committed; backend CI verified at commit 31660176)

- Added an authenticated March overview service/API endpoint and Unity DTO/client method so the prototype can discover March IDs and their current status without hardcoding identifiers.
- Added Unity development HUD controls for selecting server map targets, choosing an unlocked idle March, dispatching hunt/gather/scout missions, refreshing travel status, resolving PvE monsters, gathering resources and returning.
- Added battle report detail retrieval and a HUD summary for the authoritative winner, battle type, rounds and remaining power after a PvE resolution.
- Added Immortal roster/skill controls to the Unity development HUD and wired the Immortal API client into the generated world map scene.
- Added active-March restoration after login/character switching, mission-specific journey actions, duplicate PvE action prevention, and automatic UI refresh after battle XP/rewards and resource gathering.
- Replaced runtime round-cylinder map tiles with a cached shared pointy-top hex-prism mesh and hide the local greybox preview after the first successful server map response.
- Added a PostgreSQL integration test for March overview ownership and five-slot initialization. Added [PLAYTEST_GUIDE.md](PLAYTEST_GUIDE.md) with local database/API/Unity setup and a vertical-slice checklist.
- Corrected the execute-skill test: total battle damage is not a valid assertion because the simulator caps damage at remaining target HP; the test now asserts that an attacker actually produces a boosted low-health hit. CI run 47659405887 passed all 48 tests.

- Added `WorldMapServiceIntegrationTests` against the disposable PostgreSQL CI database. Tests execute real March dispatch, same-command retry, arrival, gather, duplicate gather, return and completion; assert resource wallet/ledger/claim update exactly once; reject another account and reject reuse of an idempotency key for another target.
- CI workflow now passes `REALMS_TEST_DATABASE` to the test process and the test project references Infrastructure. Run 47649965422 passed 40 tests at that earlier milestone; run 47656731088 later passed the Release build and then-current tests, including the concurrent PvP retry test.

- Migration 0018 adds five common starter Immortals and assigns them to March I for new characters; existing characters with no Immortals are backfilled. The database smoke test now asserts five Immortals and five March I slots.

- March battle resolution now retains March row locks through report persistence and casualty application using PostgreSQL NO KEY UPDATE semantics.
- PvE idempotency is rechecked immediately after acquiring the March lock, preventing a concurrent retry from being misclassified as a second fight.
- Battle report idempotency now rejects reuse of a key for a different battle target/participants instead of silently returning an unrelated report.
- March dispatch idempotency validates the original character, March, target and mission.
- Troop allocations to Marches are now editable only while the March is idle, preventing troop composition changes during travel/combat.
- CI run 47649965422, commit 4bf51b3b, passed migration smoke test, Release build and 40 tests. PostgreSQL integration coverage verifies March dispatch/arrival/gather/retry/return, wallet and ledger exact-once behavior, ownership rejection, idempotency-key mismatch, PvE monster battle report persistence, casualty marker idempotency and reward exact-once behavior.

## Database migrations

0001–0030 are listed in [database/README.md](../database/README.md). Migrations 0023–0030 add admin RBAC/audit/chat, item/troop/Immortal/Dragon ledgers, realm chat mutes, scheduled events, troop allocation audit and reward bundles. GitHub Actions applies them to a disposable PostgreSQL 17 service only. No production database has been migrated.


## Admin console and in-game chat — current implementation (2026-12-06)

- Development console: API-hosted at `/admin/`, source in `admin-web/index.html`. This is not a production deployment.
- Owner bootstrap uses `ADMIN_BOOTSTRAP_EMAIL` and `ADMIN_BOOTSTRAP_PASSWORD`; no credentials are committed and no production owner account has been provisioned.
- RBAC roles: owner, administrator, moderator, support and event_manager. Owner-only role management has audited grant/revoke, idempotent revocation, and protection against removing the final owner or revoking the acting owner's own role.
- Player search by email/nickname is available to owner/administrator/support; results include account and character IDs, never password hashes or session tokens.
- Owner/administrator can lock/unlock accounts with a required reason. Locking revokes active sessions; self-lock and owner-lock are blocked.
- Resource grants cover Food, Wood, Stone, Gold and Crystals. Wallet, resource ledger and audit update atomically; every grant requires reason/idempotency key and is bounded.
- Migration 0024 adds 10 seeded items, custom item definitions, character inventory and transaction ledger. Owner/administrator can create custom items and grant them with stack caps, audit and idempotency. Item use/effects are not wired into gameplay.
- Troop grants use a dedicated ledger and do not alter March/garrison allocations. Owner/administrator can grant existing troop types. The admin console can inspect each character's healthy/wounded/allocated/free troop totals, discover March/garrison IDs, and set or clear allocations for an idle unlocked March or garrison. Aggregate healthy troop availability is checked transactionally; changes require an idempotency key and are audited.
- Castle level editing updates character and Main Castle rows together and blocks unsafe downgrades below existing/queued building levels.
- Immortal/Dragon catalogs and character rosters are available to owner/administrator. Admins can grant units and edit level (1–100), stars (1–6) and XP; changes are transactional and audited.
- In-game world chat supports `/help`, `/announce <message>` (owner/admin/event_manager), `/mute <accountId> <minutes> <reason>` and `/unmute <accountId>` (owner/admin/moderator). Mutes are realm-scoped, expire automatically, block sending and are audited. Owner/admin accounts cannot be muted by chat commands. Alliance/private chat remain pending.
- Logical realm administration supports creating realms and changing planned/open/maintenance/closed status. It prevents closing populated realms, taking the last open realm offline, reopening closed realms, and races with new character creation. This is not cloud server provisioning; capacity, merge and migration are not implemented.
- Event managers, owners and administrators can create draft events, set schedules and transition draft → scheduled → active → ended/cancelled. Changes are audited; no automatic event worker, player participation or reward distribution is connected.
- Reusable reward bundles can contain up to 30 resource, item and troop entries. Owner/administrator can create bundles and grant them to a character; the entire grant is atomic, item stack caps are enforced, all relevant ledgers and audit entries are written, and retries are idempotent. Bundle contents are currently limited to resources/items/troops; Immortals and Dragons are still granted through their separate tools.
- Global maintenance mode is stored in PostgreSQL and can be enabled/disabled by owner/administrator with a reason and audit record. While enabled, player API routes return HTTP 503 with the configured message; login/logout, health checks and role-protected admin routes remain available, while new registrations are blocked.
- Operational analytics shows total/active accounts, active characters, open realms, recent chat messages and admin actions. It does not report online presence, revenue or retention.
- Still missing from the full operations dashboard: realm capacity/cloud provisioning and merge/migration, event workers/rewards/participation, online/revenue/retention analytics, item consumption/effects, advanced moderation and payment workflows.
- Latest backend CI: run 47673387294, commit 9fb3558001b3ed4b98d86d14bb27d5216edc058d, success — migrations 0001–0031, PostgreSQL schema smoke checks, .NET Release build and all 63 tests passed. A separate CI step validates admin UI JavaScript syntax and verifies the hosted copy matches the source. CI does not compile Unity.

## Not implemented / planned

- Unity Editor-validated end-to-end playable loop and Windows build.
- Background workers for March arrivals/returns, queue completions, offline settlement, respawns and notifications.
- Resource-node regeneration and monster respawn.
- Boss phases, dungeons, campaign, co-op raids.
- Full Immortal/Dragon collection, equipment, level-up thresholds/rewards and remaining advanced skill effects (healing and active skill damage).
- Final troop balance and full battle skill system/replay (T1–T10 definitions are present).
- Full garrison defence, reinforcement, castle siege, alliances, diplomacy, territory, kingdoms and seasons.
- Player website, shop order/payment workflow and item delivery.
- Complete admin operations dashboard: realm capacity/merge/migration, true maintenance mode, event activation/rewards/participation workers, online/revenue/retention analytics, item use/effects, deeper progression editing and full moderation workflows.
- Google/Steam login, email verification, password reset.
- Production hosting, deployment, monitoring, backups and load/security testing.

## Next tasks — strict priority

1. **Priority 0: Unity validation.** Run the new Windows build script on a machine with licensed Unity 6 and Windows Build Support; resolve any import/compiler/build errors, then validate the connected gameplay loop.
2. **Priority 1: Windows test build.** Complete a successful x86_64 build and test it on a clean Windows machine using the local backend helper.
3. **Priority 2: background workers.** Reliable due-arrival/return, construction/research/training/healing completion, offline settlement, respawn and notifications.
4. **Priority 3: military.** Complete Immortal level-up thresholds/rewards and advanced skill effects (healing and active skill damage), then equipment, battle replay, garrison and reinforcements (T4–T10 source data already exists).
5. **Priority 4: PvE/world content.** Bosses, phases, dungeons, raids, regeneration and scalable world generation.
6. **Priority 5: social/endgame.** Alliances, territory, provinces, capital sieges, wars and seasons.
7. **Priority 6: websites.** Player portal, manual shop, extend admin panel with server/realm lifecycle, events, analytics, payments and support workflows.
8. **Priority 7: production.** Cloud, staging, secrets, monitoring, backups/restore, load/security/legal review, alpha/beta.

Detailed acceptance expectations and open owner decisions are in the Master Game Plan. Do not skip Priority 0 to add more feature breadth.

## Open owner decisions

Final troop/Immortal/Dragon balance, Warehouse caps, healing and loot rates, respawn timers, March modifiers/unlocks, season rules, character rename price/deletion policy, shop currency/prices/refunds/taxes, cloud provider/budget, realm capacity/merge policy, final art/lore/audio pipeline and launch date remain unresolved or provisional.

## Working rules

- Update this file after verified milestones.
- Update the Master Game Plan when an owner decision changes.
- Update Recovery Runbook with the latest known CI run, commit and immediate next task.
- Never claim production, Unity runtime or end-to-end behavior is tested without evidence.
- Never commit secrets, credentials, private keys, production connection strings or player personal data.
