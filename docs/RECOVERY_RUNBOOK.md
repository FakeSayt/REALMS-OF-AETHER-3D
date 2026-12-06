# REALMS OF AETHER 3D — RECOVERY RUNBOOK
Version: 1.0
Last verified: 2026-12-06

> PURPOSE: Recover the project if ChatGPT memory, conversation history or the previous development session is lost. This document must work without prior chat context.

## 1. Repository identity
- GitHub repository: https://github.com/FakeSayt/REALMS-OF-AETHER-3D
- Slug: FakeSayt/REALMS-OF-AETHER-3D
- Default branch: main
- Engine: Unity 6 (baseline 6000.0.0f1)
- Backend: .NET 10 / ASP.NET Core
- Database: PostgreSQL 15+ (CI uses PostgreSQL 17)
- First platform: Windows 10/11 PC

## 2. First actions after a reset
1. Open repository and inspect latest commit on main.
2. Read in this order:
   - README.md
   - docs/MASTER_GAME_PLAN.md
   - docs/PROJECT_STATUS.md
   - docs/ARCHITECTURE.md
   - backend/README.md
   - database/README.md
   - unity-client/README.md
   - this file
3. Inspect complete repository tree. Do not rely on remembered file names/status from old chat.
4. Check latest GitHub Actions run; inspect job steps and logs. Record commit SHA, run ID and conclusion.
5. Compare latest commit to PROJECT_STATUS. If stale, update status from evidence before coding.
6. Inspect relevant source and migrations before modifying. Fetch current file contents and current blob SHA before every GitHub file update.
7. Continue from Priority 0 in MASTER_GAME_PLAN.md unless newer verified status says it is complete.

## 3. What the project is
Persistent online fantasy kingdom strategy: castle development, resources, research, troops, five-Immortal Marches (3 front + 2 back), one dragon, persistent hex world, server-authoritative PvE/PvP, alliances, territory wars, sieges, seasons, player website/shop and admin website.
The owner wants the broad strategic loop of Infinity Kingdom: castle/home + world map + March formations + two-row Immortals + dragon + automated battles. Make all game content original; do not copy proprietary art, names, UI, code or assets.

## 4. Confirmed owner decisions
- Unity 6; Windows PC first.
- Semi-realistic stylized fantasy with subtle anime influence.
- Hybrid PvE/PvP, automated server-authoritative battles.
- Exactly five Immortals per March: three front, two back; one dragon and troops.
- Five March slots target, progression unlocks.
- Castle/buildings level cap 50; three construction queues.
- One parallel Academy research queue.
- Online/offline production; Warehouse caps offline production.
- Slow progression; fair F2P. Payments mostly convenience/cosmetics, no exclusive paid combat power.
- 20 fixed buildings; see docs/MASTER_GAME_PLAN.md.
- Email/password initial auth; Google/Steam planned later.
- Up to three active characters/account/realm; independent economies.
- Shop through player website, PayPal.Me manual verification only, no PayPal API configured.
- Admin roles/features in master plan.

## 5. Source tree and important entry points

### Backend
- Solution: backend/REALMS-OF-AETHER.sln
- API routes/composition: backend/Realms.Api/Program.cs
- Domain rules: backend/Realms.Core/
- Persistence/services: backend/Realms.Infrastructure/
- Tests: backend/Realms.Tests/
- DI registration: backend/Realms.Infrastructure/DependencyInjection.cs
- Important services:
  - Authentication/AccountAuthenticationService.cs
  - Characters/CharacterService.cs
  - Economy/CastleEconomyService.cs
  - Research/AcademyResearchService.cs
  - Military/TroopTrainingService.cs
  - Military/TroopAllocationService.cs
  - Military/HospitalService.cs
  - Military/BattleSimulator.cs (Core)
  - Military/BattleReportService.cs
  - Military/BattleCasualtyService.cs
  - Military/MarchBattleService.cs
  - Military/ImmortalProgressionService.cs
  - Military/ImmortalSkillUpgradeService.cs
  - Military/ImmortalExperienceService.cs
  - World/WorldMapService.cs
Inspect current source before assuming exact behavior.

