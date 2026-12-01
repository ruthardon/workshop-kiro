-- =============================================================================
-- PayShield | Datos de prueba (30 registros): 5 comercios, 4 lotes, 14 transacciones,
-- 5 rechazos DLQ y 2 eventos de auditoría. Solo para bases de desarrollo vacías.
-- Los PAN son ficticios: solo se guardan el PAN enmascarado y su HMAC-SHA256 de
-- prueba, calculado con una llave descartable que no se conserva. Sin CVV.
-- Las fechas son relativas a hoy (UTC) para que el dashboard siempre tenga datos.
-- =============================================================================
BEGIN;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM merchants) THEN
        RAISE EXCEPTION 'seed.sql solo se aplica sobre una base vacía';
    END IF;
END $$;

CREATE TEMP TABLE seed_ctx ON COMMIT DROP AS
SELECT (date_trunc('day', now() AT TIME ZONE 'UTC') AT TIME ZONE 'UTC') AS today;

CREATE TEMP TABLE seed_cards (Alias TEXT, MaskedPan TEXT, PanHash TEXT) ON COMMIT DROP;
INSERT INTO seed_cards (Alias, MaskedPan, PanHash) VALUES
    ('c1',  '453201******9105', '1d2d7fc60eb2b98c54166ae5537a462812e2135bb8694e4e4c546f42b2bbaa75'),
    ('c2',  '521234******9256', 'f833d5bda0b25f47440f6a4a4f499fc017a416f6a36438839c6c929fdad4ce89'),
    ('c3',  '403000******0875', '7157069d51219c9807dd604928c2cd53d3bb542401ece0ce6b3974fbfa622c12'),
    ('c4',  '545454******5812', 'cc7564a3abf51923a26ecbf4b6ebd5569edac0193ba44682e49d890f28f5debe'),
    ('c5',  '453201******8390', '736459d80563b59fe2e17089c5287f1e89e538d67b31b35ddc77c5dea936e791'),
    ('c6',  '545454******5584', '2bf908a97921d97bbd4f4017508d901e37f6ecb9dab03f0d4083651cf0bcb0d2'),
    ('c7',  '545454******0379', '57b4469048c7fed45500f6b626179ca92e1be9204a64e4d3ec4ec2a4753558d9'),
    ('c8',  '476173******3350', 'a011fb0dde7962a0b4240b59f6882d2abc669ca80f71d2739e4ca7a64cc2b367'),
    ('c9',  '453201******1057', 'c3bc011be2a656aa73df44e516df803d8601af48e573b4203ad98b2c0742eb03'),
    ('c10', '476173******8869', 'b0c0006186765aae6d7a88c043790e6b71cfd3bdda732eab57f3997053670cb5');

-- 1-5. merchants ---------------------------------------------------------------
INSERT INTO merchants (BusinessName, TaxId, CommissionRate, Status, MaxDailyLimit, CreatedBy) VALUES
    ('Supermercados La Cadena SRL',        '101820451', 0.0250, 'Active',    5000000.0000, 'seed'),
    ('Farmacia Carol Hnos. SRL',           '130456789', 0.0300, 'Active',    1500000.0000, 'seed'),
    ('Estaciones de Servicio Isla SA',     '401234567', 0.0200, 'Active',    3000000.0000, 'seed'),
    ('Electrodomésticos Metro SRL',        '101556677', 0.0350, 'Active',    2000000.0000, 'seed'),
    ('Restaurante El Conuco EIRL',         '131998877', 0.0300, 'Suspended',  500000.0000, 'seed');

-- 6-9. settlement_batches (los totales se calculan por conjuntos más abajo) ----------
INSERT INTO settlement_batches (BatchDate, Status, CreatedBy)
SELECT c.today - (v.DayOffset * INTERVAL '1 day'), v.Status, 'seed'
FROM seed_ctx c
CROSS JOIN (VALUES (3, 'Failed'), (2, 'Approved'), (1, 'Completed'), (0, 'Pending')) AS v (DayOffset, Status)
ORDER BY v.DayOffset DESC;

-- 10-23. transactions ---------------------------------------------------------------
-- Comisión = ROUND(bruto * tasa, 4); neto = bruto - comisión.
INSERT INTO transactions (BatchId, MerchantId, MaskedPan, PanHash, GrossAmount, CommissionAmount,
                          NetAmount, Currency, ProcessedAt, IdempotencyKey, CreatedBy)
SELECT b.BatchId, m.MerchantId, k.MaskedPan, k.PanHash, t.Gross,
       ROUND(t.Gross * m.CommissionRate, 4),
       t.Gross - ROUND(t.Gross * m.CommissionRate, 4),
       'DOP',
       c.today - (t.DayOffset * INTERVAL '1 day') + t.AtTime,
       t.IdemKey, 'seed'
