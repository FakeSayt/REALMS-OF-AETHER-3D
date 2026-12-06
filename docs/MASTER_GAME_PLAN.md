# REALMS OF AETHER 3D — MASTER GAME PLAN
Version: 1.0
Last verified: 2026-12-06
Repository: https://github.com/FakeSayt/REALMS-OF-AETHER-3D
Default branch: main

> CANONICAL PRODUCT AND DEVELOPMENT PLAN. If chat history is lost, start here and read docs/RECOVERY_RUNBOOK.md. A planned feature is not implemented merely because it appears in this document. Verify source, tests and CI.

## 1. Product vision

REALMS OF AETHER 3D is a persistent online fantasy kingdom strategy game inspired by the broad castle/world-map/March/Immortal/dragon strategy loop of games such as Infinity Kingdom. All worldbuilding, names, art, UI, balance and code must be original.

The player develops a kingdom, improves a castle, manages resources and research, trains troops, collects and develops Immortals and dragons, creates five-unit March formations, explores a persistent world, fights monsters and other players, joins alliances, contests territory and competes in seasonal endgame events.

The experience combines:
- A detailed 3D castle/home view.
- A large persistent strategic world map using hex coordinates.
- Server-authoritative automated March combat, presented with 3D battle replays.
- Long-term kingdom progression and social/competitive play.
- Fair free-to-play economy with optional convenience and cosmetic purchases.

## 2. Owner-confirmed decisions — do not silently change

### Platform and presentation
- Engine: Unity 6.
- First target: Windows 10/11 PC.
- Art: semi-realistic stylized fantasy with subtle anime influence; neither photorealistic nor full anime.
- Main loop: castle + world map + Marches + automated tactical battles.
- Initial language target: Polish, English, Chinese, Korean, German, Spanish.
- Cloud-hosted persistent realms.
- Separate player website and web administration panel.

### Combat and Marches
- Hybrid PvE and PvP.
- Battles resolved by authoritative server simulation; Unity presents animations/replays and tactical feedback. The client never decides battle outcomes.
- Exactly five Immortals per March: three front-row positions and two back-row positions.
- One dragon may accompany a March; troops accompany the formation.
- Target five March slots per character, unlocked through progression. Migration 0004 creates five slots, first unlocked and the others locked.
- Ordinary attacks should protect the back row while the frontline survives, with explicit exceptions/skills.
- The owner wants Immortal positioning and March gameplay closer to Infinity Kingdom than a continuous player-controlled RTS.

### Castle and economy
- Maximum castle/building level: 50.
- Three construction queues.
- Fixed building slots.
- Online and offline production.
- Speedups via items and premium currency.
- Slow progression.
- Offline production cap depends on Warehouse level.
- One research queue runs in parallel with three construction queues.
- Fair F2P: purchases mainly save time or provide cosmetics; no exclusive paid combat power.

### Twenty fixed buildings
1. Main Castle
2. Barracks
3. Academy
4. Farm
5. Sawmill
6. Quarry
7. Gold Mine
8. Dragon Sanctuary
9. Hospital
10. Embassy
11. Warehouse
12. Workshop
13. Market
14. Forge
15. Castle Walls
16. Defense Towers
17. Technology Obelisk
18. Harbor
19. Magic Portal
20. Event Buildings

### Accounts and characters
- Initial login: email/password.
- Google and Steam login planned, not implemented.
- Maximum three active characters per account per realm.
- Characters have independent castle, resources, inventory, Immortals, dragons, troops and progression.
- Accounts may have characters on multiple realms.
- Paid character rename requested; price and delivery are not specified.
- Character deletion/cooldown was discussed only as a proposal; exact policy is unconfirmed.

### Shop and payments
- Website shop for registered players.
- Player selects product and target character; server creates order with unique order code.
- Payment destination supplied by owner: https://www.paypal.com/paypalme/fakevelso
- PayPal verification is manual by an administrator. No PayPal API/webhook is configured.
- Player submits transaction reference; admin independently checks the actual payment in PayPal. Screenshots alone are insufficient.
- Delivery must be one-time, transactional, auditable and bound to selected character.
- Currency, exact prices, tax/legal treatment, refunds and final catalogue require owner decisions.
- Never claim the PayPal account/destination has been independently verified by this project.

