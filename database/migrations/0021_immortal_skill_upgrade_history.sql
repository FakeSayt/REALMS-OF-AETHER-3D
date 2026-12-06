-- 0021: Audited, idempotent Immortal skill upgrades.
-- Gold costs are provisional balance values; all decisions remain server-authoritative.
BEGIN;

CREATE TABLE immortal_skill_upgrade_history (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    immortal_id UUID NOT NULL,
    skill_id TEXT NOT NULL REFERENCES immortal_skill_definitions(id) ON DELETE RESTRICT,
    from_level SMALLINT NOT NULL CHECK (from_level BETWEEN 0 AND 9),
    to_level SMALLINT NOT NULL CHECK (to_level BETWEEN 1 AND 10),
    gold_cost BIGINT NOT NULL CHECK (gold_cost > 0),
    command_idempotency_key TEXT NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CHECK (to_level = from_level + 1),
    FOREIGN KEY (character_id, immortal_id)
        REFERENCES character_immortals(character_id, id) ON DELETE RESTRICT
);

CREATE INDEX ix_immortal_skill_upgrade_history_character
    ON immortal_skill_upgrade_history(character_id, created_at DESC);

COMMIT;
