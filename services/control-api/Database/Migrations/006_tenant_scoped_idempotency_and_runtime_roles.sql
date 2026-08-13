ALTER ROLE nk_app WITH NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
ALTER ROLE nk_platform_app WITH NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
ALTER ROLE nk_audit_writer WITH NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;

ALTER TABLE nk.idempotency_records
    DROP CONSTRAINT idempotency_records_pkey,
    ADD CONSTRAINT idempotency_records_pkey PRIMARY KEY (tenant_id, operation, idempotency_key),
    DROP CONSTRAINT idempotency_records_idempotency_key_check,
    ADD CONSTRAINT idempotency_key_length
        CHECK (char_length(idempotency_key) BETWEEN 32 AND 128) NOT VALID;

CREATE INDEX idempotency_records_tenant_created_idx
    ON nk.idempotency_records (tenant_id, created_at);

COMMENT ON CONSTRAINT idempotency_records_pkey ON nk.idempotency_records IS
    'Intermediate forward migration; the final tenant-local operation-bound key is established by migration 007.';

COMMENT ON CONSTRAINT idempotency_key_length ON nk.idempotency_records IS
    'Grandfathers valid Stage 1 rows below 32 characters while rejecting every new or updated low-entropy key.';