### Administration
Planned roles: owner, administrator, moderator, support, event manager.
Planned capabilities (some now implemented in the development console):
- Grant existing items and arbitrary quantities.
- Create reusable resource/item/troop reward bundles and custom items.
- Edit player levels, Castle level, resources, Immortals, Dragons and troops; manage March/garrison troop allocations.
- Send messages/rewards to all players on a server.
- Create, close, merge and migrate servers.
- Plan events, promotions and seasons.
- Complete admin action history and safe reversal of selected changes.
- Analytics for online population, revenue, activity, retention and server populations.
- Global maintenance mode with a player-facing message; player API routes return 503 while owner/administrator access remains available. New registrations are blocked during maintenance.
- Separate test servers and reward testing before publication.
- Backend-enforced permissions and audit for every privileged operation; extra confirmation for dangerous actions.

## 3. Complete planned game scope

Unless marked implemented in section 4, these are requirements/design targets, not shipped features.

### 3.1 Castle, progression and economy
- 20 fixed building slots; level cap 50; three parallel construction queues.
- One independent Academy research queue.
- Online/offline resource production and Warehouse-based offline storage cap.
- Resources: Food, Wood, Stone, Gold; Crystals/premium currency separate where appropriate.
- Resource transaction ledger for every spend, grant, reward and correction.
- Server-owned building requirements, costs, durations, unlocks and bonuses.
- Define gameplay roles for Workshop, Forge, Market, Harbor, Magic Portal and Event Buildings during implementation.
- Production and completion use UTC server timestamps, never client clocks.

### 3.2 Academy and research
Four branches:
- Economy: Food/Wood/Stone/Gold production, Warehouse/offline storage.
- Military: March speed, attack, defense, hospital capacity, training speed.
- Defense: walls, towers, garrison, siege, repairs.
- Dragons: health, elemental skill damage, defense, XP, attack.
Research levels, prerequisites, costs, durations and effect values are server-owned. Current migration seeds 20 initial research definitions; this is a starter catalogue, not the final tree.

### 3.3 Troops, Immortals, dragons and equipment
- Every new character starts with five common Immortals (Rowan, Darius, Mira, Sylvi, Orin) already placed in March I as 3 front + 2 back. This is implemented by migration 0018; initial stats are tuning defaults.
- Four troop classes: Infantry, Cavalry, Archer, Magic.
- Target troop tiers T1–T10. Database seeds T1–T10 for each of the four classes (migration 0019); tier stats, costs and training curves remain provisional.
- Proposed Barracks unlock milestones: T1 start; T2 level 5; T3 level 10; T4 level 15; T5 level 20; T6 level 25; T7 level 30; T8 level 35; T9 level 40; T10 level 45. Barracks level 50 may grant special training/capacity bonuses. This is proposed tuning, not final balance.
- Troops assigned to Marches or garrison; allocations cannot exceed healthy inventory.
- Hospital stores wounded troops; healing is a timed resource-cost queue.
- Immortals: collection, leveling, ascension, equipment, skills, elemental affinities, rarity, shards/materials.
- Current Immortal foundation: five starter units per character; six role skill paths with two skills per role (12 definitions), each skill level 0–10. Migration 0020 seeds definitions and initializes owned role skills.
- Skill upgrades are server-authoritative, require the matching Immortal role and unlock level, spend Gold transactionally, and use idempotency keys plus an audit history. Current provisional cost is 250 × next skill level² Gold.
- Battle participation grants each participating Immortal provisional 50 XP, plus 25 XP for the winning side. Migration 0022 and an append-only ledger prevent duplicate XP on retries.
- Immortal XP is cumulative; provisional next-level threshold is 100 × current level² total XP, with automatic level-up to the cap of 100. All XP and threshold values require balance testing.
- Attack, defense and health skill percentages currently modify the Immortal's server-calculated battle stats. Healing, execute, back-row targeting and team aura effects remain planned simulator work.
- Dragons: collection, XP, levels, skills, elements, equipment/materials and March assignment.
- Equipment: slots, rarity, crafting, enhancement, materials and set bonuses; catalogue/balance remain to be designed.
- Mark all unapproved stats, characters, skill values, Gold costs, XP awards and progression curves as proposals.

