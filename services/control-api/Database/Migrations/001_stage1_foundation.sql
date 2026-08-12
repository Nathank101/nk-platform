CREATE EXTENSION IF NOT EXISTS pgcrypto;

DO $roles$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nk_app') THEN
        CREATE ROLE nk_app NOLOGIN NOBYPASSRLS;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nk_platform_app') THEN
        CREATE ROLE nk_platform_app NOLOGIN NOBYPASSRLS;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nk_audit_writer') THEN
        CREATE ROLE nk_audit_writer NOLOGIN NOBYPASSRLS;
    END IF;
END
$roles$;

GRANT nk_app, nk_platform_app, nk_audit_writer TO CURRENT_USER;
REVOKE ALL ON SCHEMA nk FROM PUBLIC;
GRANT USAGE ON SCHEMA nk TO nk_app, nk_platform_app, nk_audit_writer;

CREATE TABLE nk.platforms (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 200),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp()
);

CREATE TABLE nk.service_providers (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    platform_id uuid NOT NULL REFERENCES nk.platforms(id),
    name text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 200),
    slug text NOT NULL UNIQUE CHECK (slug ~ '^[a-z0-9][a-z0-9-]{1,62}$'),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp()
);

CREATE TABLE nk.customers (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    service_provider_id uuid NOT NULL REFERENCES nk.service_providers(id),
    name text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 200),
    slug text NOT NULL CHECK (slug ~ '^[a-z0-9][a-z0-9-]{1,62}$'),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    UNIQUE (service_provider_id, slug),
    UNIQUE (service_provider_id, id)
);

CREATE TABLE nk.sites (
    id uuid NOT NULL DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL REFERENCES nk.customers(id),
    name text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 200),
    time_zone text NOT NULL DEFAULT 'Europe/London' CHECK (char_length(time_zone) BETWEEN 1 AND 100),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (tenant_id, id)
);

CREATE TABLE nk.user_identities (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    external_subject text NOT NULL UNIQUE CHECK (char_length(external_subject) BETWEEN 1 AND 200),
    display_name text NOT NULL CHECK (char_length(display_name) BETWEEN 1 AND 200),
    email text CHECK (email IS NULL OR char_length(email) BETWEEN 3 AND 320),
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp()
);

CREATE TABLE nk.memberships (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    user_identity_id uuid NOT NULL REFERENCES nk.user_identities(id),
    scope_type text NOT NULL CHECK (scope_type IN ('platform', 'service_provider', 'customer')),
    service_provider_id uuid REFERENCES nk.service_providers(id),
    tenant_id uuid REFERENCES nk.customers(id),
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    removed_at timestamptz,
    CHECK (
        (scope_type = 'platform' AND service_provider_id IS NULL AND tenant_id IS NULL) OR
        (scope_type = 'service_provider' AND service_provider_id IS NOT NULL AND tenant_id IS NULL) OR
        (scope_type = 'customer' AND service_provider_id IS NULL AND tenant_id IS NOT NULL)
    )
);

CREATE UNIQUE INDEX memberships_active_scope_unique
    ON nk.memberships (user_identity_id, scope_type, COALESCE(service_provider_id, '00000000-0000-0000-0000-000000000000'), COALESCE(tenant_id, '00000000-0000-0000-0000-000000000000'))
    WHERE is_active;

CREATE TABLE nk.role_assignments (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    membership_id uuid NOT NULL REFERENCES nk.memberships(id),
    role_key text NOT NULL CHECK (role_key IN (
        'platform_administrator',
        'msp_administrator',
        'msp_technician',
        'customer_administrator',
        'customer_viewer'
    )),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    UNIQUE (membership_id, role_key)
);

CREATE TABLE nk.audit_events (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    occurred_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    actor_identity_id uuid REFERENCES nk.user_identities(id),
    actor_subject text NOT NULL CHECK (char_length(actor_subject) BETWEEN 1 AND 200),
    provider_id uuid REFERENCES nk.service_providers(id),
    tenant_id uuid REFERENCES nk.customers(id),
    action text NOT NULL CHECK (char_length(action) BETWEEN 1 AND 200),
    resource_type text NOT NULL CHECK (char_length(resource_type) BETWEEN 1 AND 100),
    resource_id uuid,
    outcome text NOT NULL CHECK (outcome IN ('success', 'denied', 'failure')),
    correlation_id text NOT NULL CHECK (char_length(correlation_id) BETWEEN 8 AND 64),
    metadata jsonb NOT NULL DEFAULT '{}'::jsonb CHECK (octet_length(metadata::text) <= 8192),
    integrity_hash text NOT NULL
);

