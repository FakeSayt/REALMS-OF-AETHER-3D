-- 0026: Realm-scoped chat moderation mutes.
BEGIN;

CREATE TABLE realm_chat_mutes (
    realm_id UUID NOT NULL REFERENCES realms(id) ON DELETE CASCADE,
    account_id UUID NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    muted_by UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    reason TEXT NOT NULL CHECK (length(reason) BETWEEN 5 AND 500),
    muted_until TIMESTAMPTZ NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (realm_id, account_id),
    CHECK (muted_until > created_at)
);

CREATE INDEX ix_realm_chat_mutes_expiry ON realm_chat_mutes(muted_until);

COMMIT;
