-- 0013: Persist per-side troop casualty results and idempotent application markers
-- PostgreSQL 15+

BEGIN;

ALTER TABLE battle_reports
    ADD COLUMN attacker_unit_results JSONB NOT NULL DEFAULT '[]'::jsonb
        CHECK (jsonb_typeof(attacker_unit_results) = 'array'),
    ADD COLUMN defender_unit_results JSONB NOT NULL DEFAULT '[]'::jsonb
        CHECK (jsonb_typeof(defender_unit_results) = 'array');

CREATE TABLE battle_casualty_applications (
    report_id UUID NOT NULL REFERENCES battle_reports(id) ON DELETE RESTRICT,
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    side TEXT NOT NULL CHECK (side IN ('attacker', 'defender')),
    applied_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (report_id, character_id, side)
);

COMMENT ON TABLE battle_casualty_applications IS
    'Idempotency ledger proving troop casualties were applied once for each participating character and side.';

COMMIT;
