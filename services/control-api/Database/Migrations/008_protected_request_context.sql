CREATE TABLE nk.request_context_credentials (
    singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
    secret_digest bytea NOT NULL CHECK (octet_length(secret_digest) = 32)
);

CREATE TABLE nk.request_contexts (
    backend_pid integer PRIMARY KEY,
    transaction_id bigint NOT NULL,
    subject text NOT NULL CHECK (char_length(subject) BETWEEN 1 AND 200),
    tenant_id uuid,
    provider_id uuid,
    correlation_id text NOT NULL CHECK (char_length(correlation_id) <= 64)
);

REVOKE ALL ON nk.request_context_credentials FROM PUBLIC, nk_app, nk_platform_app, nk_audit_writer;
REVOKE ALL ON nk.request_contexts FROM PUBLIC, nk_app, nk_platform_app, nk_audit_writer;

CREATE OR REPLACE FUNCTION nk.establish_request_context(
    p_capability text,
    p_subject text,
    p_tenant_id uuid,
    p_provider_id uuid,
    p_correlation_id text)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF char_length(p_subject) NOT BETWEEN 1 AND 200 OR
       char_length(p_correlation_id) > 64 OR
       NOT EXISTS (
           SELECT 1
           FROM nk.request_context_credentials credential
           WHERE credential.singleton
             AND credential.secret_digest = public.digest(convert_to(p_capability, 'UTF8'), 'sha256')
       ) THEN
        RAISE EXCEPTION 'request context authentication failed' USING ERRCODE = '42501';
    END IF;

    INSERT INTO nk.request_contexts (
        backend_pid, transaction_id, subject, tenant_id, provider_id, correlation_id)
    VALUES (
        pg_backend_pid(), txid_current(), p_subject, p_tenant_id, p_provider_id,
        COALESCE(p_correlation_id, ''))
    ON CONFLICT (backend_pid) DO UPDATE SET
        transaction_id = EXCLUDED.transaction_id,
        subject = EXCLUDED.subject,
        tenant_id = EXCLUDED.tenant_id,
        provider_id = EXCLUDED.provider_id,
        correlation_id = EXCLUDED.correlation_id;
END
$$;

CREATE OR REPLACE FUNCTION nk.current_subject()
RETURNS text
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT context.subject
    FROM nk.request_contexts context
    WHERE context.backend_pid = pg_backend_pid()
      AND context.transaction_id = txid_current()
$$;

CREATE OR REPLACE FUNCTION nk.current_tenant_id()
RETURNS uuid
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT context.tenant_id
    FROM nk.request_contexts context
    WHERE context.backend_pid = pg_backend_pid()
      AND context.transaction_id = txid_current()
$$;

CREATE OR REPLACE FUNCTION nk.current_provider_id()
RETURNS uuid
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT context.provider_id
    FROM nk.request_contexts context
    WHERE context.backend_pid = pg_backend_pid()
      AND context.transaction_id = txid_current()
$$;

CREATE OR REPLACE FUNCTION nk.current_correlation_id()
RETURNS text
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT context.correlation_id
    FROM nk.request_contexts context
    WHERE context.backend_pid = pg_backend_pid()
      AND context.transaction_id = txid_current()
$$;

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
SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_event_id uuid;
BEGIN
    IF nk.current_subject() IS DISTINCT FROM p_actor_subject OR
       nk.current_tenant_id() IS DISTINCT FROM p_tenant_id OR
       nk.current_provider_id() IS DISTINCT FROM p_provider_id OR
       nk.current_correlation_id() IS DISTINCT FROM p_correlation_id THEN
        RAISE EXCEPTION 'audit event does not match transaction context' USING ERRCODE = '42501';
    END IF;

    INSERT INTO nk.audit_events (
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

REVOKE ALL ON FUNCTION nk.establish_request_context(text, text, uuid, uuid, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.current_subject() FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.current_tenant_id() FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.current_provider_id() FROM PUBLIC;
REVOKE ALL ON FUNCTION nk.current_correlation_id() FROM PUBLIC;

GRANT EXECUTE ON FUNCTION nk.establish_request_context(text, text, uuid, uuid, text) TO nk_app, nk_platform_app, nk_audit_writer;
GRANT EXECUTE ON FUNCTION nk.current_subject() TO nk_app, nk_platform_app, nk_audit_writer;
GRANT EXECUTE ON FUNCTION nk.current_tenant_id() TO nk_app, nk_platform_app, nk_audit_writer;
GRANT EXECUTE ON FUNCTION nk.current_provider_id() TO nk_app, nk_platform_app, nk_audit_writer;
GRANT EXECUTE ON FUNCTION nk.current_correlation_id() TO nk_app, nk_platform_app, nk_audit_writer;
