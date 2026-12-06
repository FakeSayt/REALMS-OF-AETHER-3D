# Backend development

## Requirements

- .NET 10 SDK
- Docker Desktop or Docker Engine with Compose
- PostgreSQL 15+ (the local Compose service uses PostgreSQL 17)

## Start a local database

From the repository root:

```bash
docker compose -f deployment/docker-compose.dev.yml up -d
```

Set the connection string for the API process:

PowerShell:
```powershell
$env:REALMS_DATABASE = "Host=localhost;Port=5432;Database=realms;Username=realms_dev;Password=realms_dev_only"
```

Bash:
```bash
export REALMS_DATABASE='Host=localhost;Port=5432;Database=realms;Username=realms_dev;Password=realms_dev_only'
```

The Compose credentials are for local development only. Never reuse them in production.

## Apply database migrations

Apply every SQL file in `database/migrations` in ascending numeric order, once, to a new database. For example, with psql installed:

```bash
for file in database/migrations/*.sql; do
  psql "$REALMS_DATABASE" -v ON_ERROR_STOP=1 -f "$file"
done
```

PowerShell:
```powershell
Get-ChildItem database/migrations/*.sql | Sort-Object Name | ForEach-Object {
  psql $env:REALMS_DATABASE -v ON_ERROR_STOP=1 -f $_.FullName
  if ($LASTEXITCODE -ne 0) { throw "Migration failed: $($_.Name)" }
}
```

Do not rerun migrations against a database where they have already been applied.

## Restore, build, and test

From the repository root:

```bash
dotnet restore backend/REALMS-OF-AETHER.sln
dotnet build backend/REALMS-OF-AETHER.sln --no-restore
dotnet test backend/REALMS-OF-AETHER.sln --no-build
```

## Run the API

```bash
dotnet run --project backend/Realms.Api/Realms.Api.csproj
```

The API exposes `/health` (process liveness), `/health/ready` (PostgreSQL readiness), `POST /api/v1/auth/register`, `POST /api/v1/auth/login`, `POST /api/v1/auth/logout`, and `GET /api/v1/account/me`. Public realm discovery is available at `GET /api/v1/realms`; authenticated character routes are `GET /api/v1/characters`, `POST /api/v1/characters`, and `POST /api/v1/characters/{characterId}/select`. Castle economy routes are `GET /api/v1/characters/{characterId}/castle` and `POST /api/v1/characters/{characterId}/castle/buildings/{buildingId}/upgrade` (JSON body: `idempotencyKey`). The castle read accrues production up to the Warehouse offline cap, completes due construction, and returns resource balances, building levels, and active queues. Upgrade commands debit resources, write the ledger, and reserve one of three queues in one transaction.

Register/login requests use JSON with `email` and `password`. Passwords must be 12–256 characters. Successful responses return a 14-day bearer access token. Send it as `Authorization: Bearer <token>` to access the account endpoint.

The server stores an ASP.NET Core Identity password hash and a SHA-256 hash of each random session token. The raw token is returned only once to the client. Sessions expire after 14 days and can be revoked through logout. Registration and login are rate-limited to 10 requests per minute per source IP. Email verification, password reset, and account recovery are not implemented yet. Character creation is limited to 3 active characters per account per realm and automatically selects the newly created character.

## Current scope and limitations

PostgreSQL persistence and email/password authentication are now wired into the API source. The database migrations are exercised against disposable PostgreSQL in GitHub Actions; they have not been applied to a live or production database. The API has not yet been run against a live development environment. Google/Steam sign-in, email verification, password reset, and Unity connectivity remain future work. The character endpoints and authentication hardening are implemented in source, but need database-backed integration testing.


## Immortal roster and skill foundations

- `GET /api/v1/characters/{characterId}/immortals` returns the authenticated character's owned Immortals, base stats, level, stars, experience, and role skill progress.
- Migration 0020 defines two role skills for each of the six roles (tank, warrior, archer, mage, healer, support), with server-owned effect keys, per-level values, unlock levels, and a maximum skill level of 10.
- New Immortals receive their role skills automatically; existing collections are backfilled without changing levels, stars, experience, or March formations.
- The roster query verifies character ownership and does not expose another account's collection.
- Skill definitions and progression storage are foundations only: skill upgrades, XP acquisition, and applying skill effects to battle calculations are not yet implemented.
- Unity now has an API client DTO/loader for reading the roster; a polished in-game roster screen and Unity Editor validation are still pending.


