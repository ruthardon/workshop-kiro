-- 001_init.sql: esquema base (customers, processed_transactions) y datos semilla.
-- Idempotente: seguro de reaplicar. Reversion: rollback/001_init.down.sql

CREATE TABLE IF NOT EXISTS customers (
    customer_id VARCHAR(20)  PRIMARY KEY,
    name        VARCHAR(100) NOT NULL,
    status      VARCHAR(10)  NOT NULL CHECK (status IN ('ACTIVE','VIP','BLOCKED'))
);

CREATE TABLE IF NOT EXISTS processed_transactions (
    transaction_id  VARCHAR(40)   PRIMARY KEY,
    customer_id     VARCHAR(20)   NOT NULL,
    amount          NUMERIC(14,2) NOT NULL,
    currency        CHAR(3)       NOT NULL,
    commission      NUMERIC(14,2) NOT NULL,
    customer_status VARCHAR(10)   NOT NULL,
    processed_at    TIMESTAMPTZ   NOT NULL DEFAULT now()
);

-- 500 clientes: ~5% BLOCKED, ~15% VIP, resto ACTIVE (set-based, sin bucles)
INSERT INTO customers (customer_id, name, status)
SELECT 'C' || lpad(n::text, 4, '0'),
       'Cliente ' || n,
       CASE WHEN n % 20 = 0 THEN 'BLOCKED' WHEN n % 7 = 0 THEN 'VIP' ELSE 'ACTIVE' END
FROM generate_series(1, 500) AS n
ON CONFLICT (customer_id) DO NOTHING;
