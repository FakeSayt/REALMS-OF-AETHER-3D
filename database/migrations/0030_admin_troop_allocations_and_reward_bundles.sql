-- 0030: Audited admin troop allocation changes and reusable reward bundles.
BEGIN;

CREATE TABLE admin_troop_allocation_changes (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    actor_account_id UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    troop_id TEXT NOT NULL REFERENCES troop_definitions(id) ON DELETE RESTRICT,
    assignment_type TEXT NOT NULL CHECK (assignment_type IN ('march', 'garrison')),
    assignment_id UUID NOT NULL,
    quantity BIGINT NOT NULL CHECK (quantity >= 0),
    reason TEXT NOT NULL,
    idempotency_key TEXT NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX ix_admin_troop_allocation_changes_character
    ON admin_troop_allocation_changes(character_id, created_at DESC);

CREATE TABLE admin_reward_bundles (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    slug TEXT NOT NULL UNIQUE CHECK (slug ~ '^[a-z0-9][a-z0-9_-]{2,63}$'),
    display_name TEXT NOT NULL CHECK (length(display_name) BETWEEN 3 AND 80),
    description TEXT NOT NULL DEFAULT '' CHECK (length(description) <= 500),
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_by UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE admin_reward_bundle_entries (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    bundle_id UUID NOT NULL REFERENCES admin_reward_bundles(id) ON DELETE CASCADE,
    reward_type TEXT NOT NULL CHECK (reward_type IN ('resource', 'item', 'troop')),
    resource_type TEXT NULL CHECK (resource_type IN ('food', 'wood', 'stone', 'gold', 'crystals')),
    item_id TEXT NULL REFERENCES item_definitions(id) ON DELETE RESTRICT,
    troop_id TEXT NULL REFERENCES troop_definitions(id) ON DELETE RESTRICT,
    amount BIGINT NOT NULL CHECK (amount BETWEEN 1 AND 1000000000),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT ck_admin_reward_bundle_entry_target CHECK (
        (reward_type = 'resource' AND resource_type IS NOT NULL AND item_id IS NULL AND troop_id IS NULL)
        OR (reward_type = 'item' AND resource_type IS NULL AND item_id IS NOT NULL AND troop_id IS NULL)
        OR (reward_type = 'troop' AND resource_type IS NULL AND item_id IS NULL AND troop_id IS NOT NULL)
    )
);
CREATE INDEX ix_admin_reward_bundle_entries_bundle
    ON admin_reward_bundle_entries(bundle_id);

CREATE TABLE admin_reward_bundle_grants (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    bundle_id UUID NOT NULL REFERENCES admin_reward_bundles(id) ON DELETE RESTRICT,
    character_id UUID NOT NULL REFERENCES player_characters(id) ON DELETE RESTRICT,
    actor_account_id UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    reason TEXT NOT NULL,
    idempotency_key TEXT NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX ix_admin_reward_bundle_grants_character
    ON admin_reward_bundle_grants(character_id, created_at DESC);

COMMIT;
