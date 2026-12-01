-- PayShield | Reversión de database/schema.sql. Destruye datos: úsese solo en entornos no productivos.
BEGIN;
DROP TABLE IF EXISTS audit_logs;
DROP FUNCTION IF EXISTS fn_audit_logs_immutable();
DROP TABLE IF EXISTS failed_transactions;
DROP TABLE IF EXISTS transactions;
DROP TABLE IF EXISTS settlement_batches;
DROP TABLE IF EXISTS merchants;
COMMIT;
