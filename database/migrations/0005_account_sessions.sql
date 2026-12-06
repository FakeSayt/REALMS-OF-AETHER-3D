-- 0005: Revocable bearer sessions. Raw access tokens are never stored.
-- PostgreSQL 15+

BEGIN;

CREATE TABLE account_sessions (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id UUID NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    token_hash BYTEA NOT NULL UNIQUE CHECK (octet_length(token_hash) = 32),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    expires_at TIMESTAMPTZ NOT NULL,
    last_seen_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    revoked_at TIMESTAMPTZ NULL,
    CHECK (expires_at > created_at)
);

CREATE INDEX ix_account_sessions_account_active
    ON account_sessions (account_id, expires_at)
    WHERE revoked_at IS NULL;

CREATE INDEX ix_account_sessions_expiry
    ON account_sessions (expires_at);

COMMIT;
