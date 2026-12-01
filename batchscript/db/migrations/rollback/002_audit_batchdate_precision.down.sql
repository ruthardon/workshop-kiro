-- Reversion de 002_audit_batchdate_precision.sql
-- Aviso: volver a PK(transaction_id) falla si hay transaction_id repetidos entre fechas,
-- y NUMERIC(14,2) redondea/falla si hay valores fuera de rango o con mas de 2 decimales.

DROP INDEX IF EXISTS ix_processed_transactions_customer_id;
DROP INDEX IF EXISTS ix_processed_transactions_batch_date;

ALTER TABLE processed_transactions
    DROP CONSTRAINT IF EXISTS fk_processed_transactions_customer;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conrelid = 'processed_transactions'::regclass
          AND contype = 'p'
          AND array_length(conkey, 1) > 1
    ) THEN
        ALTER TABLE processed_transactions DROP CONSTRAINT processed_transactions_pkey;
        ALTER TABLE processed_transactions
            ADD CONSTRAINT processed_transactions_pkey PRIMARY KEY (transaction_id);
    END IF;
END
$$;

ALTER TABLE processed_transactions DROP COLUMN IF EXISTS batch_date;

ALTER TABLE processed_transactions
    ALTER COLUMN amount     TYPE NUMERIC(14,2),
    ALTER COLUMN commission TYPE NUMERIC(14,2);

ALTER TABLE processed_transactions
    DROP COLUMN IF EXISTS "CreatedAt",
    DROP COLUMN IF EXISTS "CreatedBy",
    DROP COLUMN IF EXISTS "UpdatedAt",
    DROP COLUMN IF EXISTS "UpdatedBy",
    DROP COLUMN IF EXISTS "IsDeleted";

ALTER TABLE customers
    DROP COLUMN IF EXISTS "CreatedAt",
    DROP COLUMN IF EXISTS "CreatedBy",
    DROP COLUMN IF EXISTS "UpdatedAt",
    DROP COLUMN IF EXISTS "UpdatedBy",
    DROP COLUMN IF EXISTS "IsDeleted";
