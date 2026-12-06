# REALMS OF AETHER 3D — RECOVERY RUNBOOK
Version: 1.1
Last verified: 2026-12-07

> PURPOSE: Recover the project if ChatGPT memory, conversation history or the previous development session is lost. This document must work without prior chat context.

## 1. Repository identity
- GitHub repository: https://github.com/FakeSayt/REALMS-OF-AETHER-3D
- Slug: FakeSayt/REALMS-OF-AETHER-3D
- Default branch: main
- Engine: Unity 6 baseline 6000.0.0f1
- Backend: .NET 10 / ASP.NET Core
- Database: PostgreSQL 15+ (CI uses PostgreSQL 17)
- First platform: Windows 10/11 PC

## 2. First actions after a reset
1. Inspect the latest commit on main and the current repository tree.
2. Read README.md, docs/MASTER_GAME_PLAN.md, docs/PROJECT_STATUS.md, docs/ARCHITECTURE.md, backend/README.md, database/README.md, unity-client/README.md and this runbook.
3. Check latest GitHub Actions runs, commit SHA, run ID and conclusion.
4. Compare actual source and CI evidence with PROJECT_STATUS before coding; correct stale documentation.
5. Fetch current source and blob SHA before every GitHub file update. Never edit an applied SQL migration; add a new numbered migration.
6. Continue from Priority 0 in docs/PROJECT_STATUS.md. Do not skip Unity validation to add feature breadth.

## 3. Product definition and owner decisions
Persistent online fantasy kingdom strategy with castle development, resources, research, troops, five-Immortal Marches (3 front + 2 back), one dragon, persistent hex world, server-authoritative PvE/PvP, alliances, territory wars, sieges, seasons, player website/shop and admin website.
- Unity 6; Windows PC first.
- Semi-realistic stylized fantasy with subtle anime influence.
- Hybrid PvE/PvP; automated server-authoritative battles.
- Exactly five Immortals per March: three front, two back; one dragon and troops.
- Target five March slots, progression unlocks.
- Castle/building cap 50; three construction queues; one parallel research queue.
- Online/offline production; Warehouse caps offline production.
- Slow progression; fair F2P. Purchases mainly convenience/cosmetics, no exclusive paid combat power.
- Twenty fixed buildings; see docs/MASTER_GAME_PLAN.md.
- Email/password initial auth; Google/Steam planned later.
- Maximum three active characters per account per realm.
- PayPal.Me manual verification only; no PayPal API configured.
- Make all game content original; do not copy proprietary art, names, UI, code or assets.

## 4. Important source entry points

### Backend
- Solution: backend/REALMS-OF-AETHER.sln
- API composition: backend/Realms.Api/Program.cs
- Domain: backend/Realms.Core/
- Persistence/services: backend/Realms.Infrastructure/
- Tests: backend/Realms.Tests/
- DI: backend/Realms.Infrastructure/DependencyInjection.cs
- Inspect current source before assuming exact behavior.

### Database
- Migrations currently committed: 0001–0031.
- CI applies them to disposable PostgreSQL 17 only; no production DB is migrated.
- Apply migrations in lexical order to a fresh local database. Never rerun the initial bootstrap against an existing database unless the script explicitly tracks applied migrations.

### Unity client
- Project: unity-client/
- Current baseline: Unity 6000.0.0f1.
- Built-in module dependencies are declared in unity-client/Packages/manifest.json: IMGUI, UnityWebRequest, JSONSerialize and Physics. Let Package Manager resolve the manifest; do not duplicate them as external packages.
- Core source areas: Assets/Scripts/Account, Assets/Scripts/Castle, Assets/Scripts/World and Assets/Editor.
- Scene generator: WorldMapPrototypeSceneBuilder; build entry point: BuildWindowsPlaytest.
- The owner has confirmed the Unity Editor opens the project and begins loading it locally. This is not yet confirmation of zero Console errors, successful scene generation, API connectivity or gameplay.
- After every Unity source change, inspect Console compilation results; then generate/open the prototype scene and validate the connected loop.
- Windows Build Support (matching installed Editor, IL2CPP preferred for release) and a valid Unity Editor license are required for a Windows build.
- Expected output: unity-client/Builds/Windows/REALMS_OF_AETHER_3D.exe.
- No verified Windows EXE is currently recorded. Never claim one exists until the build output is verified and launched.

### Local playtest helpers
- docker-compose.playtest.yml: isolated PostgreSQL 17 on localhost:5433.
- scripts/Start-Local-Playtest.ps1: starts local database and .NET API on http://localhost:5000; requires Docker Desktop and .NET 10 SDK.
- scripts/Build-Windows-Playtest.ps1: generates the prototype scene and invokes Unity BuildPipeline.
- Detailed steps and known limitations: docs/PLAYTEST_GUIDE.md.

### Admin and chat
- Development admin console: API-hosted /admin/, source admin-web/index.html.
- Bootstrap a local owner using ADMIN_BOOTSTRAP_EMAIL and ADMIN_BOOTSTRAP_PASSWORD. Never commit or disclose the password.
- Roles include owner, administrator, moderator, support and event_manager.
- World chat supports /help, /announce, /mute and /unmute with role checks. Alliance/private chat and real-time push are not complete.
- Admin tools remain a development prototype, not a production operations portal.

## 5. Latest verified backend CI
- Run: 47673387294
- Commit: 9fb3558001b3ed4b98d86d14bb27d5216edc058d
- Result: success; migrations 0001–0031, PostgreSQL schema checks, .NET Release build and 63 tests passed.
- This workflow does not compile Unity, launch the Unity client or verify gameplay.

## 6. Strict next priorities
1. Unity import/compile validation; fix all Console errors; generate and inspect the world-map scene.
2. Build Windows x86_64 EXE and launch it against the local API on a clean Windows environment.
3. Backend background workers: queue completions, offline settlement, March travel/return, respawns and notifications.
4. Military: Immortal level-up/skills, equipment, battle replay, garrison and reinforcements.
5. PvE: bosses, dungeons, raids, resource regeneration and world generation.
6. Social/endgame: alliances, diplomacy, territory, wars, capital sieges and seasons.
7. Player portal/shop, payments and complete admin operations.
8. Staging/production, secrets, monitoring, backups, load/security/legal review, alpha/beta.

## 7. Security and honesty rules
- Never commit secrets, credentials, private keys, production connection strings, bearer tokens or player personal data.
- Never claim production deployment, clean Unity compilation, runtime behavior, end-to-end gameplay or a Windows build without direct evidence.
- Keep README.md, docs/PROJECT_STATUS.md, docs/MASTER_GAME_PLAN.md and this runbook synchronized when verified milestones or owner decisions change.
