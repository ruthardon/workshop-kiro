-- 003_failed_transactions.sql
-- Req 7.3, 7.4. Solo identificadores y motivos: sin PAN ni SAD.
-- Idempotente. Reversion: rollback/003_failed_transactions.down.sql

CREATE TABLE IF NOT EXISTS failed_transactions (
    id             BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    transaction_id VARCHAR(40)  NULL,
    batch_date     DATE         NOT NULL,
    line_number    INTEGER      NOT NULL,
    reason         VARCHAR(100) NOT NULL,
    correlation_id VARCHAR(64)  NOT NULL,
    "CreatedAt"    TIMESTAMPTZ  NOT NULL DEFAULT (now() AT TIME ZONE 'UTC'),
    "CreatedBy"    VARCHAR(100) NOT NULL DEFAULT 'system',
    "UpdatedAt"    TIMESTAMPTZ  NULL,
    "UpdatedBy"    VARCHAR(100) NULL,
    "IsDeleted"    BOOLEAN      NOT NULL DEFAULT FALSE
);

CREATE INDEX IF NOT EXISTS ix_failed_transactions_batch_date
    ON failed_transactions (batch_date);
CREATE INDEX IF NOT EXISTS ix_failed_transactions_correlation_id
    ON failed_transactions (correlation_id);
