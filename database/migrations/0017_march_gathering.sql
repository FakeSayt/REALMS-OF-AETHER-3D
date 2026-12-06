-- 0017: Idempotent resource gathering from world nodes
-- PostgreSQL 15+

BEGIN;

CREATE TABLE march_gather_claims (
    journey_id UUID PRIMARY KEY REFERENCES march_journeys(id) ON DELETE RESTRICT,
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    world_object_id UUID NOT NULL REFERENCES world_objects(id) ON DELETE RESTRICT,
    resource_type TEXT NOT NULL CHECK (resource_type IN ('food', 'wood', 'stone', 'gold')),
    amount BIGINT NOT NULL CHECK (amount > 0),
    remaining_amount BIGINT NOT NULL CHECK (remaining_amount >= 0),
    collected_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX ix_march_gather_claims_character
    ON march_gather_claims(character_id, collected_at DESC);

COMMENT ON TABLE march_gather_claims IS
    'A March can collect from one resource node only once per gather journey; the resource ledger and node stock are updated in the same transaction.';

COMMIT;