### 3.4 Marches and world map
- Persistent world per realm using axial hex coordinates.
- Terrain target: Plains, Forest, Mountain, Volcano, Tundra, Shadowlands, Water.
- World objects: player castles, monsters, bosses, resource nodes, ruins, temples, portals, alliance territory, forts, capitals, events.
- March missions: attack, gather, scout, reinforce, hunt.
- Server calculates travel time from hex distance, troop/technology/skill bonuses, terrain and speedups. Current basic travel timing exists; advanced bonuses are not wired.
- Server timestamps define outbound, arrival, return and completion.
- A background worker must process due arrivals without requiring a player to open/poll a screen.
- March requires valid five-Immortal formation before dispatch.
- Prevent duplicate March orders and reward/gather claims with idempotency keys and DB constraints.
- World generation/spawn protection must prevent castle overlap and unfair spawn clustering at scale.
- Per-character radius-20 regions are a bootstrap prototype, not final global realm generation/partitioning.

### 3.5 PvE
Planned: campaign/story missions, monsters and level bands, elite monsters, dungeons, ruins, elemental trials, dragon nests, temples, portals.
Working boss names/proposals: Azhakar (Fire), Frostmourne (Ice), Noxar (Shadow).
Bosses need phases, mechanics, contribution scores, rankings, rewards and respawn schedule. Add co-op raids and alliance boss events.
Add monster respawn, resource regeneration, reward caps and anti-bot/anti-farming protections.
Monster rewards must be server-authoritative, auditable and one-time per spawn/claim.
Current implementation is only a first ordinary-monster battle slice; no boss phases, respawns or co-op raids.

### 3.6 PvP, defence, kingdoms and alliances
Planned: player castle attacks/defence, March-vs-March combat, resource-node contests, territory control, garrisons, reinforcements, alliance support, forts, provinces, capital control, alliance creation/roles/diplomacy/invitations/contributions/technology/territory/wars.
Proposed capital siege phases: outer walls, gate, inner fortress, crown chamber, coronation.
Offline attacks are allowed but must have safeguards:
- New-player shields and safe zones.
- Strength-based attack restrictions.
- Resource protection and loot caps.
- Hospital/wounded recovery.
- Garrison and alliance reinforcements.
- Offline defense simulation and alerts.
- Anti-farming/repeated-target safeguards.
Never let one attack erase all progress or all stored resources.

### 3.7 Rankings, power and seasons
Planned metrics:
- STP for every March.
- Total account/character power.
- Alliance Power and Kingdom Power.
- PvP wins, weekly growth, season best.
- Combat Rating and Strategic Rating.
Proposed season: 58 days (7 registration, 42 play, 7 final war, 2 settlement). This is a proposal, not final owner-approved schedule.
Permanent progression remains; seasonal territory/control/score/rankings reset or settle under published rules. Add seasonal rewards, leaderboards, historical records and anti-exploit scoring.

### 3.8 Player website and monetization
Player portal: account/character selection, catalogue, orders, transaction reference submission, order status/history, news, events, support and account tools.
Use server-owned prices, minor-unit money values, currency code, order idempotency, transaction uniqueness and inventory ledger delivery.
Manual PayPal workflow until a formal provider integration is explicitly approved. Client must never grant items or approve payments.

### Admin and chat implementation checkpoint (2026-12-06)

The development admin console at `/admin/` has a growing server-authoritative feature set:
- RBAC roles (owner, administrator, moderator, support, event_manager), environment-configured owner bootstrap and append-only audit log.
- Player search, account lock/unlock with session revocation, resource/item/troop grants, custom item definitions, Immortal/Dragon grants and progression editing, and Castle level editing.
- Troop inventory/assignment discovery and transactional March/garrison allocation editor; aggregate healthy troop limits are enforced.
- Reusable resource/item/troop reward bundles with atomic multi-ledger delivery and idempotent retries.
- Logical realm lifecycle, scheduled event records, operational database-count analytics and audited global maintenance mode.
- World chat, `/help`, role-gated `/announce`, timed `/mute` and `/unmute`; Unity development HUD chat source.
- CI migration 0031 and the current backend suite pass: 63/63 tests. CI also checks inline admin JavaScript syntax and verifies the hosted page matches the source.

This is still a development console, not a deployed production service. Outstanding administration work includes cloud realm provisioning/merge/migration, automated event workers and reward participation, online/revenue/retention telemetry, item consumption/effects, alliance/private chat, advanced moderation, support tools, payment workflows and safe reversal of selected operations. Do not expose fake or client-only controls.
 
### 3.9 Admin website and operations
Separate web app with RBAC, owner controls, player/account/character search, controlled grants/adjustments with reason codes, custom items/bundles, server/realm operations, events/seasons/news/promotions, analytics, maintenance, player support, audit and safe reversals.
Keep test and production realms isolated.