### Database migrations
Apply in ascending order to a new disposable/local DB:
- 0001 identity and characters
- 0002 castle and construction
- 0003 troops and training
- 0004 Immortals, dragons, Marches
- 0005 account sessions
- 0006 initial realm
- 0007 production state
- 0008 starting resources
- 0009 Academy research
- 0010 research backfill
- 0011 hospital healing
- 0012 battle reports
- 0013 battle casualty application
- 0014 world map and March travel
- 0015 monster loot rewards
- 0016 local world regions
- 0017 March gathering
- 0018 starter Immortals and March I formation
- 0019 troop tiers T4–T10
- 0020 Immortal role skills and progression state
- 0021 audited/idempotent Immortal skill upgrade history
- 0022 exact-once Immortal battle experience ledger
- 0023 admin RBAC, append-only audit log and realm chat
- 0024 item catalog, per-character inventory and item transaction ledger
- 0025 troop inventory transaction ledger for admin grants
- 0026 realm-scoped timed chat mutes
- 0027 idempotent admin Dragon grant ledger
- 0028 idempotent admin Immortal grant ledger
- 0029 admin-managed event definitions and scheduling

CI applies these to disposable PostgreSQL 17 only. They have NOT been applied to production. Never rerun on an already migrated database. Never edit an applied migration; add a new numbered migration.

### Local Windows playtest helpers
- `docker-compose.playtest.yml` starts an isolated PostgreSQL 17 database on localhost and applies `database/migrations/*.sql` on first initialization of its named volume.
- `scripts/Start-Local-Playtest.ps1` starts the database and runs the API on `http://localhost:5000` using the local development connection string. Requires Docker Desktop and .NET 10 SDK.
- `scripts/Build-Windows-Playtest.ps1` finds a Unity Editor installation (or accepts `-UnityEditorPath`), invokes `RealmsOfAether.Editor.WorldMapPrototypeSceneBuilder.BuildWindowsPlaytest`, and expects `unity-client/Builds/Windows/REALMS_OF_AETHER_3D.exe`.
- Unity baseline is 6000.0.0f1; Windows Build Support and an activated Editor license are required. The scripts are committed but have not yet been executed/validated here. Do not claim a playable Windows build exists until the script succeeds and the game is tested.
- Detailed steps: `docs/PLAYTEST_GUIDE.md` and `scripts/README.md`.


### Admin console and chat
- API-hosted development console: `/admin/`; source page: `admin-web/index.html`.
- RBAC roles: owner, administrator, moderator, support, event_manager. Initial owner bootstrap uses `ADMIN_BOOTSTRAP_EMAIL` and `ADMIN_BOOTSTRAP_PASSWORD`; no secrets are committed and no production owner is provisioned.
- Implemented: admin identity, audit read, player search by email/nickname (owner/admin/support), account lock/unlock (owner/admin, reason required, active sessions revoked, self-lock and owner-lock prevented), resource grants, item catalog/custom item definitions/item grants, troop grants, Castle level editing, world chat, `/help`, role-gated `/announce`, `/mute` and `/unmute`.
- Implemented resource grants (five resource types), seeded/custom item catalog, item inventory grants, troop grants, Castle level override, Immortal/Dragon grants and level/star/XP editing, owner-only audited role management, manual realm lifecycle and event scheduling. Event management allows event_manager, owner and administrator; grants/progression/realm changes require owner/administrator.
- Item effects/consumption are not wired into gameplay. Remaining admin gaps include realm capacity/merge/migration, realm capacity/merge/migration, event workers/rewards/participation, online/revenue/retention analytics, advanced moderation and alliance chat.
- Latest backend CI run: 47673387294, commit 9fb3558001b3ed4b98d86d14bb27d5216edc058d, success: migrations 0001–0031, schema smoke checks, .NET Release build and all 63 tests. A separate CI step validates admin UI JavaScript syntax and verifies the API-hosted copy matches `admin-web/index.html`. This does not compile Unity or verify the web UI in a real browser.