CREATE INDEX audit_events_tenant_time_idx ON nk.audit_events (tenant_id, occurred_at DESC);
CREATE INDEX audit_events_provider_time_idx ON nk.audit_events (provider_id, occurred_at DESC);
CREATE INDEX memberships_user_idx ON nk.memberships (user_identity_id) WHERE is_active;
CREATE INDEX customers_provider_idx ON nk.customers (service_provider_id);

CREATE TABLE nk.idempotency_records (
    tenant_id uuid NOT NULL REFERENCES nk.customers(id),
    idempotency_key text NOT NULL CHECK (char_length(idempotency_key) BETWEEN 8 AND 128),
    operation text NOT NULL CHECK (char_length(operation) BETWEEN 1 AND 100),
    response_resource_id uuid NOT NULL,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (tenant_id, idempotency_key, operation)
);

CREATE OR REPLACE FUNCTION nk.current_subject()
RETURNS text
LANGUAGE sql
STABLE
AS $$ SELECT NULLIF(current_setting('nk.subject', true), '') $$;

CREATE OR REPLACE FUNCTION nk.current_tenant_id()
RETURNS uuid
LANGUAGE sql
STABLE
AS $$ SELECT NULLIF(current_setting('nk.tenant_id', true), '')::uuid $$;

CREATE OR REPLACE FUNCTION nk.current_provider_id()
RETURNS uuid
LANGUAGE sql
STABLE
AS $$ SELECT NULLIF(current_setting('nk.provider_id', true), '')::uuid $$;

CREATE OR REPLACE FUNCTION nk.is_platform_administrator(p_subject text)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM user_identities u
        JOIN memberships m ON m.user_identity_id = u.id
        JOIN role_assignments r ON r.membership_id = m.id
        WHERE u.external_subject = p_subject
          AND u.is_active
          AND m.is_active
          AND m.scope_type = 'platform'
          AND r.role_key = 'platform_administrator'
    )
$$;

CREATE OR REPLACE FUNCTION nk.roles_for_provider(p_subject text, p_provider_id uuid)
RETURNS SETOF text
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$
    SELECT DISTINCT r.role_key
    FROM user_identities u
    JOIN memberships m ON m.user_identity_id = u.id
    JOIN role_assignments r ON r.membership_id = m.id
    WHERE u.external_subject = p_subject
      AND u.is_active
      AND m.is_active
      AND m.scope_type = 'service_provider'
      AND m.service_provider_id = p_provider_id
$$;

CREATE OR REPLACE FUNCTION nk.roles_for_customer(p_subject text, p_tenant_id uuid)
RETURNS SETOF text
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$
    SELECT DISTINCT roles.role_key
    FROM (
        SELECT r.role_key
        FROM user_identities u
        JOIN memberships m ON m.user_identity_id = u.id
        JOIN role_assignments r ON r.membership_id = m.id
        WHERE u.external_subject = p_subject
          AND u.is_active
          AND m.is_active
          AND m.scope_type = 'customer'
          AND m.tenant_id = p_tenant_id
        UNION ALL
        SELECT r.role_key
        FROM user_identities u
        JOIN memberships m ON m.user_identity_id = u.id
        JOIN role_assignments r ON r.membership_id = m.id
        JOIN customers c ON c.service_provider_id = m.service_provider_id
        WHERE u.external_subject = p_subject
          AND u.is_active
          AND m.is_active
          AND m.scope_type = 'service_provider'
          AND c.id = p_tenant_id
    ) roles
$$;

