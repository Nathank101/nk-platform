DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM nk.idempotency_records
        GROUP BY tenant_id, idempotency_key
        HAVING count(*) > 1
    ) THEN
        RAISE EXCEPTION 'ambiguous tenant-local idempotency bindings prevent migration'
            USING ERRCODE = '23505';
    END IF;
END
$$;

ALTER TABLE nk.idempotency_records
    DROP CONSTRAINT idempotency_records_pkey,
    ADD CONSTRAINT idempotency_records_pkey PRIMARY KEY (tenant_id, idempotency_key);

COMMENT ON CONSTRAINT idempotency_records_pkey ON nk.idempotency_records IS
    'Idempotency keys are isolated by authorised tenant; operation, actor and request digest bind reuse within that scope.';
