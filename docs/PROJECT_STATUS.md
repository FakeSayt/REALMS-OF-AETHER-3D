# REALMS OF AETHER 3D — Project Status

Last updated: 2026-12-06

## Milestone 0 — Repository foundation

- [x] Confirm repository and default branch
- [x] Initialize project README
- [x] Add architecture and development conventions
- [x] Add .NET 10 backend solution structure
- [x] Add initial ASP.NET Core health endpoint
- [x] Add core resource value objects and unit test cases
- [x] Add PostgreSQL migrations 0001–0010 for accounts, characters, resources, castle, troop training, Immortals, dragons, Marches, bearer sessions, and production
- [x] Add building upgrade and troop training quote calculators with test cases
- [x] Add transactional troop training service with resource debits, one active queue, barracks unlock checks, research speed bonuses, completion history, and idempotency
- [x] Add authenticated troop training state/start API routes
- [x] Add March formation validator and test cases
- [x] Add Unity 6 project skeleton, camera controller, HUD, and castle scene generator
- [x] Add Npgsql infrastructure project and email/password account authentication endpoints
- [x] Add local PostgreSQL Docker Compose configuration
- [x] Add account logout/session revocation, login rate limiting, and database readiness probe
- [x] Add realm discovery and account-owned character create/list/select endpoints
- [x] Add backend GitHub Actions build/test workflow
- [x] Pass GitHub Actions .NET 10 restore, Release build, and automated tests
- [x] Pass CI again after adding realm and character endpoints
- [x] Pass CI after adding economy production calculations, castle API, and construction service
- [x] Execute all PostgreSQL migrations 0001–0008 against a disposable PostgreSQL 17 service in GitHub Actions
- [x] Execute migrations 0001–0009 against PostgreSQL 17 in GitHub Actions
- [x] Verify migrations 0001–0010 and character initialization smoke tests in GitHub Actions
- [ ] Verify troop training service/API build and tests in GitHub Actions
- [ ] Open the Unity project and generate/save the prototype scene

## Confirmed game decisions

- Engine: Unity 6
- Initial platform: Windows 10/11 PC
- Genre: persistent fantasy kingdom strategy with PvE and PvP
- Visual direction: semi-realistic stylized fantasy with subtle anime influence
- Combat: server-authoritative automated simulation with 3D client replay
- March formation: 5 Immortals (3 front, 2 back), one dragon, and troops
- Target default: 5 Marches, with unlock progression to be balanced
- Castle/building maximum level: 50
- Construction queues: 3
- Research: one parallel research queue
- Offline production: capped by Warehouse level
- Economy: slow progression; fair free-to-play, purchases primarily convenience and cosmetics
- Characters: maximum 3 per account per realm; independent character economies
- Login: email/password, Google, and Steam
- Shop: website for registered players; PayPal.Me payments manually verified by an administrator; no PayPal API integration configured

## Major systems

1. Accounts, authentication, realms, and characters
2. Castle, buildings, economy, and research
3. Barracks, troop training, garrisons, and hospital
4. Immortals, dragons, equipment, and March formations
5. Battle simulation, reports, and replay events
6. World map, monsters, bosses, PvE, and PvP
7. Alliances, diplomacy, kingdoms, provinces, wars, and sieges
8. Seasons, rankings, and world events
9. Player website and manual-payment shop
10. Administrator panel, roles, audit history, and operations

## Implementation status

Committed to the repository:
- Project README and development rules
- Technical architecture and first-playable vertical-slice plan
- .NET 10 solution with API, Core, Infrastructure, and Tests projects
- ASP.NET Core root and health endpoints
- PostgreSQL Npgsql data source registration
- Email/password registration and login endpoints
- Logout endpoint with per-session revocation
- Per-IP rate limiting on authentication endpoints
- Database readiness probe separate from process liveness
- ASP.NET Core Identity password hashing
- Random bearer sessions with only SHA-256 token hashes stored in PostgreSQL
- Authenticated account identity endpoint
- Public open-realm discovery endpoint
- Authenticated character list, creation, and selection endpoints
- Database-enforced limit of three active characters per account per realm
- PostgreSQL migrations 0001–0010, including production cursors, starting resources, four Academy research branches, research queues/history, and backfill for existing characters
- Local PostgreSQL 17 Docker Compose service and backend setup instructions
- Immutable resource wallet and resource cost domain models
- Warehouse-capped offline production calculator with fractional carry and automated tests
- Server-authoritative castle state endpoint with production accrual and due-construction completion
- Transactional building upgrades using three construction slots, server-calculated costs/durations, resource ledger entries, and idempotency keys
- Initial character resource grant recorded in the resource transaction ledger
- Authenticated castle API routes for reading resources/buildings/queues and starting upgrades
- Academy research calculator and unit tests
- Twenty research technologies across economy, military, defense, and dragon branches
- Transactional Academy research service with one parallel queue, prerequisite checks, server-side costs/durations, resource ledger entries, completion history, and idempotent commands
- Transactional troop training service with one active queue, barracks tier checks, research speed bonuses, server-side resource costs, automatic completion into troop inventory, history, and idempotency
- Authenticated API routes for viewing troop inventories/training queue and starting troop training
- Authenticated API routes for viewing research progress and starting research
- Building upgrade and troop training quote calculators
- March formation model and validator
- Unit test cases for wallet, building upgrades, troop training, and formation ownership/uniqueness
- Unity 6 project skeleton, prototype camera and HUD scripts, and an editor menu command that generates a greybox castle scene

Not yet verified:
- GitHub Actions successfully completed .NET restore, Release build, and all current automated tests for the authentication milestone. Character and realm API additions also passed GitHub Actions restore, Release build, and automated tests.
- SQL migrations 0001–0009 have passed the PostgreSQL 17 GitHub Actions migration job; migration 0010 is currently being verified.
- The Unity scene generator has not been run in the Unity editor; generated scene/material assets are not yet committed.
- No production database has been provisioned. The database is created only as a disposable CI service; authenticated API routes have not yet been exercised end-to-end against it.
- No production game server or deployed website exists yet.
- Google/Steam login, email verification, and password reset are not implemented.
- GitHub Actions run 47589350792 completed successfully: migrations 0001–0008 executed on PostgreSQL 17, .NET restore and Release build passed, and all automated tests passed. Academy migration 0009 also passed its CI run. New Academy API service and migration 0010 verification are pending.
- Troop allocation aggregate limits are not yet enforced in an application service.
- Troop training service and API are committed; the latest .NET build/test run is still pending. The database migrations and expanded character initialization smoke test have passed in the current run.
- March formation validation exists in Core, but no authenticated API command or database transaction currently invokes it.

The remaining game systems above are design requirements, not completed features. A system is only complete after source, tests, and integration are present and verified.

## Development rules

- The server is authoritative for currency, inventory, troop allocation, progression, battles, rewards, and payment delivery.
- Never trust client-provided prices, stats, ownership, or reward quantities.
- All administrative grants and sensitive operations must be permission-checked and audited.
- Payment screenshots are not proof of receipt. Admins must independently verify the transaction in PayPal before approval.
- Payment approval and item delivery must be transactional and idempotent.
- Never commit secrets, credentials, private keys, production connection strings, or player personal data.
- Prefer small, reviewable commits and automated tests for game rules.
