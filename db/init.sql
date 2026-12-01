-- init.sql: solo ejecuta las migraciones versionadas de db/migrations (montadas en /migrations).
-- No define esquema propio: todo cambio de esquema va en un script numerado nuevo.
-- Se ejecuta una sola vez al crear el volumen; el servicio `migrate` de docker-compose
-- reaplica las migraciones (idempotentes) en cada arranque.
\set ON_ERROR_STOP on
\i /migrations/001_init.sql
\i /migrations/002_audit_batchdate_precision.sql
\i /migrations/003_failed_transactions.sql
