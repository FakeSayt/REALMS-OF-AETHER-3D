-- 0028: Idempotent admin Immortal grants and audit linkage.
BEGIN;

CREATE TABLE admin_immortal_grants (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    immortal_id UUID NOT NULL,
    immortal_definition_id TEXT NOT NULL REFERENCES immortal_definitions(id) ON DELETE RESTRICT,
    granted_by UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    reason TEXT NOT NULL CHECK (length(reason) BETWEEN 5 AND 500),
    idempotency_key TEXT NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT fk_admin_immortal_grant_owned
        FOREIGN KEY (character_id, immortal_id)
        REFERENCES character_immortals(character_id, id)
        ON DELETE RESTRICT
);

CREATE INDEX ix_admin_immortal_grants_character_created
    ON admin_immortal_grants(character_id, created_at DESC);

COMMIT;
