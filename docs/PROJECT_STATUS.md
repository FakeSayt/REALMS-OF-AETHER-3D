# REALMS OF AETHER 3D — Project Status

Last updated: 2026-12-06

## Milestone 0 — Repository foundation

- [x] Confirm repository and default branch
- [x] Initialize project README
- [ ] Add architecture and development conventions
- [ ] Add backend solution and first buildable API
- [ ] Add database migrations
- [ ] Add Unity client project and first playable scene
- [ ] Add automated tests and CI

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

Only repository documentation has been committed so far. The game systems described above are design requirements, not yet implemented or tested code. Do not mark a system complete until its source, tests, and integration are present in this repository.

## Development rules

- The server is authoritative for currency, inventory, troop allocation, progression, battles, rewards, and payment delivery.
- Never trust client-provided prices, stats, ownership, or reward quantities.
- All administrative grants and sensitive operations must be permission-checked and audited.
- Payment screenshots are not proof of receipt. Admins must independently verify the transaction in PayPal before approval.
- Payment approval and item delivery must be transactional and idempotent.
- Never commit secrets, credentials, private keys, production connection strings, or player personal data.
- Prefer small, reviewable commits and automated tests for game rules.
