-- 0023: Admin RBAC, append-only audit log, and realm chat foundation.
-- Apply only after 0001-0022. Never edit an applied migration.
BEGIN;

CREATE TABLE account_admin_roles (
    account_id UUID NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    role TEXT NOT NULL CHECK (role IN ('owner','administrator','moderator','support','event_manager')),
    granted_by UUID NULL REFERENCES accounts(id) ON DELETE SET NULL,
    granted_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (account_id, role)
);

CREATE INDEX ix_account_admin_roles_role ON account_admin_roles(role);

CREATE TABLE admin_audit_log (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    actor_account_id UUID NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    action TEXT NOT NULL,
    target_type TEXT NOT NULL,
    target_id TEXT NULL,
    reason TEXT NOT NULL,
    details JSONB NOT NULL DEFAULT '{}'::jsonb,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX ix_admin_audit_log_created ON admin_audit_log(created_at DESC);
CREATE INDEX ix_admin_audit_log_actor ON admin_audit_log(actor_account_id, created_at DESC);

CREATE TABLE realm_chat_messages (
    id BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    realm_id UUID NOT NULL REFERENCES realms(id) ON DELETE CASCADE,
    channel TEXT NOT NULL DEFAULT 'world' CHECK (channel IN ('world','alliance','system')),
    sender_account_id UUID NULL REFERENCES accounts(id) ON DELETE SET NULL,
    sender_character_id UUID NULL REFERENCES player_characters(id) ON DELETE SET NULL,
    sender_name TEXT NOT NULL,
    message TEXT NOT NULL CHECK (length(message) BETWEEN 1 AND 500),
    message_type TEXT NOT NULL DEFAULT 'player' CHECK (message_type IN ('player','admin','system')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX ix_realm_chat_messages_realm_channel_id
    ON realm_chat_messages(realm_id, channel, id DESC);

COMMIT;
