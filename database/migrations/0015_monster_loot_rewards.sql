-- 0015: Configurable monster loot and one-time reward claims
-- PostgreSQL 15+

BEGIN;

CREATE TABLE monster_loot_rules (
    resource_type TEXT PRIMARY KEY
        CHECK (resource_type IN ('food', 'wood', 'stone', 'gold')),
    amount_per_level BIGINT NOT NULL CHECK (amount_per_level > 0),
    enabled BOOLEAN NOT NULL DEFAULT TRUE
);

INSERT INTO monster_loot_rules (resource_type, amount_per_level)
VALUES ('food', 1000), ('wood', 500), ('gold', 250);

CREATE TABLE monster_reward_claims (
    monster_object_id UUID PRIMARY KEY REFERENCES world_objects(id) ON DELETE RESTRICT,
    report_id UUID NOT NULL UNIQUE REFERENCES battle_reports(id) ON DELETE RESTRICT,
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    claimed_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX ix_monster_reward_claims_character
    ON monster_reward_claims(character_id, claimed_at DESC);

COMMENT ON TABLE monster_loot_rules IS
    'Server-owned resource reward tuning per monster level. Values are initial balance defaults.';
COMMENT ON TABLE monster_reward_claims IS
    'A neutral monster object can grant its defeat reward only once; the report and character make the claim auditable.';

COMMIT;
