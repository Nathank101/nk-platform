CREATE OR REPLACE FUNCTION nk.is_platform_administrator(p_subject text)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT p_subject IS NOT DISTINCT FROM nk.current_subject()
       AND EXISTS (
            SELECT 1
            FROM nk.user_identities u
            JOIN nk.memberships m ON m.user_identity_id = u.id
            JOIN nk.role_assignments r ON r.membership_id = m.id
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
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT DISTINCT r.role_key
    FROM nk.user_identities u
    JOIN nk.memberships m ON m.user_identity_id = u.id
    JOIN nk.role_assignments r ON r.membership_id = m.id
    WHERE p_subject IS NOT DISTINCT FROM nk.current_subject()
      AND u.external_subject = p_subject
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
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT DISTINCT roles.role_key
    FROM (
        SELECT r.role_key
        FROM nk.user_identities u
        JOIN nk.memberships m ON m.user_identity_id = u.id
        JOIN nk.role_assignments r ON r.membership_id = m.id
        WHERE p_subject IS NOT DISTINCT FROM nk.current_subject()
          AND u.external_subject = p_subject
          AND u.is_active
          AND m.is_active
          AND m.scope_type = 'customer'
          AND m.tenant_id = p_tenant_id
        UNION ALL
        SELECT r.role_key
        FROM nk.user_identities u
        JOIN nk.memberships m ON m.user_identity_id = u.id
        JOIN nk.role_assignments r ON r.membership_id = m.id
        JOIN nk.customers c ON c.service_provider_id = m.service_provider_id
        WHERE p_subject IS NOT DISTINCT FROM nk.current_subject()
          AND u.external_subject = p_subject
          AND u.is_active
          AND m.is_active
          AND m.scope_type = 'service_provider'
          AND c.id = p_tenant_id
    ) roles
$$;

CREATE OR REPLACE FUNCTION nk.visible_identity(p_subject text, p_identity_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT p_subject IS NOT DISTINCT FROM nk.current_subject()
       AND EXISTS (
            SELECT 1
            FROM nk.user_identities target
            WHERE target.id = p_identity_id
              AND (
                  target.external_subject = p_subject OR
                  EXISTS (
                      SELECT 1
                      FROM nk.memberships target_m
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
SET search_path = pg_catalog, pg_temp
AS $$
    SELECT id
    FROM nk.user_identities
    WHERE p_subject IS NOT DISTINCT FROM nk.current_subject()
      AND external_subject = p_subject
      AND is_active
$$;