FROM seed_ctx c
CROSS JOIN (VALUES
    (3, '101820451', 'c1',  12500.0000, TIME '09:15', 'SEED-TX-01'),
    (3, '130456789', 'c2',    850.5000, TIME '10:02', 'SEED-TX-02'),
    (2, '101820451', 'c3',  45200.0000, TIME '08:40', 'SEED-TX-03'),
    (2, '401234567', 'c4',   3200.0000, TIME '11:25', 'SEED-TX-04'),
    (2, '101556677', 'c5',  78900.0000, TIME '13:10', 'SEED-TX-05'),
    (2, '130456789', 'c6',    640.2500, TIME '15:45', 'DLQ-1'),
    (1, '101820451', 'c7',  15750.0000, TIME '09:05', 'SEED-TX-07'),
    (1, '401234567', 'c8',   2800.0000, TIME '12:30', 'SEED-TX-08'),
    (1, '101556677', 'c9', 125000.0000, TIME '14:20', 'SEED-TX-09'),
    (1, '130456789', 'c2',    480.7500, TIME '16:55', 'SEED-TX-10'),
    (0, '101820451', 'c10', 33400.0000, TIME '07:50', 'SEED-TX-11'),
    (0, '401234567', 'c4',   4100.0000, TIME '08:15', 'SEED-TX-12'),
    (0, '101556677', 'c1',  56000.0000, TIME '09:30', 'SEED-TX-13'),
    (0, '130456789', 'c7',   1250.0000, TIME '10:10', 'SEED-TX-14')
) AS t (DayOffset, TaxId, Card, Gross, AtTime, IdemKey)
JOIN merchants m          ON m.TaxId = t.TaxId
JOIN seed_cards k         ON k.Alias = t.Card
JOIN settlement_batches b ON b.BatchDate = c.today - (t.DayOffset * INTERVAL '1 day')
ORDER BY t.IdemKey;

-- 24-28. failed_transactions (DLQ) --------------------------------------------------
INSERT INTO failed_transactions (BatchId, MerchantId, MaskedPan, PanHash, AttemptedAmount, Currency,
                                 ErrorCode, ErrorDetail, RetryCount, IsResolved, CreatedBy)
SELECT b.BatchId, m.MerchantId, k.MaskedPan, k.PanHash, f.Amount, 'DOP',
       f.ErrorCode, f.ErrorDetail, f.RetryCount, f.IsResolved, 'seed'
FROM seed_ctx c
CROSS JOIN (VALUES
    (0, '101820451', 'c2',   8900.0000, 'ISSUER_TIMEOUT',    'Timeout del emisor tras 30 s sin respuesta',                 1, FALSE),
    (0, '401234567', 'c5',   2350.0000, 'INSUFFICIENT_FUNDS','Fondos insuficientes reportados por el emisor (cod. 51)',    0, FALSE),
    (0, '101556677', 'c6',  15200.0000, 'NETWORK_ERROR',     'Conexión interrumpida con la red de autorización',           0, FALSE),
    (1, '131998877', 'c8',   4300.0000, 'MERCHANT_SUSPENDED','Comercio suspendido al momento de la liquidación',           2, FALSE),
    (2, '130456789', 'c6',    640.2500, 'ISSUER_TIMEOUT',    'Timeout del emisor tras 30 s sin respuesta',                 1, TRUE)
) AS f (DayOffset, TaxId, Card, Amount, ErrorCode, ErrorDetail, RetryCount, IsResolved)
JOIN merchants m          ON m.TaxId = f.TaxId
JOIN seed_cards k         ON k.Alias = f.Card
JOIN settlement_batches b ON b.BatchDate = c.today - (f.DayOffset * INTERVAL '1 day')
ORDER BY f.IsResolved DESC, f.Amount;

-- Totales de cabecera: UPDATE ... FROM por conjuntos, sin bucles.
UPDATE settlement_batches b
SET TotalTransactions     = s.Cnt,
    TotalGrossAmount      = s.Gross,
    TotalCommissionAmount = s.Commission,
    UpdatedAt             = now(),
    UpdatedBy             = 'seed'
FROM (SELECT BatchId, COUNT(*)::int AS Cnt, SUM(GrossAmount) AS Gross, SUM(CommissionAmount) AS Commission
      FROM transactions WHERE IsDeleted = FALSE GROUP BY BatchId) s
WHERE b.BatchId = s.BatchId;

-- 29-30. audit_logs ----------------------------------------------------------------
INSERT INTO audit_logs (CorrelationId, EntityName, EntityId, Action, PerformedBy, TimestampUtc, CreatedBy)
SELECT v.CorrelationId::uuid, v.EntityName, v.EntityId, v.Action, v.PerformedBy,
       c.today - (v.DayOffset * INTERVAL '1 day') + v.AtTime, 'seed'
FROM seed_ctx c
CROSS JOIN (VALUES
    (2, '5b0c1d58-6c1b-4a8e-9a3b-0f2a7d9e4c11', 'SettlementBatch',   (SELECT BatchId::text FROM settlement_batches
                                                                       WHERE BatchDate = (SELECT today - INTERVAL '2 day' FROM seed_ctx)),
        'BatchApproved',            'maria.gomez', TIME '18:05'),
    (2, '9e7a3f10-2d44-4c7b-8f51-6a1b0c3d5e22', 'FailedTransaction', (SELECT FailedId::text FROM failed_transactions WHERE IsResolved = TRUE),
        'FailedTransactionRetried', 'jperez',      TIME '15:50')
) AS v (DayOffset, CorrelationId, EntityName, EntityId, Action, PerformedBy, AtTime)
ORDER BY v.AtTime;

COMMIT;
