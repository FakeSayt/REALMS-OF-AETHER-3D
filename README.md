# REALMS OF AETHER 3D

A persistent fantasy kingdom strategy game built with Unity 6 and a server-authoritative C# backend.

## Product goals

- Windows 10/11 PC first; Unity 6 client (baseline 6000.0.0f1).
- ASP.NET Core 10 backend and PostgreSQL persistence.
- Persistent realms, castles, alliances, PvE/PvP, world map and Marches.
- Five-Immortal formations (3 front row + 2 back row), one dragon and troops.
- Fair free-to-play model; purchases are intended mainly for convenience and cosmetics.

## Project documentation — source of truth

- [Master Game Plan](docs/MASTER_GAME_PLAN.md) — canonical vision, confirmed decisions, systems and roadmap.
- [Project Status](docs/PROJECT_STATUS.md) — implementation inventory, verified CI and next priorities.
- [Recovery Runbook](docs/RECOVERY_RUNBOOK.md) — restore context, build/test and resume work.
- [Technical Architecture](docs/ARCHITECTURE.md) — trust boundaries and system architecture.
- [Backend Guide](backend/README.md) — local database, migrations, API and backend development.
- [Database Migrations](database/README.md) — migration order and database notes.
- [Unity Client Guide](unity-client/README.md) — Unity editor setup and current prototype.
- [Local Playtest Guide](docs/PLAYTEST_GUIDE.md) — local API, Unity scene and Windows build procedure.

If conversation history is lost, start with the Master Game Plan and Recovery Runbook. The repository is the source of truth.

## Current development status (2026-12-07)

- Backend: migrations 0001–0031. Latest recorded backend CI run [47673387294](https://github.com/FakeSayt/REALMS-OF-AETHER-3D/actions/runs/47673387294) passed PostgreSQL migration/schema checks, .NET Release build and all 63 tests at commit `9fb3558001b3ed4b98d86d14bb27d5216edc058d`.
- Unity: the project includes account, castle, Immortal, world-map, March and development-HUD source, plus an editor scene generator and Windows build script. The owner has now confirmed that Unity 6000.0.0f1 opens the project and starts loading it locally. This is a useful first confirmation, but it does not yet establish a clean Console, successful scene generation, working API/gameplay or a Windows EXE.
- Unity built-in module dependencies are declared in `unity-client/Packages/manifest.json`: IMGUI, UnityWebRequest, JSONSerialize and Physics.
- Windows build: no verified executable/artifact is recorded yet. A manual GitHub Actions workflow requires a licensed self-hosted Windows runner labelled `unity6`; no runner/build success is currently confirmed.
- Operations: admin console and world chat are development prototypes. No production database, public game server, player portal, production admin website or live payment integration is deployed.

**Important:** Backend CI success is not Unity validation. Opening the Unity Editor is not proof that all scripts compile or that the game is playable. Do not describe the game as ready until a Windows build and the end-to-end playtest checklist have passed.

## Next development priorities

1. Finish Unity import/compile validation and generate/open the world-map prototype scene.
2. Build and test a Windows x86_64 executable.
3. Implement reliable backend workers for construction/research/training/healing completion, offline settlement, March arrival/return, respawns and notifications.
4. Finish Immortal progression/skills, equipment, battle reports/replay, garrisons and reinforcements.
5. Expand PvE content: bosses, dungeons, raids, regeneration and scalable world generation.
6. Implement alliances, territory, diplomacy, wars, capital sieges and seasons.
7. Complete player portal/store, payment workflow and full admin operations.
8. Prepare staging/production infrastructure, security, monitoring, backups and alpha/beta testing.

## Payment notice

The planned PayPal.Me flow is manual. Administrators must independently verify payments; no PayPal API or automatic payment verification is configured. Do not treat this repository as proof of account ownership or payment receipt.

## Security

Never commit credentials, private keys, payment secrets, production connection strings, bearer tokens or player personal data.
