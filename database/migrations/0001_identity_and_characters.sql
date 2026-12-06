-- 0001: Identity, realms, characters, and resource ledger
-- PostgreSQL 15+
-- Run once against a new development database. Keep production migrations immutable.

BEGIN;

CREATE EXTENSION IF NOT EXISTS pgcrypto;

CREATE TABLE accounts (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    email TEXT NOT NULL,
    password_hash TEXT NULL,
    email_verified BOOLEAN NOT NULL DEFAULT FALSE,
    status TEXT NOT NULL DEFAULT 'active'
        CHECK (status IN ('pending_verification', 'active', 'locked', 'closed')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX ux_accounts_email_lower
    ON accounts (lower(email));

CREATE TABLE realms (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    slug TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    status TEXT NOT NULL DEFAULT 'open'
        CHECK (status IN ('planned', 'open', 'maintenance', 'closed')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE external_identities (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id UUID NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    provider TEXT NOT NULL CHECK (provider IN ('google', 'steam')),
    provider_subject TEXT NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (provider, provider_subject),
    UNIQUE (account_id, provider)
);

CREATE TABLE player_characters (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    realm_id UUID NOT NULL REFERENCES realms(id) ON DELETE RESTRICT,
    nickname TEXT NOT NULL,
    castle_level SMALLINT NOT NULL DEFAULT 1 CHECK (castle_level BETWEEN 1 AND 50),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    deletion_requested_at TIMESTAMPTZ NULL,
    scheduled_deletion_at TIMESTAMPTZ NULL,
    deleted_at TIMESTAMPTZ NULL,
    UNIQUE (id, account_id)
);

CREATE UNIQUE INDEX ux_player_characters_realm_nickname_active
    ON player_characters (realm_id, lower(nickname))
    WHERE deleted_at IS NULL;

CREATE INDEX ix_player_characters_account_realm_active
    ON player_characters (account_id, realm_id)
    WHERE deleted_at IS NULL;

-- Serializes character creation per account so concurrent requests cannot exceed 3.
CREATE OR REPLACE FUNCTION enforce_character_limit()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
DECLARE
    active_count INTEGER;
BEGIN
    IF NEW.deleted_at IS NOT NULL THEN
        RETURN NEW;
    END IF;

    PERFORM 1
      FROM accounts
     WHERE id = NEW.account_id
     FOR UPDATE;

    SELECT count(*)
      INTO active_count
      FROM player_characters
     WHERE account_id = NEW.account_id
       AND realm_id = NEW.realm_id
       AND deleted_at IS NULL
       AND id <> NEW.id;

    IF active_count >= 3 THEN
        RAISE EXCEPTION 'A maximum of 3 active characters per account per realm is allowed'
            USING ERRCODE = 'check_violation';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_player_character_limit
BEFORE INSERT OR UPDATE OF account_id, realm_id, deleted_at
ON player_characters
FOR EACH ROW
EXECUTE FUNCTION enforce_character_limit();

CREATE TABLE account_character_selection (
    account_id UUID PRIMARY KEY REFERENCES accounts(id) ON DELETE CASCADE,
    character_id UUID NOT NULL UNIQUE,
    selected_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT fk_selected_character_belongs_to_account
        FOREIGN KEY (character_id, account_id)
        REFERENCES player_characters(id, account_id)
        ON DELETE CASCADE
);

CREATE TABLE character_resources (
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE CASCADE,
    resource_type TEXT NOT NULL
        CHECK (resource_type IN ('food', 'wood', 'stone', 'gold', 'crystals')),
    amount BIGINT NOT NULL DEFAULT 0 CHECK (amount >= 0),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (character_id, resource_type)
);

CREATE TABLE resource_transactions (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    resource_type TEXT NOT NULL
        CHECK (resource_type IN ('food', 'wood', 'stone', 'gold', 'crystals')),
    delta BIGINT NOT NULL CHECK (delta <> 0),
    reason TEXT NOT NULL,
    reference_id UUID NULL,
    idempotency_key TEXT NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX ix_resource_transactions_character_created
    ON resource_transactions (character_id, created_at DESC);

-- New characters receive a zero-balance row for each resource.
CREATE OR REPLACE FUNCTION initialize_character_resources()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO character_resources (character_id, resource_type, amount)
    VALUES
        (NEW.id, 'food', 0),
        (NEW.id, 'wood', 0),
        (NEW.id, 'stone', 0),
        (NEW.id, 'gold', 0),
        (NEW.id, 'crystals', 0);

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_initialize_character_resources
AFTER INSERT ON player_characters
FOR EACH ROW
EXECUTE FUNCTION initialize_character_resources();

COMMIT;
