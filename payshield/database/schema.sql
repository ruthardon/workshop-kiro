-- =============================================================================
-- PayShield | Esquema PostgreSQL 14+
-- Estándares: .kiro/steering/sql-database.md y pci-security.md
--   * Montos y tasas: NUMERIC(19,4). Fechas: TIMESTAMPTZ (UTC).
--   * Auditoría en todas las tablas: CreatedAt/By, UpdatedAt/By, IsDeleted.
--   * FK con ON DELETE NO ACTION explícito.
--   * PAN nunca en claro: MaskedPan (6 primeros + 4 últimos) y PanHash (HMAC-SHA256).
--   * Prohibido almacenar CVV/CVC/CID, banda magnética o PIN.
-- Idempotente: se puede ejecutar varias veces. Reversión: database/rollback.sql.
-- Los identificadores sin comillas se almacenan en minúsculas; Dapper los mapea
-- a propiedades PascalCase sin distinguir mayúsculas.
-- =============================================================================
BEGIN;

-- -----------------------------------------------------------------------------
-- merchants: catálogo de comercios afiliados
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS merchants (
    MerchantId      BIGINT GENERATED ALWAYS AS IDENTITY,
    BusinessName    VARCHAR(200)  NOT NULL,
    TaxId           VARCHAR(20)   NOT NULL,
    CommissionRate  NUMERIC(19,4) NOT NULL,
    Status          VARCHAR(20)   NOT NULL DEFAULT 'Active',
    MaxDailyLimit   NUMERIC(19,4) NOT NULL,
    CreatedAt       TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CreatedBy       VARCHAR(100)  NOT NULL DEFAULT 'system',
    UpdatedAt       TIMESTAMPTZ   NULL,
    UpdatedBy       VARCHAR(100)  NULL,
    IsDeleted       BOOLEAN       NOT NULL DEFAULT FALSE,
    CONSTRAINT pk_merchants PRIMARY KEY (MerchantId),
    CONSTRAINT ck_merchants_rate   CHECK (CommissionRate >= 0 AND CommissionRate <= 1),
    CONSTRAINT ck_merchants_limit  CHECK (MaxDailyLimit > 0),
    CONSTRAINT ck_merchants_status CHECK (Status IN ('Active', 'Suspended', 'Inactive'))
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_merchants_taxid
    ON merchants (TaxId) WHERE IsDeleted = FALSE;
CREATE INDEX IF NOT EXISTS ix_merchants_status
    ON merchants (Status) WHERE IsDeleted = FALSE;

-- -----------------------------------------------------------------------------
-- settlement_batches: cabecera de lotes diarios
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS settlement_batches (
    BatchId                BIGINT GENERATED ALWAYS AS IDENTITY,
    BatchDate              TIMESTAMPTZ   NOT NULL,
    TotalTransactions      INTEGER       NOT NULL DEFAULT 0,
    TotalGrossAmount       NUMERIC(19,4) NOT NULL DEFAULT 0,
    TotalCommissionAmount  NUMERIC(19,4) NOT NULL DEFAULT 0,
    Status                 VARCHAR(20)   NOT NULL DEFAULT 'Pending',
    CreatedAt              TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CreatedBy              VARCHAR(100)  NOT NULL DEFAULT 'system',
    UpdatedAt              TIMESTAMPTZ   NULL,
    UpdatedBy              VARCHAR(100)  NULL,
    IsDeleted              BOOLEAN       NOT NULL DEFAULT FALSE,
    CONSTRAINT pk_settlement_batches PRIMARY KEY (BatchId),
    CONSTRAINT ck_batches_status  CHECK (Status IN ('Pending', 'Completed', 'Approved', 'Failed')),
    CONSTRAINT ck_batches_totals  CHECK (TotalTransactions >= 0
                                         AND TotalGrossAmount >= 0
                                         AND TotalCommissionAmount >= 0)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_batches_batchdate
    ON settlement_batches (BatchDate) WHERE IsDeleted = FALSE;
CREATE INDEX IF NOT EXISTS ix_batches_status_date
    ON settlement_batches (Status, BatchDate DESC) WHERE IsDeleted = FALSE;

-- -----------------------------------------------------------------------------
-- transactions: transacciones aprobadas
-- IdempotencyKey evita duplicar una transacción en reintentos (DLQ o reproceso).
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS transactions (
    TransactionId     BIGINT GENERATED ALWAYS AS IDENTITY,
    BatchId           BIGINT        NOT NULL,
    MerchantId        BIGINT        NOT NULL,
    MaskedPan         VARCHAR(19)   NOT NULL,
    PanHash           VARCHAR(64)   NOT NULL,
    GrossAmount       NUMERIC(19,4) NOT NULL,
    CommissionAmount  NUMERIC(19,4) NOT NULL,
    NetAmount         NUMERIC(19,4) NOT NULL,
    Currency          CHAR(3)       NOT NULL DEFAULT 'DOP',
    ProcessedAt       TIMESTAMPTZ   NOT NULL,
    IdempotencyKey    VARCHAR(100)  NOT NULL,
    CreatedAt         TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CreatedBy         VARCHAR(100)  NOT NULL DEFAULT 'system',
    UpdatedAt         TIMESTAMPTZ   NULL,
    UpdatedBy         VARCHAR(100)  NULL,
    IsDeleted         BOOLEAN       NOT NULL DEFAULT FALSE,
    CONSTRAINT pk_transactions PRIMARY KEY (TransactionId),
    CONSTRAINT fk_transactions_batch    FOREIGN KEY (BatchId)
        REFERENCES settlement_batches (BatchId) ON DELETE NO ACTION,
    CONSTRAINT fk_transactions_merchant FOREIGN KEY (MerchantId)
        REFERENCES merchants (MerchantId) ON DELETE NO ACTION,
    CONSTRAINT ux_transactions_idempotency UNIQUE (IdempotencyKey),
    CONSTRAINT ck_transactions_maskedpan CHECK (MaskedPan ~ '^[0-9]{6}\*{4,9}[0-9]{4}$'),
    CONSTRAINT ck_transactions_panhash   CHECK (PanHash ~ '^[0-9a-f]{64}$'),
    CONSTRAINT ck_transactions_currency  CHECK (Currency ~ '^[A-Z]{3}$'),
    CONSTRAINT ck_transactions_amounts   CHECK (GrossAmount > 0
                                                AND CommissionAmount >= 0
                                                AND NetAmount = GrossAmount - CommissionAmount)
);

CREATE INDEX IF NOT EXISTS ix_transactions_batch
    ON transactions (BatchId);
CREATE INDEX IF NOT EXISTS ix_transactions_merchant_processed
    ON transactions (MerchantId, ProcessedAt DESC);
CREATE INDEX IF NOT EXISTS ix_transactions_panhash
    ON transactions (PanHash);
CREATE INDEX IF NOT EXISTS ix_transactions_maskedpan
    ON transactions (MaskedPan);

-- -----------------------------------------------------------------------------
-- failed_transactions: Dead Letter Queue del batch
-- PanHash y Currency se conservan para poder reprocesar sin pedir el PAN de nuevo.
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS failed_transactions (
    FailedId         BIGINT GENERATED ALWAYS AS IDENTITY,
    BatchId          BIGINT        NOT NULL,
    MerchantId       BIGINT        NOT NULL,
    MaskedPan        VARCHAR(19)   NOT NULL,
    PanHash          VARCHAR(64)   NOT NULL,
    AttemptedAmount  NUMERIC(19,4) NOT NULL,
    Currency         CHAR(3)       NOT NULL DEFAULT 'DOP',
    ErrorCode        VARCHAR(50)   NOT NULL,
    ErrorDetail      VARCHAR(500)  NOT NULL,
    RetryCount       INTEGER       NOT NULL DEFAULT 0,
    IsResolved       BOOLEAN       NOT NULL DEFAULT FALSE,
    CreatedAt        TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CreatedBy        VARCHAR(100)  NOT NULL DEFAULT 'system',
    UpdatedAt        TIMESTAMPTZ   NULL,
    UpdatedBy        VARCHAR(100)  NULL,
    IsDeleted        BOOLEAN       NOT NULL DEFAULT FALSE,
    CONSTRAINT pk_failed_transactions PRIMARY KEY (FailedId),
    CONSTRAINT fk_failed_batch    FOREIGN KEY (BatchId)
        REFERENCES settlement_batches (BatchId) ON DELETE NO ACTION,
    CONSTRAINT fk_failed_merchant FOREIGN KEY (MerchantId)
        REFERENCES merchants (MerchantId) ON DELETE NO ACTION,
    CONSTRAINT ck_failed_maskedpan CHECK (MaskedPan ~ '^[0-9]{6}\*{4,9}[0-9]{4}$'),
    CONSTRAINT ck_failed_panhash   CHECK (PanHash ~ '^[0-9a-f]{64}$'),
    CONSTRAINT ck_failed_currency  CHECK (Currency ~ '^[A-Z]{3}$'),
    CONSTRAINT ck_failed_amount    CHECK (AttemptedAmount > 0),
    CONSTRAINT ck_failed_retry     CHECK (RetryCount >= 0)
);

CREATE INDEX IF NOT EXISTS ix_failed_batch
    ON failed_transactions (BatchId);
CREATE INDEX IF NOT EXISTS ix_failed_merchant
    ON failed_transactions (MerchantId);
-- La consulta de la DLQ solo lee pendientes.
CREATE INDEX IF NOT EXISTS ix_failed_pending
    ON failed_transactions (CreatedAt DESC) WHERE IsResolved = FALSE AND IsDeleted = FALSE;

-- -----------------------------------------------------------------------------
-- audit_logs: bitácora inmutable (sin UPDATE, DELETE ni TRUNCATE)
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS audit_logs (
    AuditId        BIGINT GENERATED ALWAYS AS IDENTITY,
    CorrelationId  UUID         NOT NULL,
    EntityName     VARCHAR(100) NOT NULL,
    EntityId       VARCHAR(64)  NOT NULL,
    Action         VARCHAR(100) NOT NULL,
    PerformedBy    VARCHAR(100) NOT NULL,
    TimestampUtc   TIMESTAMPTZ  NOT NULL DEFAULT now(),
    CreatedAt      TIMESTAMPTZ  NOT NULL DEFAULT now(),
    CreatedBy      VARCHAR(100) NOT NULL DEFAULT 'system',
    UpdatedAt      TIMESTAMPTZ  NULL,
    UpdatedBy      VARCHAR(100) NULL,
    IsDeleted      BOOLEAN      NOT NULL DEFAULT FALSE,
    CONSTRAINT pk_audit_logs PRIMARY KEY (AuditId)
);

CREATE INDEX IF NOT EXISTS ix_audit_entity
    ON audit_logs (EntityName, EntityId, TimestampUtc DESC);
CREATE INDEX IF NOT EXISTS ix_audit_correlation
    ON audit_logs (CorrelationId);

CREATE OR REPLACE FUNCTION fn_audit_logs_immutable() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'audit_logs es inmutable: % no permitido', TG_OP
        USING ERRCODE = 'restrict_violation';
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS tr_audit_logs_no_update_delete ON audit_logs;
CREATE TRIGGER tr_audit_logs_no_update_delete
    BEFORE UPDATE OR DELETE ON audit_logs
    FOR EACH ROW EXECUTE FUNCTION fn_audit_logs_immutable();

DROP TRIGGER IF EXISTS tr_audit_logs_no_truncate ON audit_logs;
CREATE TRIGGER tr_audit_logs_no_truncate
    BEFORE TRUNCATE ON audit_logs
    FOR EACH STATEMENT EXECUTE FUNCTION fn_audit_logs_immutable();

COMMIT;
