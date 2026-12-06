# Database migrations

Target: PostgreSQL 15 or newer.

Apply SQL migrations in ascending numeric order to a new development database. Each migration is transactional and should be applied once.

Current migrations:

1. 0001_identity_and_characters.sql — accounts, realms, external identities, character slots, resources, and resource ledger.
2. 0002_castle_and_construction.sql — 20 fixed building slots, character building levels, three construction queues, upgrade history, and Warehouse-based offline production caps.

These migrations have been committed but have not yet been executed against a PostgreSQL instance. Back up the database before applying migrations to any non-disposable environment. Never edit an applied migration; add a new numbered migration for changes.
