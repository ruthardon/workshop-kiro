-- 002_audit_batchdate_precision.sql
-- Req 7.1, 7.2, 7.3, 7.5, 7.6. Idempotente. Reversion: rollback/002_audit_batchdate_precision.down.sql

-- Columnas de auditoria (marcas de tiempo TIMESTAMPTZ; now() se almacena en UTC)
ALTER TABLE customers
    ADD COLUMN IF NOT EXISTS "CreatedAt" TIMESTAMPTZ  NOT NULL DEFAULT (now() AT TIME ZONE 'UTC'),
    ADD COLUMN IF NOT EXISTS "CreatedBy" VARCHAR(100) NOT NULL DEFAULT 'system',
    ADD COLUMN IF NOT EXISTS "UpdatedAt" TIMESTAMPTZ  NULL,
    ADD COLUMN IF NOT EXISTS "UpdatedBy" VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS "IsDeleted" BOOLEAN      NOT NULL DEFAULT FALSE;

ALTER TABLE processed_transactions
    ADD COLUMN IF NOT EXISTS "CreatedAt" TIMESTAMPTZ  NOT NULL DEFAULT (now() AT TIME ZONE 'UTC'),
    ADD COLUMN IF NOT EXISTS "CreatedBy" VARCHAR(100) NOT NULL DEFAULT 'system',
    ADD COLUMN IF NOT EXISTS "UpdatedAt" TIMESTAMPTZ  NULL,
    ADD COLUMN IF NOT EXISTS "UpdatedBy" VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS "IsDeleted" BOOLEAN      NOT NULL DEFAULT FALSE;

-- Precision monetaria (7.1); repetir el ALTER TYPE no cambia el esquema
ALTER TABLE processed_transactions
    ALTER COLUMN amount     TYPE NUMERIC(19,4),
    ALTER COLUMN commission TYPE NUMERIC(19,4);

-- batch_date DATE NOT NULL (7.2): se agrega nullable, se rellena y se fuerza NOT NULL
ALTER TABLE processed_transactions
    ADD COLUMN IF NOT EXISTS batch_date DATE;

UPDATE processed_transactions
SET batch_date = (processed_at AT TIME ZONE 'UTC')::date
WHERE batch_date IS NULL;

ALTER TABLE processed_transactions
    ALTER COLUMN batch_date SET NOT NULL;

-- Clave primaria compuesta (transaction_id, batch_date) (7.2)
DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conrelid = 'processed_transactions'::regclass
          AND contype = 'p'
          AND array_length(conkey, 1) = 1
    ) THEN
        ALTER TABLE processed_transactions DROP CONSTRAINT processed_transactions_pkey;
    END IF;

    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conrelid = 'processed_transactions'::regclass
          AND contype = 'p'
    ) THEN
        ALTER TABLE processed_transactions
            ADD CONSTRAINT processed_transactions_pkey PRIMARY KEY (transaction_id, batch_date);
    END IF;
END
$$;

-- Clave foranea con ON DELETE NO ACTION (7.5)
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conrelid = 'processed_transactions'::regclass
          AND conname = 'fk_processed_transactions_customer'
    ) THEN
        ALTER TABLE processed_transactions
            ADD CONSTRAINT fk_processed_transactions_customer
            FOREIGN KEY (customer_id) REFERENCES customers (customer_id)
            ON DELETE NO ACTION;
    END IF;
END
$$;

-- Indices (7.6)
CREATE INDEX IF NOT EXISTS ix_processed_transactions_batch_date
    ON processed_transactions (batch_date);
CREATE INDEX IF NOT EXISTS ix_processed_transactions_customer_id
    ON processed_transactions (customer_id);
