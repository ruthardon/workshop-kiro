-- Reversion de 003_failed_transactions.sql
DROP INDEX IF EXISTS ix_failed_transactions_correlation_id;
DROP INDEX IF EXISTS ix_failed_transactions_batch_date;
DROP TABLE IF EXISTS failed_transactions;