## Troop allocations

`PUT /api/v1/characters/{characterId}/training/allocations` replaces the quantity of one troop type assigned to a March or the garrison. Send `troopId`, `assignmentType` (`march` or `garrison`), `assignmentId`, and `quantity`. A quantity of `0` removes that allocation. The API locks the character and troop inventory in one transaction, checks the unassigned healthy troop count, and prevents double assignment across Marches and garrison. The database trigger additionally verifies that the target March is unlocked and belongs to the same character.


## Hospital and healing

- `GET /api/v1/characters/{characterId}/hospital` returns Hospital level, current healing capacity, troop health/wounded counts, and the active healing queue.
- `POST /api/v1/characters/{characterId}/hospital/heal` accepts `troopId`, `quantity`, and `idempotencyKey`.
- Healing requires an active Hospital building (level 1+), enough wounded troops, available batch capacity, and sufficient Food/Gold. Completion returns healed troops to the healthy inventory.
- The server charges resources and records the resource ledger, starts the queue, and completes due healing in database transactions. A character can have one active healing queue.
- Initial balance values are configurable in `hospital_rules` (migration 0011); current values are provisional tuning defaults, not final game balance.


## March battle simulation (core engine)

The pure C# `Realms.Core.Military.BattleSimulator` runs deterministic, server-side auto-battles:

- Five Immortals are validated and positioned as three front-row slots plus two back-row slots.
- Troop groups and an optional Dragon join the March as separate combatants.
- Front-row defenders protect the back row from ordinary attacks; back-row-capable attackers and Dragons can select targets behind the frontline.
- Attack, defense, health, troop quantity, damage dealt/taken, survivors, round log, remaining power, and winner are returned in a battle report.
- The simulation has a bounded round count and no client-controlled combat outcomes.

This is the first combat-resolution slice. Migration 0012 stores immutable squad snapshots, the round log, outcome, ruleset version, and remaining power. `BattleReportService` persists reports from trusted server-side resolution and exposes authenticated history at `GET /api/v1/characters/{characterId}/battles?limit=25` and authorized detailed snapshots/round logs at `GET /api/v1/characters/{characterId}/battles/{reportId}`. The Unity client cannot submit a result; the save method accepts only server-created simulation objects. The first March-vs-March PvP resolution endpoint is `POST /api/v1/characters/{characterId}/battles/resolve`, accepting attackerMarchId, defenderCharacterId, defenderMarchId, and idempotencyKey. It loads the five Immortals, assigned troop groups, and optional Dragon directly from PostgreSQL; Immortal/Dragon levels currently use a provisional +5% per level stat scaling. It requires both Marches to be in the same realm and stores the result through BattleReportService. This is a development integration: battle matching, travel-triggered automatic combat, skills, elemental effects, and world-object reward resolution remain future work.


## Battle casualty calculation (first slice)

`BattleCasualtyCalculator` converts troop survivors from the trusted battle result into remaining troops, hospital wounded, and permanent losses. Its default wounded share is 70% of troop losses and is a provisional server-side tuning value. It deliberately excludes Immortals and Dragons. The calculator is covered by unit tests. The calculated values are now applied transactionally to troop inventory, Hospital wounded counts, and March allocations, with an idempotency ledger.


## Battle casualties

March-vs-March resolution now requires both Marches to have arrived at the same world-map hex. It persists per-unit survivor results alongside the immutable battle report, then applies troop losses in a separate PostgreSQL transaction. By default, 70% of lost troops become wounded and 30% are permanently lost (provisional balance). Wounded troops are removed from healthy inventory and added to the Hospital wounded count; March allocations are reduced by all losses. A unique `battle_casualty_applications` marker makes each report side idempotent, and the marker plus inventory/allocation changes commit or roll back together. If casualty application fails after report creation, retrying the same idempotency key can safely finish the application.

Migration 0013 adds the result snapshots and application ledger. This currently covers troop casualties for March-vs-March PvP only; Immortals and Dragons are not permanently lost, and PvE/world encounters, March travel/arrival, return journeys, and full atomic battle-report-plus-casualty persistence remain future work.


## World map and March travel

Migrations 0014 and 0016 add axial hex tiles, realm world objects, per-character castle coordinates, and a persistent journey ledger. Every character castle receives a radius-20 local hex region with nearby monsters, resource nodes, and ruins; existing characters are backfilled too.