### 3.10 Infrastructure, reliability and security
Target architecture:
- Unity 6 Windows client.
- ASP.NET Core 10 C# API.
- PostgreSQL source of truth.
- Redis later for cache, rate limiting, presence and coordination.
- Background workers later for completions, offline production, March arrival, respawns, seasons and notifications.
- Separate player and admin web applications.
- Cloud hosting, logs, metrics, alerts, backups, restore drills and deployment automation.
- Server-authoritative state; Unity sends intent only.
- UTC timestamps, UUIDs, transactions, idempotency, ownership checks, rate limits and audit records.
- Never commit secrets, credentials, production connection strings, private keys or player personal data.
- Review privacy/GDPR, consumer/payment rules, age rating, moderation, abuse reporting and applicable law before public launch.

## 4. Verified implementation inventory at 2026-12-06

Status labels:
- IMPLEMENTED IN SOURCE: code/migration exists, not automatically production-ready.
- CI VERIFIED: relevant GitHub Actions run succeeded.
- PROTOTYPE: intentionally incomplete first slice.
- NOT TESTED IN UNITY/PRODUCTION: no editor/runtime/deployment validation.

### 4.1 Backend foundation — IMPLEMENTED; CI VERIFIED
- .NET 10 solution: API, Core, Infrastructure, Tests.
- ASP.NET Core API and Npgsql/PostgreSQL wiring.
- /health and /health/ready.
- Email/password register/login/logout.
- Identity password hashing; random bearer token with SHA-256 token hash in DB; 14-day session; logout revocation.
- Authentication rate limit: 10 requests/minute/IP.
- Realm discovery; account-owned character create/list/select.
- Three active characters per account per realm enforced by DB.
- Email verification, password reset/recovery, Google login and Steam login are not implemented.

### 4.2 Castle/economy/research — IMPLEMENTED IN SOURCE
- Resource domain objects and production/building calculators.
- Warehouse-capped offline production calculation and fractional carry.
- Castle state, fixed building slots, transactional upgrades, three queues, resource ledger and idempotency.
- Academy with 20 seeded research definitions in four branches, one queue, prerequisites, server-side cost/duration and completion history.
- Balance defaults remain provisional.

### 4.3 Troops/hospital — IMPLEMENTED IN SOURCE
- Troop training calculator/service/API, one active training queue, barracks requirements, research speed bonus, ledger, completion history.
- Troop allocation service/API for March and garrison; server ownership and available-inventory checks.
- Hospital/healing service/API; wounded troops and one healing queue.
- Initial troop seed is T1–T3 only.
- Hospital rates are provisional.

### 4.4 Combat and reports — IMPLEMENTED IN SOURCE; core tests previously passed
- Deterministic C# BattleSimulator.
- Five Immortals in 3 front + 2 back positions; troop groups and optional Dragon.
- Back-row protection and bounded rounds.
- Immutable report snapshots and round log.
- March-vs-March PvP resolution requires both Marches at same hex.
- Casualty calculator and transactional/idempotent troop casualty application; default 70% wounded / 30% permanent losses is provisional.
- PvE monster resolution for a March that arrived at target on attack/hunt mission.
- Monster reward configuration and one-time reward claims.
- Important limitation: report save, casualty application and rewards are not one end-to-end atomic operation. Retry/idempotency exists, but failure-injection and PostgreSQL integration tests are still required.

### 4.5 World/March — IMPLEMENTED IN SOURCE; CI VERIFIED
- Migration 0014 creates axial world tiles, objects, castle coordinates, March journey records and constraints.
- Migration 0016 creates radius-20 local hex area around each castle, nearby monster/ruin/resource nodes, and backfills existing castles.
- Migration 0017 creates one-time gather claims.
- Migration 0018 grants five common starter Immortals (Rowan, Darius, Mira, Sylvi, Orin) and assigns them to March I for new characters; backfills existing characters with no Immortals.
- WorldMapService and authenticated routes:
  - GET /api/v1/characters/{characterId}/world?radius=12
  - POST /api/v1/characters/{characterId}/world/marches/{marchId}/dispatch
  - GET /api/v1/characters/{characterId}/world/marches/{marchId}
  - POST /api/v1/characters/{characterId}/world/marches/{marchId}/return
  - POST /api/v1/characters/{characterId}/world/marches/{marchId}/gather
  - POST /api/v1/characters/{characterId}/battles/resolve-monster
