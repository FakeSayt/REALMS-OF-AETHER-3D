-- 0006: Initial open realm for the first playable environment.
-- Production realm provisioning will be managed by the realm administration service.

BEGIN;

INSERT INTO realms (slug, display_name, status)
VALUES ('aether-001', 'Aether Realm 001', 'open')
ON CONFLICT (slug) DO NOTHING;

COMMIT;