CREATE OR REPLACE FUNCTION nk.has_provider_access(p_subject text, p_provider_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$ SELECT EXISTS (SELECT 1 FROM nk.roles_for_provider(p_subject, p_provider_id)) $$;

CREATE OR REPLACE FUNCTION nk.has_customer_access(p_subject text, p_tenant_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$ SELECT EXISTS (SELECT 1 FROM nk.roles_for_customer(p_subject, p_tenant_id)) $$;

CREATE OR REPLACE FUNCTION nk.can_manage_provider(p_subject text, p_provider_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$ SELECT EXISTS (SELECT 1 FROM nk.roles_for_provider(p_subject, p_provider_id) WHERE roles_for_provider = 'msp_administrator') $$;

CREATE OR REPLACE FUNCTION nk.can_manage_customer(p_subject text, p_tenant_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1 FROM nk.roles_for_customer(p_subject, p_tenant_id)
        WHERE roles_for_customer IN ('msp_administrator', 'customer_administrator')
    )
$$;

CREATE OR REPLACE FUNCTION nk.is_platform_path(p_database_role name, p_subject text)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$ SELECT p_database_role = 'nk_platform_app' AND nk.is_platform_administrator(p_subject) $$;

CREATE OR REPLACE FUNCTION nk.visible_identity(p_subject text, p_identity_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM user_identities target
        WHERE target.id = p_identity_id
          AND (
              target.external_subject = p_subject OR
              EXISTS (
                  SELECT 1 FROM memberships target_m
                  WHERE target_m.user_identity_id = target.id
                    AND target_m.is_active
                    AND (
                        (target_m.tenant_id IS NOT NULL AND nk.has_customer_access(p_subject, target_m.tenant_id)) OR
                        (target_m.service_provider_id IS NOT NULL AND nk.has_provider_access(p_subject, target_m.service_provider_id))
                    )
              )
          )
    )
$$;

CREATE OR REPLACE FUNCTION nk.identity_id_for_subject(p_subject text)
RETURNS uuid
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$ SELECT id FROM user_identities WHERE external_subject = p_subject AND is_active $$;

CREATE OR REPLACE FUNCTION nk.accessible_service_providers(p_subject text)
RETURNS TABLE (id uuid, name text, slug text)
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$
    SELECT sp.id, sp.name, sp.slug
    FROM service_providers sp
    WHERE nk.has_provider_access(p_subject, sp.id)
    ORDER BY sp.name
$$;

CREATE OR REPLACE FUNCTION nk.accessible_customers(p_subject text)
RETURNS TABLE (id uuid, service_provider_id uuid, name text, slug text)
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$
    SELECT c.id, c.service_provider_id, c.name, c.slug
    FROM customers c
    WHERE nk.has_customer_access(p_subject, c.id)
    ORDER BY c.name
$$;

CREATE OR REPLACE FUNCTION nk.prevent_audit_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'audit events are append-only' USING ERRCODE = '42501';
END
$$;

CREATE OR REPLACE FUNCTION nk.set_audit_integrity_hash()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    NEW.integrity_hash := encode(digest(
        concat_ws('|', NEW.id::text, NEW.occurred_at::text, NEW.actor_subject, COALESCE(NEW.tenant_id::text, ''),
            COALESCE(NEW.provider_id::text, ''), NEW.action, NEW.resource_type, COALESCE(NEW.resource_id::text, ''),
            NEW.outcome, NEW.correlation_id, NEW.metadata::text), 'sha256'), 'hex');
    RETURN NEW;
END
$$;

CREATE TRIGGER audit_events_hash_before_insert
BEFORE INSERT ON nk.audit_events
FOR EACH ROW EXECUTE FUNCTION nk.set_audit_integrity_hash();

CREATE TRIGGER audit_events_immutable
BEFORE UPDATE OR DELETE ON nk.audit_events
FOR EACH ROW EXECUTE FUNCTION nk.prevent_audit_mutation();

CREATE OR REPLACE FUNCTION nk.append_audit_event(
    p_actor_subject text,
    p_provider_id uuid,
    p_tenant_id uuid,
    p_action text,
    p_resource_type text,
    p_resource_id uuid,
    p_outcome text,
    p_correlation_id text,
    p_metadata jsonb)
RETURNS uuid
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = nk, pg_temp
AS $$
DECLARE
    v_event_id uuid;
BEGIN
    IF nk.current_subject() IS DISTINCT FROM p_actor_subject OR
       nk.current_tenant_id() IS DISTINCT FROM p_tenant_id OR
       nk.current_provider_id() IS DISTINCT FROM p_provider_id OR
       NULLIF(current_setting('nk.correlation_id', true), '') IS DISTINCT FROM p_correlation_id THEN
        RAISE EXCEPTION 'audit event does not match transaction context' USING ERRCODE = '42501';
    END IF;

    INSERT INTO audit_events (
        actor_identity_id, actor_subject, provider_id, tenant_id, action,
        resource_type, resource_id, outcome, correlation_id, metadata, integrity_hash)
    VALUES (
        nk.identity_id_for_subject(p_actor_subject), p_actor_subject, p_provider_id,
        p_tenant_id, p_action, p_resource_type, p_resource_id, p_outcome,
        p_correlation_id, COALESCE(p_metadata, '{}'::jsonb), 'pending')
    RETURNING id INTO v_event_id;

    RETURN v_event_id;
END
$$;

ALTER TABLE nk.service_providers ENABLE ROW LEVEL SECURITY;
ALTER TABLE nk.service_providers FORCE ROW LEVEL SECURITY;
ALTER TABLE nk.customers ENABLE ROW LEVEL SECURITY;
ALTER TABLE nk.customers FORCE ROW LEVEL SECURITY;
ALTER TABLE nk.sites ENABLE ROW LEVEL SECURITY;
ALTER TABLE nk.sites FORCE ROW LEVEL SECURITY;
ALTER TABLE nk.user_identities ENABLE ROW LEVEL SECURITY;
ALTER TABLE nk.user_identities FORCE ROW LEVEL SECURITY;
ALTER TABLE nk.memberships ENABLE ROW LEVEL SECURITY;
ALTER TABLE nk.memberships FORCE ROW LEVEL SECURITY;
ALTER TABLE nk.role_assignments ENABLE ROW LEVEL SECURITY;
ALTER TABLE nk.role_assignments FORCE ROW LEVEL SECURITY;
ALTER TABLE nk.audit_events ENABLE ROW LEVEL SECURITY;
ALTER TABLE nk.audit_events FORCE ROW LEVEL SECURITY;
ALTER TABLE nk.idempotency_records ENABLE ROW LEVEL SECURITY;
ALTER TABLE nk.idempotency_records FORCE ROW LEVEL SECURITY;

CREATE POLICY service_provider_read ON nk.service_providers FOR SELECT
USING (
    nk.is_platform_path(current_user, nk.current_subject()) OR
    (id = nk.current_provider_id() AND nk.has_provider_access(nk.current_subject(), id))
);
CREATE POLICY service_provider_write ON nk.service_providers FOR ALL
USING (id = nk.current_provider_id() AND nk.can_manage_provider(nk.current_subject(), id))
WITH CHECK (id = nk.current_provider_id() AND nk.can_manage_provider(nk.current_subject(), id));

CREATE POLICY customer_read ON nk.customers FOR SELECT
USING (
    nk.is_platform_path(current_user, nk.current_subject()) OR
    (id = nk.current_tenant_id() AND nk.has_customer_access(nk.current_subject(), id)) OR
    (service_provider_id = nk.current_provider_id() AND nk.has_provider_access(nk.current_subject(), service_provider_id))
);
CREATE POLICY customer_write ON nk.customers FOR ALL
USING (id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), id))
WITH CHECK (id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), id));