- Gathering up to 5,000 units per gather journey; provisional. Node stock, claim, ledger and wallet are designed to update in one transaction.
- Monster rewards configurable Food/Wood/Gold per level; provisional.
- Basic travel uses 60 seconds/hex with minimum 15 seconds/hex in calculator; research/troop/terrain modifiers not wired.
- Arrival processing is request-driven, not a background worker.
- Unity map API/renderer/animator scripts are committed but not imported/tested in Unity Editor.
- Unity AccountApiClient, in-memory GameSession, CastleApiClient and temporary AccountPrototypeHud are committed; the generated world-map scene wires account login, castle state/upgrades, world API, server map renderer and March animator. Still untested in Unity Editor.
- CI run 47650225485, commit eb552f7c, succeeded: migrations 0001–0018, character initialization smoke test, .NET restore, Release build and 41 tests. Four PostgreSQL integration tests execute March dispatch, arrival, gathering/return, ownership, PvE battle reports, casualty idempotency and monster reward retries. Always check for a newer run.

### 4.6 Unity client — PROTOTYPE; NOT TESTED IN UNITY
Committed:
- Unity project skeleton at unity-client; baseline 6000.0.0f1.
- Castle orbit camera and preview HUD.
- Editor generator for greybox castle scene.
- Hex world layout, world map camera, runtime renderer, map API client, March journey animator/binding, world-map scene generator.
Not done:
- Unity Editor has not been opened in this environment.
- Generated scenes/materials are not committed.
- No verified Windows build.
- No end-to-end Unity login/API connection.
- No finished character/castle art, animation, UI/UX, sound or production assets.

### 4.7 Database/deployment reality
- SQL migrations 0001–0018 exist.
- CI applies them to disposable PostgreSQL 17 only.
- Local development Compose file exists.
- No production database has been provisioned or migrated.
- No public production API/game server/player website/admin website/payment delivery system is deployed.
- Passing CI does not prove production readiness or a playable live game.

## 5. Immediate next work — strict order

### Priority 0 — reconcile and harden current vertical slice
1. Inspect latest main and run CI.
2. Review migrations 0001–0018 against actual service SQL, especially troop inventory/wounded columns, resource ledger constraints, world object uniqueness and character deletion semantics.
3. PostgreSQL integration tests now execute March dispatch/arrival/gather/retry/return, wallet/ledger exact-once behavior, ownership rejection, idempotency-key mismatch, PvE battle report persistence, casualty marker and monster reward retry. Extend this with:
   - create account/character;
   - create March formation and allocations;
   - dispatch March;
   - process due arrival with controllable/test clock;
   - gather resource and retry same request;
   - resolve monster battle and retry;
   - verify casualty application, rewards, ledger, node depletion and no duplicate grants.
4. Add concurrency/failure tests for simultaneous gather, monster reward claim, duplicate idempotency key and partial failures.
5. Ensure deleted characters cannot execute commands; review all service methods for active-character ownership and realm checks.
6. Fix bugs before adding breadth.
7. Update status only with evidence.

### Priority 1 — finish first playable Unity vertical slice
1. Open unity-client in Unity 6.0.0f1 or compatible Unity 6.
2. Resolve compiler/import errors and commit required package changes.
3. Generate/save castle and world map prototype scenes.
4. Wire AccountApiClient into a login/register/realm/character selection HUD.
5. Configure WorldMapApiClient from GameSession after character selection.
6. Connect castle and world map state APIs; render server terrain, objects, castle and March states.
7. Dispatch March, display authoritative ETA, refresh state, show arrival, gather and return.
8. Resolve one monster battle; display report, casualty and reward outcome.
9. Run Windows 10/11 development build and record exact results.
10. Never embed bearer tokens, DB credentials or production secrets in Unity assets.

### Priority 2 — world simulation workers
1. Hosted background worker/queue for due March arrivals and returns.
2. Reliable scheduled building, research, training, healing completion and offline production settlement.
3. Resource-node regeneration and monster respawn with server schedules/spawn limits.
4. March state machine, cancellation/recall rules, travel modifiers and terrain rules.
5. Notifications for arrival, battle, attack, healing, construction and research.
6. Idempotent workers safe across multiple server instances (PostgreSQL locking initially; Redis/queue later).

### Priority 3 — finish military
1. Seed/balance T4–T10 for all four troop classes.
2. Define all five March unlock requirements/capacity.
3. Expand Immortal catalogue, ownership, shards, rarity, equipment and remaining skill effects; the initial starter roster, role skills, Gold upgrades, battle XP and core stat bonuses now exist in source.
4. Implement dragon catalogue, elements, skills, XP, leveling and assignment.
5. Complete battle skills, cooldowns, elemental interactions, targeting, healing, execute effects, back-row bonuses, team buffs/debuffs and troop counters.
6. Build deterministic battle replay event format for Unity.
7. Add PvP eligibility, cooldowns, shields, anti-farming and loot caps.
8. Implement garrison defense and reinforcement Marches.

