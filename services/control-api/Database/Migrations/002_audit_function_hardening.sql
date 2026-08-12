CREATE OR REPLACE FUNCTION nk.set_audit_integrity_hash()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    NEW.integrity_hash := encode(public.digest(
        concat_ws('|', NEW.id::text, NEW.occurred_at::text, NEW.actor_subject, COALESCE(NEW.tenant_id::text, ''),
            COALESCE(NEW.provider_id::text, ''), NEW.action, NEW.resource_type, COALESCE(NEW.resource_id::text, ''),
            NEW.outcome, NEW.correlation_id, NEW.metadata::text), 'sha256'), 'hex');
    RETURN NEW;
END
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
    IF nk.current_subject() IS DISTINCT FROM p_actor_subject THEN
        RAISE EXCEPTION 'audit actor context mismatch' USING ERRCODE = '42501';
    END IF;
    IF nk.current_tenant_id() IS DISTINCT FROM p_tenant_id THEN
        RAISE EXCEPTION 'audit tenant context mismatch' USING ERRCODE = '42501';
    END IF;
    IF nk.current_provider_id() IS DISTINCT FROM p_provider_id THEN
        RAISE EXCEPTION 'audit provider context mismatch' USING ERRCODE = '42501';
    END IF;
    IF NULLIF(current_setting('nk.correlation_id', true), '') IS DISTINCT FROM p_correlation_id THEN
        RAISE EXCEPTION 'audit correlation context mismatch' USING ERRCODE = '42501';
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