### Admin inventory and progression tools
- Migrations 0024 and 0025 add item definitions/inventory/ledger and troop grant ledger.
- AdminService supports owner/admin resource grants, item catalog/custom item definitions/item grants, troop catalog/grants and Castle level override. Admin grants require a reason and idempotency key; each is transactional and audited.
- Troop grants affect reserve inventory only; no March or garrison allocation is changed. The admin-only allocation editor can read healthy/wounded/allocated/free inventory, discover valid March/garrison targets, and set or clear allocations for an idle unlocked March or garrison. It checks aggregate healthy availability under a character lock and writes an idempotency ledger plus audit event.
- Item consumption and actual gameplay effects are not implemented. Event schedules do not yet run game activities or distribute rewards. Analytics do not include online presence or revenue. Realm controls operate on logical realm records only; cloud capacity provisioning, realm merging/migration and transfer of existing characters are not implemented.
- Migration 0030 adds idempotent audited admin troop allocation changes and reusable reward bundles. Migration 0031 adds persistent global maintenance mode; the API gate returns 503 for player endpoints while preserving admin login and management routes. Bundles support resource, item and troop entries; granting applies all changes atomically through the existing wallet/item/troop ledgers and enforces item stack caps. Immortal/Dragon rewards are still handled by their separate grant endpoints.
- The admin console source and API-hosted copy must be kept synchronized. `scripts/Validate-AdminUi.mjs` checks exact file synchronization, required admin controls and inline JavaScript syntax; GitHub Actions runs it on relevant pushes and pull requests.

### Chat moderation
- Migration 0026 creates realm-scoped timed mutes.
- `/mute <accountId> <minutes> <reason>` and `/unmute <accountId>` are restricted to owner/administrator/moderator, protect owner/administrator accounts, and write audit events. Mutes are realm-scoped, expire automatically and are enforced on every chat send.

### Owner-only role management and collectible grants
- Owner can assign/revoke owner, administrator, moderator, support and event_manager roles through `/admin/`; each change is audited; the final owner and the acting owner's own owner role are protected from revocation.
- Admins can grant Immortals and Dragons from their catalogs with reason, idempotency key and dedicated grant ledgers; level/star/XP progression edits are also audited.
- Migrations 0027 and 0028 add Dragon and Immortal grant ledgers. Migration 0029 adds event scheduling; migration 0030 adds audited troop allocation changes and reward bundles. Latest backend CI run 47673387294 validates migrations 0001–0031 and all 63 tests.

### Realm lifecycle administration
- Admin console can list realms with active character counts, create new realms in `planned` state, and change status among `planned`, `open`, `maintenance`, and `closed`.
- Status changes are audited and serialized. The last open realm cannot be taken offline; populated realms cannot be closed; closed realms cannot be reopened through this endpoint.
- `maintenance` currently blocks new character creation because only `open` realms are selectable; existing sessions are not suspended. Realm merge/migration and capacity management are not implemented.

### Operational analytics
- Owner/administrator can query total and active accounts, active characters, open realms, world chat messages in the last 24 hours and admin audit actions in the last 24 hours.
- No online-presence heartbeat, revenue, shop conversion or retention metrics exist yet; do not label active accounts as online players.

### Event scheduling administration
- Migration 0029 creates `game_events` with unique slugs, event types, schedule windows, status transitions and creator/updater attribution.
- Owner/administrator/event_manager can create draft events, list events, schedule them, activate only after their start time, and end/cancel them. All changes are audited.
- Automated activation, participation tracking, reward delivery and event analytics are not implemented; do not describe the event system as live automation.

### Unity
- Project: unity-client/
- ProjectVersion.txt: Unity 6000.0.0f1
- Editor builders: unity-client/Assets/Editor/
- Castle scripts: unity-client/Assets/Scripts/Castle/
- World scripts: unity-client/Assets/Scripts/World/
- Account/session scripts: unity-client/Assets/Scripts/Account/ (AccountApiClient, GameSession, CastleApiClient, AccountPrototypeHud)
Unity scripts are committed, including AccountApiClient, in-memory GameSession, authenticated world-map client configuration, server-rendered hex map, Immortal HUD, active March restoration, concrete JsonUtility array DTO wrappers, and generated-scene lifecycle wiring. Editor import, scene generation, API runtime connection and Windows build have not been verified.

### CI and local development
- Workflow: .github/workflows/backend-ci.yml
- Local PostgreSQL Compose: deployment/docker-compose.dev.yml
- Compose credentials are development-only; never reuse in production.
- Latest verified backend CI success: run 47666709939, commit 7f2adf62e5180f6573651514623747b347f3c852. It applied migrations 0001–0024 to disposable PostgreSQL 17, passed schema smoke checks and Release build, and all 50 tests passed:
  https://github.com/FakeSayt/REALMS-OF-AETHER-3D/actions/runs/47659405887
  This workflow validates backend/database paths only; it does not compile Unity. The latest Unity scripts/build-helper commits have not been compiled or run in Unity Editor.

