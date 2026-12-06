-- 0012: Persistent, auditable battle reports and immutable combat snapshots
-- PostgreSQL 15+

BEGIN;

CREATE TABLE battle_reports (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    realm_id UUID NOT NULL REFERENCES realms(id) ON DELETE RESTRICT,
    battle_type TEXT NOT NULL
        CHECK (battle_type IN ('pve', 'pvp', 'raid', 'siege', 'world_boss')),
    status TEXT NOT NULL DEFAULT 'completed'
        CHECK (status IN ('completed', 'draw')),
    winner_side TEXT NOT NULL
        CHECK (winner_side IN ('attacker', 'defender', 'draw')),
    attacker_character_id UUID NOT NULL
        REFERENCES player_characters(id) ON DELETE RESTRICT,
    attacker_march_id UUID NULL,
    defender_character_id UUID NULL
        REFERENCES player_characters(id) ON DELETE RESTRICT,
    defender_march_id UUID NULL,
    target_type TEXT NULL,
    target_id TEXT NULL,
    battle_version SMALLINT NOT NULL DEFAULT 1 CHECK (battle_version > 0),
    random_seed BIGINT NOT NULL DEFAULT 0,
    rounds SMALLINT NOT NULL CHECK (rounds BETWEEN 0 AND 500),
    attacker_power_remaining BIGINT NOT NULL CHECK (attacker_power_remaining >= 0),
    defender_power_remaining BIGINT NOT NULL CHECK (defender_power_remaining >= 0),
    attacker_snapshot JSONB NOT NULL CHECK (jsonb_typeof(attacker_snapshot) = 'object'),
    defender_snapshot JSONB NOT NULL CHECK (jsonb_typeof(defender_snapshot) = 'object'),
    round_log JSONB NOT NULL DEFAULT '[]'::jsonb CHECK (jsonb_typeof(round_log) = 'array'),
    idempotency_key TEXT NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT fk_battle_attacker_march
        FOREIGN KEY (attacker_march_id, attacker_character_id)
        REFERENCES character_marches(id, character_id) ON DELETE RESTRICT,
    CONSTRAINT fk_battle_defender_march
        FOREIGN KEY (defender_march_id, defender_character_id)
        REFERENCES character_marches(id, character_id) ON DELETE RESTRICT,
    CONSTRAINT ck_battle_winner_status
        CHECK ((status = 'draw' AND winner_side = 'draw') OR
               (status = 'completed' AND winner_side IN ('attacker', 'defender'))),
    CONSTRAINT ck_battle_opponent
        CHECK (battle_type <> 'pvp' OR defender_character_id IS NOT NULL),
    UNIQUE (attacker_character_id, idempotency_key)
);

CREATE INDEX ix_battle_reports_attacker_created
    ON battle_reports (attacker_character_id, created_at DESC);
CREATE INDEX ix_battle_reports_defender_created
    ON battle_reports (defender_character_id, created_at DESC)
    WHERE defender_character_id IS NOT NULL;
CREATE INDEX ix_battle_reports_realm_created
    ON battle_reports (realm_id, created_at DESC);

COMMENT ON TABLE battle_reports IS
    'Immutable server-generated battle outcomes. Snapshots and round log preserve the exact inputs and report even if unit balance changes later.';
COMMENT ON COLUMN battle_reports.battle_version IS
    'Combat ruleset version used to calculate this report; increment when battle math changes.';
COMMENT ON COLUMN battle_reports.random_seed IS
    'Reserved deterministic seed for future seeded battle mechanics; current simulator is deterministic.';

COMMIT;