CREATE POLICY site_read ON nk.sites FOR SELECT
USING (
    nk.is_platform_path(current_user, nk.current_subject()) OR
    (tenant_id = nk.current_tenant_id() AND nk.has_customer_access(nk.current_subject(), tenant_id))
);
CREATE POLICY site_write ON nk.sites FOR ALL
USING (tenant_id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), tenant_id))
WITH CHECK (tenant_id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), tenant_id));

CREATE POLICY identity_read ON nk.user_identities FOR SELECT
USING (
    nk.is_platform_path(current_user, nk.current_subject()) OR
    external_subject = nk.current_subject() OR
    nk.visible_identity(nk.current_subject(), id)
);

CREATE POLICY membership_read ON nk.memberships FOR SELECT
USING (
    nk.is_platform_path(current_user, nk.current_subject()) OR
    user_identity_id = (SELECT id FROM nk.user_identities WHERE external_subject = nk.current_subject()) OR
    (tenant_id = nk.current_tenant_id() AND nk.has_customer_access(nk.current_subject(), tenant_id)) OR
    (service_provider_id = nk.current_provider_id() AND nk.has_provider_access(nk.current_subject(), service_provider_id))
);
CREATE POLICY membership_write ON nk.memberships FOR ALL
USING (
    (tenant_id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), tenant_id)) OR
    (service_provider_id = nk.current_provider_id() AND nk.can_manage_provider(nk.current_subject(), service_provider_id))
)
WITH CHECK (
    (tenant_id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), tenant_id)) OR
    (service_provider_id = nk.current_provider_id() AND nk.can_manage_provider(nk.current_subject(), service_provider_id))
);

