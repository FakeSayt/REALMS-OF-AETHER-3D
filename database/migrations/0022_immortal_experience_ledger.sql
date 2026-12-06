-- 0022: Idempotent Immortal experience awards from completed battles.
-- Reward amounts are provisional balance values; only trusted server code can grant XP.
BEGIN;

CREATE TABLE immortal_experience_ledger (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    battle_report_id UUID NOT NULL REFERENCES battle_reports(id) ON DELETE RESTRICT,
    character_id UUID NOT NULL,
    immortal_id UUID NOT NULL,
    amount BIGINT NOT NULL CHECK (amount > 0),
    reason TEXT NOT NULL DEFAULT 'battle_participation'
        CHECK (reason IN ('battle_participation')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT fk_immortal_experience_owner
        FOREIGN KEY (character_id, immortal_id)
        REFERENCES character_immortals(character_id, id) ON DELETE RESTRICT,
    UNIQUE (battle_report_id, character_id, immortal_id)
);

CREATE INDEX ix_immortal_experience_character_created
    ON immortal_experience_ledger(character_id, created_at DESC);

COMMIT;
