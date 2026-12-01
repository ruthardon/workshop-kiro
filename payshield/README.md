# PayShield

Gestión de liquidaciones de comercios, monitoreo de transacciones y auditoría de rechazos (DLQ).
Cumple los estándares de `workshop-kiro/.kiro/steering/` (PCI DSS v4.0, SQL, .NET 8, Angular).

```
database/   schema.sql, seed.sql (30 registros), rollback.sql
backend/    PayShield.Api (.NET 8, Minimal APIs + Dapper + Npgsql)
frontend/   Angular (standalone, OnPush, Signals)
```

## Ejecución local

1. Base de datos (crea el esquema y los datos de prueba al primer arranque):
   ```bash
   cp .env.example .env          # edite POSTGRES_PASSWORD
   docker compose --env-file .env up -d
   ```
2. API (puerto 5080). La cadena de conexión va en user-secrets, nunca en el repositorio:
   ```bash
   cd backend/PayShield.Api
   dotnet user-secrets set "ConnectionStrings:PayShield" "Host=localhost;Port=<POSTGRES_PORT>;Database=payshield;Username=payshield;Password=<POSTGRES_PASSWORD>"
   dotnet run --launch-profile http
   ```
   En producción use `SSL Mode=VerifyFull` (TLS 1.2+) y un gestor de secretos.
3. Frontend (puerto 4200, proxy `/api` hacia 5080):
   ```bash
   cd frontend && npm install && npm start
   ```

## Pantallas

- **Cierre del día** (`/cierre`, inicio): eliges un día y sigues tres pasos sobre su lote: 1) recuperar rechazos, 2) revisar transacciones por comercio, 3) aprobar. Un lote aprobado queda en solo lectura.
- **Dashboard y Lotes**, **Transacciones** y **Rechazos DLQ**: vistas de consulta global de cada tabla.

## API

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/api/dashboard/kpis` | Volumen liquidado, comisiones, tasa de rechazo (0 a 1), comercios activos |
| GET | `/api/merchants` | Comercios activos con volumen del día (UTC) |
| GET | `/api/batches?from&to&status&page&pageSize` | Lotes paginados |
| POST | `/api/batches/{batchId}/approve` | `Pending` → `Approved` + auditoría. 404 si no existe, 409 si no está `Pending` |
| GET | `/api/transactions?merchantId&batchId&panHash&maskedPan&page&pageSize` | Transacciones paginadas |
| GET | `/api/transactions/failed?batchId&page&pageSize` | Rechazos pendientes de la DLQ (opcionalmente de un lote) |
| POST | `/api/transactions/failed/{failedId}/retry` | Reproceso. 200 con `succeeded` true/false; 404; 409 si ya está resuelto |

Todas devuelven y aceptan `X-Correlation-Id` (GUID). Los errores son `ProblemDetails` con `correlationId`.

## Decisiones y supuestos

- **Reproceso válido** cuando: el código de error no es permanente (`Dlq:NonRetryableErrorCodes`), `RetryCount < Dlq:MaxRetries`, el lote está `Pending` o `Completed`, el comercio está `Active` y no supera `MaxDailyLimit` con el volumen del día. Si falla, se incrementa `RetryCount`, se actualiza `ErrorDetail` y se audita `FailedTransactionRetryRejected`.
- **Idempotencia:** `transactions.IdempotencyKey` (única). El reproceso usa `DLQ-{FailedId}`.
- **Columnas añadidas** a lo pedido: `failed_transactions.PanHash` y `Currency` (necesarias para mover el registro a `transactions`), y `transactions.IdempotencyKey`.
- **Aprobación:** solo lotes `Pending`, como indica la vista de lotes.
- **PanHash:** la API nunca lo devuelve; se usa solo como filtro. La UI también acepta PAN enmascarado y rechaza números de tarjeta completos sin enviarlos.
- **Tasa de rechazo:** rechazos pendientes / (transacciones + rechazos pendientes).
- **Autenticación:** no se pidió. `PerformedBy` toma `User.Identity.Name` o `anonymous`. Al agregar Bearer, el interceptor de token va junto a los existentes.
- `audit_logs` bloquea UPDATE, DELETE y TRUNCATE con triggers.
- Los PanHash del seed son HMAC de PAN ficticios con una llave descartable.
