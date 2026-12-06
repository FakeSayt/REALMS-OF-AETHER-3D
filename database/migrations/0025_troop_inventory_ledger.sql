-- 0025: Auditable troop inventory transaction ledger for admin and future reward sources.
BEGIN;

CREATE TABLE troop_transactions (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    troop_id TEXT NOT NULL REFERENCES troop_definitions(id) ON DELETE RESTRICT,
    delta BIGINT NOT NULL CHECK (delta <> 0),
    reason TEXT NOT NULL,
    reference_id UUID NULL,
    idempotency_key TEXT NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX ix_troop_transactions_character_created
    ON troop_transactions(character_id, created_at DESC);

COMMIT;
