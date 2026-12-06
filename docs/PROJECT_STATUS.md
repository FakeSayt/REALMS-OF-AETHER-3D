# REALMS OF AETHER 3D — Project Status

Last updated: 2026-12-06

## Milestone 0 — Repository foundation

- [x] Confirm repository and default branch
- [x] Initialize project README
- [x] Add architecture and development conventions
- [x] Add .NET 10 backend solution structure
- [x] Add initial ASP.NET Core health endpoint
- [x] Add core resource value objects and unit test cases
- [x] Add first PostgreSQL migrations for accounts, characters, resources, castle buildings, construction queues, troop training, Immortals, dragons, and Marches
- [x] Add building upgrade and troop training quote calculators with test cases
- [x] Add March formation validator and test cases
- [x] Add Unity 6 project skeleton, camera controller, HUD, and castle scene generator
- [ ] Open the Unity project and generate/save the prototype scene
- [ ] Run .NET restore/build/test in a real development environment
- [ ] Execute migrations against a disposable PostgreSQL database
- [ ] Add PostgreSQL connection and persistence layer
- [ ] Add CI pipeline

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
- .NET 10 solution with API, Core, and Tests projects
- ASP.NET Core root and health endpoints
- Immutable resource wallet and resource cost domain models
- Building upgrade quote calculator
- Troop training quote calculator
- March formation model and validator
- Unit test cases for wallet, building upgrades, troop training, and formation ownership/uniqueness
- PostgreSQL migration for accounts, realms, external identities, character slots, resource balances, and resource ledger
- PostgreSQL migration for 20 fixed castle buildings, three construction queue slots, upgrade history, and Warehouse offline storage caps
- PostgreSQL migration for troop definitions (T1–T3 seeds), troop inventories, training queue, and troop allocation ledger
- PostgreSQL migration for Immortal/dragon ownership, five March records, five Immortal slots per March, and garrisons
- Unity 6 project skeleton, prototype camera and HUD scripts, and an editor menu command that generates a greybox castle scene

Not yet verified:
- No build, package restore, or test run has been executed in this environment.
- SQL migrations have been committed but not executed against PostgreSQL.
- The Unity scene generator has not been run in the Unity editor; generated scene/material assets are not yet committed.
- No live database, authenticated game session, website, or deployed server exists yet.
- Troop allocation aggregate limits are documented for transactional enforcement but are not yet implemented in an application service.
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