CREATE POLICY role_assignment_read ON nk.role_assignments FOR SELECT
USING (EXISTS (SELECT 1 FROM nk.memberships m WHERE m.id = membership_id));
CREATE POLICY role_assignment_write ON nk.role_assignments FOR ALL
USING (EXISTS (
    SELECT 1 FROM nk.memberships m WHERE m.id = membership_id AND (
        (m.tenant_id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), m.tenant_id)) OR
        (m.service_provider_id = nk.current_provider_id() AND nk.can_manage_provider(nk.current_subject(), m.service_provider_id))
    )
))
WITH CHECK (EXISTS (
    SELECT 1 FROM nk.memberships m WHERE m.id = membership_id AND (
        (m.tenant_id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), m.tenant_id)) OR
        (m.service_provider_id = nk.current_provider_id() AND nk.can_manage_provider(nk.current_subject(), m.service_provider_id))
    )
));

CREATE POLICY audit_read ON nk.audit_events FOR SELECT
USING (
    nk.is_platform_path(current_user, nk.current_subject()) OR
    (tenant_id = nk.current_tenant_id() AND nk.has_customer_access(nk.current_subject(), tenant_id)) OR
    (provider_id = nk.current_provider_id() AND nk.has_provider_access(nk.current_subject(), provider_id))
);
CREATE POLICY idempotency_read ON nk.idempotency_records FOR SELECT
USING (tenant_id = nk.current_tenant_id() AND nk.has_customer_access(nk.current_subject(), tenant_id));
CREATE POLICY idempotency_write ON nk.idempotency_records FOR INSERT
WITH CHECK (tenant_id = nk.current_tenant_id() AND nk.can_manage_customer(nk.current_subject(), tenant_id));

REVOKE ALL ON ALL TABLES IN SCHEMA nk FROM PUBLIC;
GRANT SELECT ON nk.platforms TO nk_platform_app;
GRANT SELECT ON nk.service_providers, nk.customers, nk.sites, nk.user_identities, nk.memberships, nk.role_assignments, nk.audit_events, nk.idempotency_records TO nk_app, nk_platform_app;
GRANT INSERT, UPDATE ON nk.sites, nk.memberships, nk.role_assignments TO nk_app;
GRANT INSERT ON nk.idempotency_records TO nk_app;

REVOKE ALL ON FUNCTION nk.is_platform_administrator(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.roles_for_provider(text, uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.roles_for_customer(text, uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.has_provider_access(text, uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.has_customer_access(text, uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.can_manage_provider(text, uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.can_manage_customer(text, uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.is_platform_path(name, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.visible_identity(text, uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.identity_id_for_subject(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.accessible_service_providers(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.accessible_customers(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.append_audit_event(text, uuid, uuid, text, text, uuid, text, text, jsonb) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION nk.is_platform_administrator(text) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.roles_for_provider(text, uuid) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.roles_for_customer(text, uuid) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.has_provider_access(text, uuid) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.has_customer_access(text, uuid) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.can_manage_provider(text, uuid) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.can_manage_customer(text, uuid) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.is_platform_path(name, text) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.visible_identity(text, uuid) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.identity_id_for_subject(text) TO nk_app, nk_platform_app, nk_audit_writer;
GRANT EXECUTE ON FUNCTION nk.accessible_service_providers(text) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.accessible_customers(text) TO nk_app, nk_platform_app;
GRANT EXECUTE ON FUNCTION nk.append_audit_event(text, uuid, uuid, text, text, uuid, text, text, jsonb) TO nk_app, nk_platform_app, nk_audit_writer;