Authenticated API routes:
- `GET /api/v1/characters/{characterId}/world?radius=12` — map tiles and visible objects around the castle (radius 1–20).
- `POST /api/v1/characters/{characterId}/world/marches/{marchId}/dispatch` — dispatch an unlocked, idle March with five assigned Immortals. Body: `targetObjectId`, `mission` (`attack`, `gather`, `scout`, `reinforce`, `hunt`), and `idempotencyKey`.
- `GET /api/v1/characters/{characterId}/world/marches/{marchId}` — read journey and process an arrival only when database time says it is due.
- `POST /api/v1/characters/{characterId}/world/marches/{marchId}/return` — order a March at its destination to return.

Hex distance uses axial coordinates. Initial travel tuning is 60 seconds per hex, reduced by speed bonuses in the pure calculator (minimum 15 seconds per hex); no technology or troop speed bonuses are yet wired into dispatch. Arrival processing is currently request-driven rather than a background worker. Dispatch, arrival, and return are persisted and account-scoped. PvP can be resolved once two Marches are at the same hex; PvE monster resolution, gathering rewards, and reinforcement effects are not yet connected to arrival. March movement uses a single outbound/return journey record. Unity now contains a hex-map renderer, API client, and March timestamp-based animator; these scripts have not yet been imported or tested in Unity Editor.


### PvE monster battles

`POST /api/v1/characters/{characterId}/battles/resolve-monster` accepts `attackerMarchId`, `monsterObjectId`, and `idempotencyKey`. The March must have completed its outbound journey to that exact monster with an `attack` or `hunt` mission. The server creates a level-scaled five-unit monster squad, simulates the battle, persists an immutable PvE report, and applies attacker troop casualties through the same idempotent Hospital/inventory pipeline. A defeated monster is marked depleted. Repeated commands return the original report and do not apply casualties twice; a different command cannot start a second monster battle during the same March journey.

Monster combat stats are currently generated from the world-object level as prototype balance. Winning grants configurable Food, Wood, and Gold per monster level, recorded in the resource transaction ledger; a unique monster reward claim prevents duplicate payouts. Initial rates are provisional. Monster respawn timers, boss phases, and co-op PvE are not implemented yet.


### World resource gathering

`POST /api/v1/characters/{characterId}/world/marches/{marchId}/gather` collects up to 5,000 units from the resource node reached by the March's active `gather` journey. The server locks the journey and node, decreases node stock, inserts a per-journey claim and resource transaction, and credits the character wallet in one transaction. Repeating the request returns the original claim; a March cannot gather twice in one journey. The 5,000-unit limit is a provisional tuning value.


### Starter Immortal formation

Migration 0018 adds five common starter Immortals (Rowan, Darius, Mira, Sylvi, Orin) and automatically assigns them to the three-front/two-back positions of March I. This ensures a new character can form and dispatch the first March without requiring a premium purchase or a gacha unlock. Existing characters with no Immortal collection are backfilled. The starter stats are initial tuning values.


### PostgreSQL world-map integration tests

The CI test project references the Infrastructure layer and receives `REALMS_TEST_DATABASE` from the disposable PostgreSQL service. `WorldMapServiceIntegrationTests` executes real service methods and database writes:
- Dispatch March I and retry the same command; the same journey ID is returned.
- Advance the journey using a test-only database timestamp update, then process arrival.
- Gather from the node twice; wallet balance, gather claim and resource ledger change exactly once.
- Return the March, process its due return, and assert March status returns to idle.
- Reject a command from a different account and reject an idempotency key reused for another target.

Latest verified run: [GitHub Actions 47649965422](https://github.com/FakeSayt/REALMS-OF-AETHER-3D/actions/runs/47649965422), 40 tests passed. This tests the disposable CI database only, not a production database.


### PostgreSQL PvE battle integration test

A second end-to-end integration path creates a real character, dispatches its starter March to a seeded monster, advances arrival in the test database, then calls `MarchBattleService.ResolveMonsterAsync`. It verifies:
- An immutable battle report is persisted and can be retried with the same report ID.
- The per-character casualty application marker exists exactly once.
- If the attacker wins, the monster reward claim and three configured resource-ledger rewards are applied exactly once; a defender victory grants no reward.

Latest verified CI: [run 47650225485](https://github.com/FakeSayt/REALMS-OF-AETHER-3D/actions/runs/47650225485), 41 tests passed including four PostgreSQL integration tests. CI uses disposable PostgreSQL only.
