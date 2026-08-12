ALTER TABLE nk.idempotency_records
    ADD COLUMN actor_subject text,
    ADD COLUMN request_digest text;

UPDATE nk.idempotency_records
SET actor_subject = 'legacy-unbound',
    request_digest = repeat('0', 64)
WHERE actor_subject IS NULL OR request_digest IS NULL;

ALTER TABLE nk.idempotency_records
    ALTER COLUMN actor_subject SET NOT NULL,
    ALTER COLUMN request_digest SET NOT NULL,
    ADD CONSTRAINT idempotency_actor_subject_length
        CHECK (char_length(actor_subject) BETWEEN 1 AND 200),
    ADD CONSTRAINT idempotency_request_digest_format
        CHECK (request_digest ~ '^[0-9a-f]{64}$');
