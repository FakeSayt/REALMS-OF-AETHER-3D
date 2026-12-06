# REALMS OF AETHER 3D

A fantasy kingdom strategy game built with Unity 6 and a server-authoritative C# backend.

## Project goals

- Windows PC first (Windows 10/11)
- Unity 6 client
- ASP.NET Core 10 backend and PostgreSQL persistence
- Persistent realms, kingdoms, alliances, PvE and PvP
- Five-Immortal March formations (3 front row + 2 back row), one dragon and troops
- Fair free-to-play model
- Player website and manually verified PayPal.Me shop payments

## Project documentation — read this first

- [Master Game Plan](docs/MASTER_GAME_PLAN.md) — canonical vision, confirmed decisions, all planned systems, implementation inventory, priorities and open decisions.
- [Recovery Runbook](docs/RECOVERY_RUNBOOK.md) — exact instructions to restore context after losing chat/memory, clone/build/test the project and resume development.
- [Project Status](docs/PROJECT_STATUS.md) — concise verified implementation status and next tasks.
- [Technical Architecture](docs/ARCHITECTURE.md) — trust boundaries, services and system architecture.
- [Backend Guide](backend/README.md) — local database, migrations, API and backend development.
- [Database Migrations](database/README.md) — migration order and database notes.
- [Unity Client Guide](unity-client/README.md) — Unity editor setup and prototype instructions.

If conversation history is lost, do not reconstruct the plan from chat. Start with the Master Game Plan and Recovery Runbook. The repository is the source of truth.

## Current development status

Backend source and PostgreSQL migrations 0001–0022 exist. GitHub Actions run [47659405887](https://github.com/FakeSayt/REALMS-OF-AETHER-3D/actions/runs/47659405887) passed migrations 0001–0022, the Release build and all 48 tests against disposable PostgreSQL 17.

Unity scripts, scene generator, local database/API startup helper and Windows x86_64 build helper are committed. Unity Editor import, scene generation, end-to-end API connection and Windows build have not yet been verified; no executable is available yet. See [Local Playtest Guide](docs/PLAYTEST_GUIDE.md) and [scripts README](scripts/README.md). No production database, public game server, player website or admin website is deployed.

## Payment notice

The PayPal.Me address is a public payment destination supplied for the planned manual-payment workflow. Payments are intended to be independently checked by an administrator. No PayPal API integration or automatic payment verification is configured. Do not treat this repository as proof of account ownership or payment receipt.

## Security

Do not commit credentials, private keys, payment secrets, production connection strings, bearer tokens or player personal data.