### Priority 4 — PvE and world content
1. Monster tiers/reward tables and elite/rare spawns.
2. Bosses with phases, contribution score, reward distribution and respawn.
3. Dungeons, campaign, ruins, elemental trials, dragon nests and portals.
4. Co-op raids and alliance boss contribution.
5. Map generation/partitioning for many players; prevent spawn overlap/resource starvation.

### Priority 5 — alliances, territory, kingdoms and seasons
1. Alliance create/join/leave, roles, invitations, chat/moderation and member management.
2. Alliance technology, contributions, shared benefits and treasury rules.
3. Territory claims, flags, forts, provinces and resource territories.
4. Diplomacy, war declarations, preparation windows and scoring.
5. Capital siege phases and coronation.
6. Seasonal scoring, rankings, rewards, history and reset/settlement.
7. Offline protection, newbie shields and anti-farming across all PvP modes.

### Priority 6 — web, shop and admin
1. Player website with account/character portal.
2. Product catalogue and server-owned price/order model.
3. Manual PayPal verification workflow; unique transaction references, one-time delivery, ledger and audit.
4. Owner decides currency, prices, refunds, taxes, terms, privacy policy and support process.
5. Admin website and RBAC.
6. Grants, custom items/bundles, server operations, events, analytics, maintenance, player support, audit and safe reversals.
7. Isolate test and production realms.
8. No PayPal API unless owner explicitly approves and secure provider credentials/webhooks are designed.

### Priority 7 — production and launch
1. Choose cloud provider, region, hosting budget, DB tier and operational owner.
2. Provision staging first; managed secrets and TLS.
3. Structured logs, metrics, alerts, tracing, rate limits and appropriate WAF/DDOS protection.
4. Encrypted automated backups and tested restores.
5. Load test API, DB, map reads, March workers, combat and concurrent reward claims.
6. Security review, dependency scan, penetration test, abuse/exploit review.
7. Privacy/terms/payment/support/legal review.
8. Closed alpha, telemetry, economy balance, then beta.
9. Public launch only after rollback, support, incident response and data recovery have been tested.

## 6. Non-negotiable engineering rules
- Unity client is untrusted. It sends commands/intents; server computes and validates all state.
- Never trust client prices, resources, grants, troop quantities, power, battle outcomes, loot, timestamps or payment status.
- Check authenticated account owns active character and every referenced entity belongs to same realm.
- Transactions for resource spending, rewards and casualty application.
- Unique idempotency keys and DB constraints for commands/grants.
- Append-only ledger for resources, premium currency, inventory grants, purchases and admin actions.
- UTC timestamps, bounded inputs, tests for calculations/ownership/failure/concurrency/retries/migrations.
- Never change an applied migration; add a new numbered migration.
- Never claim deployed/playable/Unity-tested/production-ready without direct evidence.
- Label unapproved numbers PROVISIONAL.

## 7. Owner decisions still open
Do not silently invent:
- Final troop/Immortal/Dragon stats, skills, rarities, upgrade curves and equipment catalogue.
- Warehouse caps and production rates.
- Hospital wounded percentage, healing rates/costs, node gather rates, monster reward rates and respawn timers.
- March travel modifiers and unlock progression.
- Final season length/rules (58 days is a proposal).
- Character rename price; deletion/cooldown policy.
- Shop currency, prices, catalogue, refunds, taxes/legal setup.
- Server regions, realm capacity, auto-create threshold, merge rules and cloud provider/budget.
- Final art pipeline, lore, sound/music and localization process.
- Public launch date and monetization details.

## 8. Source-of-truth hierarchy
When sources disagree:
1. Current code, DB schema/migrations, automated tests and latest successful CI for implementation facts.
2. This MASTER_GAME_PLAN.md for owner-approved product decisions and planned scope.
3. docs/PROJECT_STATUS.md for concise progress, updated with evidence.
4. docs/ARCHITECTURE.md, backend/README.md, database/README.md and unity-client/README.md for subsystem instructions.
5. Chat history only as historical context. Chat is not canonical.

Every completed task should update code/tests, subsystem docs and PROJECT_STATUS. Update this plan when a product decision changes.
