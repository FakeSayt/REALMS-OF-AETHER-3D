-- 0031: Global maintenance gate controlled by owner/administrator.
BEGIN;

CREATE TABLE global_maintenance_settings (
    singleton_id SMALLINT PRIMARY KEY DEFAULT 1 CHECK (singleton_id = 1),
    enabled BOOLEAN NOT NULL DEFAULT FALSE,
    message TEXT NOT NULL DEFAULT 'The game is temporarily under maintenance.' CHECK (length(message) BETWEEN 3 AND 300),
    updated_by UUID NULL REFERENCES accounts(id) ON DELETE SET NULL,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

INSERT INTO global_maintenance_settings(singleton_id, enabled, message)
VALUES (1, FALSE, 'The game is temporarily under maintenance.')
ON CONFLICT (singleton_id) DO NOTHING;

COMMIT;
