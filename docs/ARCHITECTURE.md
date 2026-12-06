# Technical Architecture

## Runtime topology

- Unity 6 Windows client: presentation, input, local animation, map rendering, and battle replay.
- ASP.NET Core 10 API: authentication, commands, game rules, authorization, and read models.
- PostgreSQL: durable accounts, characters, progression, inventories, world state, orders, and audit records.
- Redis (later milestone): cache, rate limiting, distributed coordination, and short-lived presence.
- Background workers (later milestone): building/research completion, offline production settlement, march arrivals, respawns, season transitions, and notifications.
- Player website: account portal and shop.
- Admin website: role-restricted operational tools and audit history.

## Trust boundaries

The Unity client is untrusted. It must never decide or authoritatively submit currency balances or prices, inventory grants and item ownership, troop counts or troop allocations, Immortal/dragon stats or progression, battle outcomes, loot, rankings, payment approval, or order delivery.

Clients submit intent. The API authenticates the account, resolves the active character, validates ownership and game rules, and commits state changes transactionally.

## Initial backend layout

- Realms.Api: HTTP endpoints and application composition.
- Realms.Core: domain types and game rules without infrastructure dependencies.
- Realms.Infrastructure: database, persistence, external integrations, and background processing.
- Realms.Tests: domain and integration tests.

## First playable vertical slice

The first playable milestone should be narrow and end-to-end:
1. Register/login a development account.
2. Create and select a character in a development realm.
3. Load a castle scene in Unity.
4. Read castle level, resources, and building slots from the API.
5. Start a building upgrade through a validated API command.
6. Persist the upgrade and show its server-derived completion time in Unity.

Only after this loop works should additional systems be connected.

## Database rules

- Use UUID identifiers for externally referenced entities.
- Use UTC timestamps.
- Use integer minor units for money; never floating-point currency.
- Use transactions for resource spending and rewards.
- Use unique idempotency keys for retried commands and reward delivery.
- Use explicit constraints and indexes for ownership and active assignments.
- Record admin actions in append-only audit records.

## Manual PayPal.Me shop

The shop stores product prices and order totals server-side. The player is redirected to the configured public PayPal.Me destination and includes the unique order code in the payment note when possible. The player can submit a transaction reference. An administrator independently checks the received payment in their PayPal account.

Approval must atomically:
1. lock and validate the order;
2. ensure it has not already been approved or delivered;
3. record the verified transaction reference uniquely;
4. create an inventory ledger grant;
5. mark the order delivered;
6. append an administrator audit record.

No PayPal API, webhook, or automatic verification is configured in this milestone. Screenshots alone are not sufficient evidence of payment.

## Security

- Store only password hashes produced by a modern password hasher.
- Keep secrets in environment variables or a secret manager.
- Verify Google and Steam identities on the server.
- Enforce authorization in the API, not only in the admin UI.
- Rate-limit authentication and sensitive endpoints.
- Never log passwords, tokens, payment credentials, or full secret values.