Earlier baseline CI run 47598387349, commit caed7dc2, also passed:
  https://github.com/FakeSayt/REALMS-OF-AETHER-3D/actions/runs/47598387349
Always check for a newer run.

### Administration and chat additions
- Latest admin/chat CI: run 47662223376, commit 540495fba00db67529ea171c761259d70318a1e6, completed successfully. PostgreSQL migrations, Release build and test steps all passed after adding the audited owner-bootstrap grant. Unity remains uncompiled/unverified.

- Admin/chat backend CI: run 47662115376, commit e1682bc905e4e04d26c24f60d01ad817625f04d9, completed successfully. It applied migrations through 0023 and passed .NET Release build and test steps. This verifies backend/admin/chat API source at that commit, not Unity compilation or production deployment.

- Migration 0023: `database/migrations/0023_admin_rbac_and_chat.sql` adds RBAC role assignments, admin audit log and realm chat messages.
- Migration 0024: `database/migrations/0024_item_inventory_and_ledger.sql` adds the item catalog, 10 seeded items, per-character inventory, initialization trigger and item transaction ledger.
- Migration 0025: `database/migrations/0025_troop_inventory_ledger.sql` adds an idempotent troop grant ledger.
- Migration 0026: `database/migrations/0026_realm_chat_moderation.sql` adds realm-scoped timed chat mutes.
- Migration 0027: `database/migrations/0027_admin_dragon_grants.sql` adds idempotent Dragon grant records.
- Migration 0028: `database/migrations/0028_admin_immortal_grants.sql` adds idempotent Immortal grant records and ownership linkage.
- Migration 0029: `database/migrations/0029_admin_game_events.sql` adds admin event definitions and scheduling lifecycle.
- Migration 0030: `database/migrations/0030_admin_troop_allocations_and_reward_bundles.sql` adds audited allocation-change history, reward bundle definitions/entries and exact-once grant records.
- Admin services: `backend/Realms.Infrastructure/Administration/`; chat service: `backend/Realms.Infrastructure/Chat/ChatService.cs`.
- API admin endpoints: `GET /api/v1/admin/me`, `GET /api/v1/admin/audit`.
- API chat endpoints: `GET/POST /api/v1/characters/{characterId}/chat`.
- Admin UI: `http://localhost:5000/admin/` when API static hosting is enabled.
- Bootstrap a local owner by setting `ADMIN_BOOTSTRAP_EMAIL` and `ADMIN_BOOTSTRAP_PASSWORD` (16+ chars) before API startup. No default credentials exist. The email is created if absent; an existing account's password is not overwritten.
- Commands currently supported: `/help`, `/announce <message>`. Announce is restricted to owner/administrator/event_manager and writes an audit entry.
- World chat is implemented; alliance/private channels and real-time transport are not.
## 6. Local recovery commands

Requirements: Git, Unity Hub + Unity 6, .NET 10 SDK, Docker Desktop/Engine with Compose, PostgreSQL client (psql).

Clone:
~~~bash
git clone https://github.com/FakeSayt/REALMS-OF-AETHER-3D.git
cd REALMS-OF-AETHER-3D
git status
git log -5 --oneline
~~~

Start local PostgreSQL:
~~~bash
docker compose -f deployment/docker-compose.dev.yml up -d
~~~

Set local-only connection string (Bash):
~~~bash
export REALMS_DATABASE='Host=localhost;Port=5432;Database=realms;Username=realms_dev;Password=realms_dev_only'
~~~

Set local-only connection string (PowerShell):
~~~powershell
$env:REALMS_DATABASE = "Host=localhost;Port=5432;Database=realms;Username=realms_dev;Password=realms_dev_only"
~~~

