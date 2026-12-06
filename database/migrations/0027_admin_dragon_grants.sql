-- 0027: Idempotent admin Dragon grants and audit linkage.
BEGIN;

CREATE TABLE admin_dragon_grants (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    dragon_id UUID NOT NULL REFERENCES character_dragons(id) ON DELETE RESTRICT,
    dragon_definition_id TEXT NOT NULL REFERENCES dragon_definitions(id) ON DELETE RESTRICT,
    granted_by UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    reason TEXT NOT NULL CHECK (length(reason) BETWEEN 5 AND 500),
    idempotency_key TEXT NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (character_id, dragon_id)
);

CREATE INDEX ix_admin_dragon_grants_character_created
    ON admin_dragon_grants(character_id, created_at DESC);

COMMIT;
