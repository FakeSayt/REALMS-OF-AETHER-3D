-- 0029: Admin-managed event definitions and scheduling.
BEGIN;

CREATE TABLE game_events (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    slug TEXT NOT NULL UNIQUE CHECK (slug ~ '^[a-z0-9][a-z0-9-]{2,63}$'),
    display_name TEXT NOT NULL CHECK (length(display_name) BETWEEN 3 AND 100),
    description TEXT NOT NULL DEFAULT '' CHECK (length(description) <= 2000),
    event_type TEXT NOT NULL CHECK (event_type IN
        ('login', 'resource_rush', 'monster_hunt', 'kingdom_war', 'custom')),
    status TEXT NOT NULL DEFAULT 'draft' CHECK (status IN
        ('draft', 'scheduled', 'active', 'ended', 'cancelled')),
    starts_at TIMESTAMPTZ NOT NULL,
    ends_at TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    updated_by UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CHECK (ends_at > starts_at)
);

CREATE INDEX ix_game_events_status_schedule
    ON game_events(status, starts_at, ends_at);

COMMIT;
