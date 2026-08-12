ALTER TABLE nk.idempotency_records
    ADD COLUMN result_code text;

UPDATE nk.idempotency_records
SET result_code = 'site.created'
WHERE result_code IS NULL;

ALTER TABLE nk.idempotency_records
    ALTER COLUMN result_code SET NOT NULL,
    ADD CONSTRAINT idempotency_result_code_length
        CHECK (char_length(result_code) BETWEEN 1 AND 100),
    DROP CONSTRAINT idempotency_records_pkey,
    ADD CONSTRAINT idempotency_records_pkey PRIMARY KEY (idempotency_key);

COMMENT ON COLUMN nk.idempotency_records.result_code IS
    'Stable sanitized result classification returned for an authorized matching replay.';

COMMENT ON CONSTRAINT idempotency_records_pkey ON nk.idempotency_records IS
    'A raw idempotency key has one global binding. Cross-tenant collisions return a generic conflict without exposing the existing binding.';