Apply migrations only to a brand-new empty local database:
~~~bash
for file in database/migrations/*.sql; do
  echo "Applying $file"
  psql "$REALMS_DATABASE" -v ON_ERROR_STOP=1 -f "$file" || exit 1
done
psql "$REALMS_DATABASE" -v ON_ERROR_STOP=1 -f database/tests/0001_character_initialization_smoke.sql
~~~

Build and test:
~~~bash
dotnet restore backend/REALMS-OF-AETHER.sln
dotnet build backend/REALMS-OF-AETHER.sln --no-restore --configuration Release
dotnet test backend/REALMS-OF-AETHER.sln --no-build --configuration Release
~~~

Run API:
~~~bash
dotnet run --project backend/Realms.Api/Realms.Api.csproj
~~~

Open Unity:
- Unity Hub -> Add project from disk -> select unity-client/.
- Open using Unity 6000.0.0f1 or compatible Unity 6 after reviewing upgrade changes.
- Generate scenes using menu commands documented in unity-client/README.md.
- Inspect Console and fix compile/import errors before play mode.
- Do not commit generated assets until inspected and intentionally saved.

## 7. Exact next task
Start with Priority 0 in MASTER_GAME_PLAN.md:
1. Check latest CI and main commit.
2. Priority 0: run `scripts/Build-Windows-Playtest.ps1` on a Windows machine with activated Unity 6.0.0f1 and Windows Build Support. Resolve compiler/import/build failures, then test login, castle, Immortals, map, March, PvE, gathering and return against the local API started by `scripts/Start-Local-Playtest.ps1`.
3. If Unity validation passes, test the Windows player on a clean Windows machine. Do not claim a playable build until this is complete.
3. PostgreSQL integration tests now cover March dispatch/arrival/gather/retry/return, wallet/ledger exact-once behavior, ownership rejection, idempotency-key mismatch, PvE monster report persistence, casualty application marker and reward exact-once retry. Add the next suite for concurrent duplicate claims, failure injection/atomicity and deleted-character access.
4. Verify deleted-character and realm ownership checks on every command.
5. Fix discovered issues before expanding feature scope.
6. Then finish Unity login/API/castle/world-map flow as Priority 1. AccountApiClient and GameSession now exist; wire them into the generated scene/HUD and validate in Unity Editor.

## 8. Recovery prompt for a new assistant
Copy/paste this after starting a fresh conversation:

"Continue development of REALMS OF AETHER 3D in https://github.com/FakeSayt/REALMS-OF-AETHER-3D. Do not rely on previous chat memory. First read README.md, docs/MASTER_GAME_PLAN.md, docs/PROJECT_STATUS.md, docs/ARCHITECTURE.md, docs/RECOVERY_RUNBOOK.md, backend/README.md, database/README.md and unity-client/README.md. Inspect the latest main commit and GitHub Actions before editing. Treat MASTER_GAME_PLAN.md as canonical product plan and RECOVERY_RUNBOOK.md as recovery procedure. Start with Priority 0 correctness and PostgreSQL integration tests, then proceed in documented order. Work directly in GitHub with small commits, tests and documentation updates. Do not ask me to repeat confirmed decisions. Do not claim Unity scenes/builds or production deployment are tested unless you actually verify them. At the end of each work session update docs/PROJECT_STATUS.md and keep the master plan and recovery runbook current."

## 9. Backups and disaster-recovery policy
GitHub is the canonical source repository, but one remote is not a complete backup.

Recommended owner-operated backups:
1. Mirror Git repository to a second independent private remote or offline drive.
2. Create a GitHub Release or signed/tagged milestone after each stable milestone.
3. Export/download repository archive periodically.
4. Before any non-disposable DB migration, back up database and verify restore.
5. For a live DB, configure encrypted automated daily backups and point-in-time recovery if supported. Choose retention (example: 7 daily, 4 weekly, 12 monthly) after hosting/budget decisions.
6. Keep secrets in password manager/cloud secret manager, never in Git. Store recovery codes separately.
7. Keep Unity-generated source assets, licensed art/audio, fonts and original files in version control or a separate versioned asset backup; record licenses.
8. Record cloud provider, DNS, domain registrar, app store, payment account and admin-access recovery outside this repository in a secure password manager. Never put passwords, API keys, private keys or recovery codes here.
9. Test restore, not just backup: restore repo clone, database backup and Unity project before launch and periodically.

No production data or credentials are recorded in this repository. No production DB or deployed service is known to exist at last verification.

## 10. Runbook maintenance rules
- After meaningful milestones, update exact latest commit SHA, CI run URL/status, migration range and actual tested state.
- Keep the immediate next task concrete and ordered.
- Record new owner decisions as CONFIRMED, proposals as PROPOSED and unresolved questions as OPEN.
- Never store passwords, tokens, private keys, production connection strings, payment transaction details or player personal data.
- If only part of a system is implemented, state what exists and what remains.
