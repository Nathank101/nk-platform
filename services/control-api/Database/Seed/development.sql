INSERT INTO nk.platforms (name)
SELECT 'NK Platform Development'
WHERE NOT EXISTS (SELECT 1 FROM nk.platforms);

INSERT INTO nk.service_providers (platform_id, name, slug)
SELECT p.id, seed.name, seed.slug
FROM nk.platforms p
CROSS JOIN (VALUES
    ('Northstar Managed Services', 'northstar-msp'),
    ('Harbour Technology Partners', 'harbour-msp')
) AS seed(name, slug)
ON CONFLICT (slug) DO NOTHING;

INSERT INTO nk.customers (service_provider_id, name, slug)
SELECT sp.id, seed.name, seed.slug
FROM (VALUES
    ('northstar-msp', 'Alder & Finch Legal', 'alder-finch'),
    ('harbour-msp', 'Brightwell Manufacturing', 'brightwell')
) AS seed(provider_slug, name, slug)
JOIN nk.service_providers sp ON sp.slug = seed.provider_slug
ON CONFLICT (service_provider_id, slug) DO NOTHING;

INSERT INTO nk.sites (tenant_id, name, time_zone)
SELECT c.id, seed.site_name, 'Europe/London'
FROM (VALUES
    ('alder-finch', 'London Office'),
    ('brightwell', 'Bristol Works')
) AS seed(customer_slug, site_name)
JOIN nk.customers c ON c.slug = seed.customer_slug
WHERE NOT EXISTS (
    SELECT 1 FROM nk.sites existing WHERE existing.tenant_id = c.id AND existing.name = seed.site_name
);

INSERT INTO nk.user_identities (external_subject, display_name, email)
VALUES
    ('platform-admin', 'Priya Shah', 'priya@example.invalid'),
    ('northstar-admin', 'Alex Morgan', 'alex@example.invalid'),
    ('northstar-tech', 'Jordan Lee', 'jordan@example.invalid'),
    ('alder-admin', 'Morgan Reed', 'morgan@example.invalid'),
    ('alder-viewer', 'Sam Taylor', 'sam@example.invalid'),
    ('alder-removal-viewer', 'Removal Test Viewer', 'removal-viewer@example.invalid'),
    ('harbour-admin', 'Robin Campbell', 'robin@example.invalid')
ON CONFLICT (external_subject) DO UPDATE
SET display_name = EXCLUDED.display_name, email = EXCLUDED.email, is_active = true, updated_at = clock_timestamp();

INSERT INTO nk.memberships (user_identity_id, scope_type)
SELECT u.id, 'platform'
FROM nk.user_identities u
WHERE u.external_subject = 'platform-admin'
  AND NOT EXISTS (SELECT 1 FROM nk.memberships m WHERE m.user_identity_id = u.id AND m.scope_type = 'platform' AND m.is_active);

INSERT INTO nk.memberships (user_identity_id, scope_type, service_provider_id)
SELECT u.id, 'service_provider', sp.id
FROM (VALUES
    ('northstar-admin', 'northstar-msp'),
    ('northstar-tech', 'northstar-msp'),
    ('harbour-admin', 'harbour-msp')
) AS seed(subject, provider_slug)
JOIN nk.user_identities u ON u.external_subject = seed.subject
JOIN nk.service_providers sp ON sp.slug = seed.provider_slug
WHERE NOT EXISTS (
    SELECT 1 FROM nk.memberships m
    WHERE m.user_identity_id = u.id AND m.scope_type = 'service_provider' AND m.service_provider_id = sp.id AND m.is_active
);

INSERT INTO nk.memberships (user_identity_id, scope_type, tenant_id)
SELECT u.id, 'customer', c.id
FROM (VALUES
    ('alder-admin', 'alder-finch'),
    ('alder-viewer', 'alder-finch'),
    ('alder-removal-viewer', 'alder-finch')
) AS seed(subject, customer_slug)
JOIN nk.user_identities u ON u.external_subject = seed.subject
JOIN nk.customers c ON c.slug = seed.customer_slug
WHERE NOT EXISTS (
    SELECT 1 FROM nk.memberships m
    WHERE m.user_identity_id = u.id AND m.scope_type = 'customer' AND m.tenant_id = c.id AND m.is_active
);

INSERT INTO nk.role_assignments (membership_id, role_key)
SELECT m.id, seed.role_key
FROM (VALUES
    ('platform-admin', 'platform_administrator'),
    ('northstar-admin', 'msp_administrator'),
    ('northstar-tech', 'msp_technician'),
    ('alder-admin', 'customer_administrator'),
    ('alder-viewer', 'customer_viewer'),
    ('alder-removal-viewer', 'customer_viewer'),
    ('harbour-admin', 'msp_administrator')
) AS seed(subject, role_key)
JOIN nk.user_identities u ON u.external_subject = seed.subject
JOIN nk.memberships m ON m.user_identity_id = u.id AND m.is_active
ON CONFLICT (membership_id, role_key) DO NOTHING;

INSERT INTO nk.audit_events (
    actor_identity_id, actor_subject, provider_id, tenant_id, action, resource_type,
    resource_id, outcome, correlation_id, metadata, integrity_hash)
SELECT u.id, u.external_subject, sp.id, c.id, 'development.seeded', 'customer', c.id,
       'success', 'development-seed', '{"source":"safe-development-seed"}'::jsonb, 'pending'
FROM nk.user_identities u
JOIN nk.service_providers sp ON sp.slug = 'northstar-msp'
JOIN nk.customers c ON c.service_provider_id = sp.id AND c.slug = 'alder-finch'
WHERE u.external_subject = 'platform-admin'
  AND NOT EXISTS (SELECT 1 FROM nk.audit_events WHERE action = 'development.seeded');
