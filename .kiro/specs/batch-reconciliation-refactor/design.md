# Documento de Diseño

## Overview

El `BatchProcessor` actual (`workshop-kiro/src/BatchPagos/Program.cs`) es un único método `Main` síncrono que carga todo el CSV en memoria, abre una conexión PostgreSQL por fila para consultar y para insertar, bloquea hilos con `.Wait()`/`.Result`, simula latencia con `Thread.Sleep`, registra con `Console.WriteLine`, traga excepciones y contiene secretos en el código fuente.

Este diseño reemplaza esa implementación por un host genérico (.NET 8, `Microsoft.Extensions.Hosting`) con un pipeline productor-consumidor basado en `System.Threading.Channels`:

1. Un `ITransactionReader` lee el CSV por flujo (`StreamReader` + `IAsyncEnumerable<Transaccion>`) y publica en un `Channel<Transaccion>` acotado.
2. Un orquestador (`IBatchOrchestrator`) consume el canal con paralelismo acotado, valida, enriquece (usando un catálogo de clientes precargado una sola vez) y calcula la comisión.
3. Los resultados válidos se agrupan en lotes de `ChunkSize` registros y se persisten con `ITransactionRepository` en una única transacción corta por lote, usando `NpgsqlDataSource` e idempotencia por (`TransactionId`, `BatchDate`).
4. Tras confirmar cada lote, `IWebhookNotifier` notifica el lote al servicio externo con `IHttpClientFactory`, cabecera `X-Correlation-Id` y una política de reintentos con *Exponential Backoff + Jitter* para errores transitorios.
5. Las filas inválidas o fallidas (parseo, validación, cliente no habilitado, error de persistencia o de notificación) se envían a `failed_transactions` (Tabla_Errores) sin detener el lote.
6. Toda la cadena es `async/await` de extremo a extremo, propaga un `CancellationToken` ligado a `IHostApplicationLifetime` (`SIGTERM`/`Ctrl+C`), y al finalizar registra un `Resumen_Ejecucion` estructurado con `ILogger<T>`.

Fuera de alcance: cambiar las reglas de negocio de validación/comisión (se preservan igual) y la integración real con un broker distinto del webhook existente. El enmascaramiento y cifrado de PAN aplica solo si en el futuro se decide persistir un PAN; el CSV actual no contiene PAN, por lo que el Requirement 13.4 (cifrado AES-256 + HMAC) se diseña como componente reutilizable (`IPanProtector`) pero no se activa en el flujo actual de columnas (`transaction_id,customer_id,amount,currency,timestamp,merchant`).

## Architecture

### Vista de componentes y flujo de datos

```mermaid
flowchart LR
    subgraph Host["Generic Host (.NET 8)"]
        CSV[Archivo_Transacciones<br/>CSV] -->|StreamReader| Reader[ITransactionReader<br/>Lector_Streaming]
        Reader -->|Channel acotado<br/>ChannelCapacity| Orchestrator[IBatchOrchestrator]

        CustCache[(Catalogo_Clientes<br/>FrozenDictionary)] -.precarga única.-> Orchestrator

        Orchestrator -->|Transaccion| Validator[ITransactionValidator]
        Validator -->|válida| Enrich[Enriquecimiento<br/>+ ICommissionCalculator]
        Validator -->|inválida| ErrQueue[Tabla_Errores]
        Enrich -->|rechazo cliente| ErrQueue

        Enrich -->|lote de ChunkSize| Repo[ITransactionRepository]
        Repo -->|INSERT ... ON CONFLICT DO NOTHING<br/>1 transacción corta por lote| DB[(PostgreSQL)]
        Repo -->|fallo no transitorio| ErrQueue

        Repo -->|lote confirmado| Notifier[IWebhookNotifier<br/>+ Política de Resiliencia]
        Notifier -->|POST + X-Correlation-Id| Webhook[(Servicio externo)]
        Notifier -->|reintentos agotados| ErrQueue

        ErrQueue --> DB
    end

    Orchestrator --> Summary[Resumen_Ejecucion<br/>ILogger structured]
```

### Decisiones de arquitectura y justificación

| Decisión | Justificación |
|---|---|
| `System.Threading.Channels` en lugar de cargar todo en memoria | Requirement 1: desacopla lectura de procesamiento y acota memoria (`ChannelCapacity`), cumple el límite de 200 MB con 5.000 o 5.000.000 de filas. |
| Precarga de `Catalogo_Clientes` en `FrozenDictionary<string,string>` | Requirement 4: `FrozenDictionary` está optimizado para lecturas repetidas de solo lectura tras construcción (más rápido que `Dictionary` para este patrón), elimina las consultas N+1. |
| `Parallel.ForEachAsync` con `MaxDegreeOfParallelism` | Requirement 9: paralelismo acotado y configurable, evita saturar la base de datos y los hilos; valor por defecto `Environment.ProcessorCount * 2` si no está configurado. |
| Lotes (`ChunkSize` 25–500) con una transacción corta por lote vía `NpgsqlDataSource` | Requirement 6 y steering `sql-database.md`/`dotnet-batch-standards.md`: transacciones cortas, sin E/S externa dentro de la transacción de BD, reutilización de conexiones. |
| Notificación después de confirmar el lote (no antes) | Requirement 8.2: evita notificar datos que luego podrían no persistirse; mantiene el orden causal persistencia → notificación. |
| `IHostApplicationLifetime` para cancelación | Requirement 10: apagado elegante ante `SIGTERM`/`Ctrl+C`, cancelación propagada a lectura, BD, HTTP y canales. |
| Separación en interfaces (`ITransactionReader`, `ITransactionValidator`, `ICommissionCalculator`, `ITransactionRepository`, `IWebhookNotifier`, `IBatchOrchestrator`) registradas en DI | Requirement 14 y estándar corporativo: testabilidad, inversión de dependencias, sin `new` de infraestructura en lógica de negocio. |
| Migraciones versionadas (DbUp o scripts SQL numerados) en lugar de `init.sql` único | Requirement 7: cambios de esquema auditables, idempotentes y reversibles. |

## Components and Interfaces

### `Transaccion` (record)

```csharp
public sealed record Transaccion(
    string TransactionId,
    string CustomerId,
    decimal Amount,
    string Currency,
    DateTime Timestamp, // UTC
    string Merchant);
```

### `ITransactionReader` (Lector_Streaming)

```csharp
public interface ITransactionReader
{
    IAsyncEnumerable<ParsedLine> ReadAsync(
        string csvPath,
        ChannelWriter<ParsedLine> writer,
        CancellationToken cancellationToken = default);
}
```

- Lee línea por línea con `StreamReader`, omite el encabezado (Requirement 2.7).
- Cada línea se convierte en `ParsedLine` (unión discriminada: `Transaccion` válida o `LineaInvalida` con número de línea y motivo), mediante `Parser_Transacciones`.
- Publica en un `Channel<ParsedLine>` creado con `Channel.CreateBounded<ParsedLine>(new BoundedChannelOptions(ChannelCapacity) { FullMode = BoundedChannelFullMode.Wait })`, de forma que al llenarse el canal la escritura espera de forma asíncrona (Requirement 1.4).
- Al terminar el archivo, llama a `writer.Complete()` (Requirement 1.5).
- Si el archivo no existe o no puede abrirse, lanza una excepción controlada que el orquestador registra con el CorrelationId y la ruta, finalizando con código de salida distinto de cero (Requirement 1.7).

### `Parser_Transacciones` / `Pretty_Printer`

```csharp
public interface ITransactionParser
{
    ParsedLine Parse(string rawLine, int lineNumber);
    string Format(Transaccion transaccion); // Pretty_Printer
}
```

- `Parse`: separa por coma, valida 6 columnas, convierte `amount` con `decimal.Parse(..., CultureInfo.InvariantCulture)` y `timestamp` con `DateTime.Parse(..., styles: DateTimeStyles.AdjustToUniversal | AssumeUniversal)` (ISO 8601). Si falla, devuelve `LineaInvalida` con número de línea y motivo (Requirement 2.4).
- `Format`: construye la línea CSV equivalente a partir de una `Transaccion`, usada por la propiedad de ida y vuelta (Requirement 2.5, 2.6).

### `ITransactionValidator` (Validador_Transacciones)

```csharp
public interface ITransactionValidator
{
    ValidationResult Validate(Transaccion transaccion);
}
```

- Reglas (Requirement 3): `CAMPOS_OBLIGATORIOS`, `MONTO_INVALIDO`, `MONEDA_INVALIDA` (monedas permitidas: `USD`, `DOP`, `EUR`).
- `ValidationResult` es `readonly record struct` con `bool EsValida` y `string? Motivo`.

### `Catalogo_Clientes` y enriquecimiento

```csharp
public interface ICustomerCatalog
{
    Task<FrozenDictionary<string, string>> LoadAsync(CancellationToken cancellationToken = default);
}
```

- Se carga una sola vez al inicio con una única consulta `SELECT customer_id, status FROM customers` (columnas explícitas, Requirement 4.5) y se materializa como `FrozenDictionary<string,string>`.
- El orquestador resuelve el estado con `TryGetValue` (O(1)); si no existe, estado `UNKNOWN` y motivo `CLIENTE_NO_HABILITADO`; si es `BLOCKED`, mismo motivo (Requirement 4.3, 4.4).

### `ICommissionCalculator` (Calculador_Comision)

```csharp
public interface ICommissionCalculator
{
    decimal Calculate(decimal amount, string customerStatus);
}
```

- Tasa por tramo de `Amount` (Requirement 5.1–5.3), dividida entre 2 si el cliente es `VIP` (5.4), calculada con `decimal` y `Math.Round(_, 2)` (5.5, 5.6).

### `ITransactionRepository` (Repositorio_Transacciones)

```csharp
public interface ITransactionRepository
{
    Task<FrozenDictionary<string, string>> LoadCustomerCatalogAsync(CancellationToken cancellationToken = default);

    Task PersistBatchAsync(
        IReadOnlyCollection<ProcessedTransaction> batch,
        string batchDate,
        CancellationToken cancellationToken = default);

    Task RecordFailuresAsync(
        IReadOnlyCollection<FailedTransaction> failures,
        CancellationToken cancellationToken = default);
}
```

- Usa `NpgsqlDataSource` inyectado (Singleton) en lugar de crear conexiones por fila (Requirement 6.5).
- `PersistBatchAsync`: abre una transacción de BD por lote, ejecuta un `INSERT ... ON CONFLICT (transaction_id, batch_date) DO NOTHING` por fila del lote dentro de la misma transacción (o un `COPY`/multi-VALUES equivalente), y confirma; si falla con error no transitorio, revierte y delega las filas del lote a `RecordFailuresAsync` con motivo `ERROR_PERSISTENCIA` (Requirement 6.10).
- Ninguna llamada HTTP ni espera externa ocurre dentro de la transacción de BD (Requirement 6.4, steering `sql-database.md`).
- Todas las consultas usan parámetros tipados de Npgsql (`NpgsqlParameter` con tipo explícito), nunca concatenación de cadenas (Requirement 6.9).

### `IWebhookNotifier` (Notificador_Webhook)

```csharp
public interface IWebhookNotifier
{
    Task NotifyBatchAsync(
        IReadOnlyCollection<ProcessedTransaction> batch,
        Guid correlationId,
        CancellationToken cancellationToken = default);
}
```

- Cliente tipado registrado con `AddHttpClient<IWebhookNotifier, WebhookNotifier>()` (Requirement 8.1).
- Se invoca después de confirmar la transacción de BD del lote (8.2), agrupando entre 25 y 500 registros por llamada (8.3), con cabecera `X-Correlation-Id` (8.4) y timeout `HttpTimeoutSeconds` (8.7).
- La política de reintentos (`Microsoft.Extensions.Http.Resilience`, basada en Polly) reintenta en HTTP 429/502/503/504 o fallos de red transitorios, hasta `MaxRetryAttempts` con *Exponential Backoff + Jitter* (8.5). Si se agotan los reintentos, el lote se envía a `failed_transactions` con motivo `ERROR_NOTIFICACION` y el procesamiento continúa con el siguiente lote (8.6).
- TLS 1.2+ con validación de certificados (8.8); nunca usa `.Result`/`.Wait()`/`Thread.Sleep`/`Task.Run()` sobre E/S (8.9).

### `IBatchOrchestrator`

```csharp
public interface IBatchOrchestrator
{
    Task<ExecutionSummary> RunAsync(CancellationToken cancellationToken = default);
}
```

- Coordina: generación de `CorrelationId`, precarga del catálogo, lectura por canal, validación/enriquecimiento/comisión en paralelo acotado (`Parallel.ForEachAsync` o `SemaphoreSlim` con `MaxDegreeOfParallelism`), agrupación en lotes, persistencia, notificación y registro del `Resumen_Ejecucion`.
- Verifica el umbral `MaxErrorPercent`: si se supera, detiene la ejecución, registra el motivo y propaga un código de salida distinto de cero (Requirement 11.3).
- Al cancelarse el `CancellationToken`, deja de leer nuevas transacciones, completa o revierte el lote en curso como unidad completa, registra `Resumen_Ejecucion` con estado `CANCELADO` y finaliza en máximo 30 segundos (Requirement 10.4, 10.5).

### `IPanProtector` (reutilizable, no activo en el flujo actual)

```csharp
public interface IPanProtector
{
    string Mask(string pan);          // 6 primeros + 4 últimos visibles
    EncryptedPan Encrypt(string pan);  // AES-256 + HMAC-SHA256 con salt
}
```

- Se diseña para cumplir Requirement 13.3/13.4 si en el futuro el negocio aprueba persistir un PAN. El CSV y el esquema actuales no incluyen PAN; si una columna del CSV coincide con un patrón de PAN (13–19 dígitos) o SAD, el `ITransactionParser`/`ITransactionValidator` la rechaza y registra un evento de seguridad sin exponer el valor (Requirement 13.2).

### `BatchOptions` (Opciones_Batch)

```csharp
public sealed class BatchOptions
{
    public int ChunkSize { get; init; } = 100;
    public int? MaxDegreeOfParallelism { get; init; }
    public int ChannelCapacity { get; init; } = 1000;
    public required string CsvPath { get; init; }
    public required string BatchDate { get; init; }
    public int MaxRetryAttempts { get; init; } = 3;
    public int HttpTimeoutSeconds { get; init; } = 30;
    public double MaxErrorPercent { get; init; } = 10.0;
}
```

- Enlazada vía `IOptions<BatchOptions>` desde `appsettings.json`, sustituible por variables de entorno (Requirement 12.8).
- Validada al arrancar (`ChunkSize` entre 25 y 500, `MaxDegreeOfParallelism` ≥ 1 si se especifica); si es inválida, el proceso registra el error y finaliza con código de salida distinto de cero (Requirement 6.2, 9.4).

### `Program.cs`

- Solo configura el `HostBuilder`, registra `NpgsqlDataSource` (Singleton), `AddHttpClient<IWebhookNotifier, WebhookNotifier>()` con la política de resiliencia, las opciones (`BatchOptions`), cada componente por su interfaz, y ejecuta `IBatchOrchestrator.RunAsync` ligado a `IHostApplicationLifetime` (Requirement 14.1).

## Data Models

### Esquema de base de datos (migraciones versionadas)

```mermaid
erDiagram
    customers {
        varchar customer_id PK
        varchar name
        varchar status
        timestamptz CreatedAt
        varchar CreatedBy
        timestamptz UpdatedAt
        varchar UpdatedBy
        boolean IsDeleted
    }
    processed_transactions {
        varchar transaction_id PK
        date batch_date PK
        varchar customer_id FK
        numeric amount
        char currency
        numeric commission
        varchar customer_status
        timestamptz processed_at
        timestamptz CreatedAt
        varchar CreatedBy
        timestamptz UpdatedAt
        varchar UpdatedBy
        boolean IsDeleted
    }
    failed_transactions {
        varchar transaction_id
        date batch_date
        int line_number
        varchar reason
        uuid correlation_id
        timestamptz CreatedAt
        varchar CreatedBy
        timestamptz UpdatedAt
        varchar UpdatedBy
        boolean IsDeleted
    }
    customers ||--o{ processed_transactions : "customer_id"
```

- `processed_transactions`: `amount` y `commission` en `NUMERIC(19,4)` (Requirement 7.1); clave primaria compuesta (`transaction_id`, `batch_date`) y columna `batch_date DATE NOT NULL` (7.2); columnas de auditoría `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`, `IsDeleted` en `TIMESTAMPTZ` UTC en las tres tablas (7.3); clave foránea `customer_id → customers.customer_id` con `ON DELETE NO ACTION` (7.5); índices sobre `(batch_date)` y sobre `(customer_id)` (7.6).
- `failed_transactions`: columnas `transaction_id`, `batch_date`, `line_number`, `reason`, `correlation_id` más columnas de auditoría; solo identificadores y motivos, sin PAN ni SAD (7.4).
- Las migraciones se implementan como scripts SQL numerados y versionados (p. ej. `001_init.sql`, `002_add_batch_date.sql`) aplicados por una herramienta idempotente (DbUp o EF Core Migrations); `db/init.sql` deja de ser el único mecanismo de cambio de esquema (7.7). Cada script evita `CURSOR`, `WHILE` fila por fila y `SELECT *` (7.8), y es seguro de reaplicar sobre un esquema que ya lo contiene (7.9, p. ej. `CREATE TABLE IF NOT EXISTS`, `ALTER TABLE ... ADD COLUMN IF NOT EXISTS`).

### Modelos en memoria

```csharp
public sealed record ProcessedTransaction(
    string TransactionId,
    string CustomerId,
    decimal Amount,
    string Currency,
    decimal Commission,
    string CustomerStatus,
    DateTime Timestamp);

public sealed record FailedTransaction(
    string TransactionId,
    string BatchDate,
    int? LineNumber,
    string Reason,
    Guid CorrelationId);

public sealed record ExecutionSummary(
    Guid CorrelationId,
    string BatchDate,
    int Read,
    int Processed,
    int Rejected,
    int Failed,
    TimeSpan Elapsed,
    double ThroughputPerSecond,
    long PeakMemoryBytes,
    string Status); // "OK" | "CANCELADO" | "DETENIDO_POR_UMBRAL_ERRORES"
```

## Correctness Properties

*Una propiedad es una característica o comportamiento que debe cumplirse en todas las ejecuciones válidas de un sistema; es, en esencia, un enunciado formal sobre lo que el sistema debe hacer. Las propiedades son el puente entre especificaciones legibles por humanos y garantías de corrección verificables por máquina.*

### Property 1: Ida y vuelta del parseo

*Para toda* `Transaccion` válida, parsear su representación CSV generada por el Pretty_Printer y luego formatearla de nuevo debe producir una `Transaccion` equivalente a la original.

**Validates: Requirements 2.6**

### Property 2: Clasificación de líneas corruptas

*Para toda* línea de texto con un número de columnas distinto de 6, o con un campo `amount` o `timestamp` no convertible a su tipo, el `Parser_Transacciones` debe clasificarla como línea inválida (con número de línea y motivo) y nunca lanzar una excepción no controlada ni producir una `Transaccion`.

**Validates: Requirements 2.4**

### Property 3: Rechazo por campos obligatorios vacíos

*Para toda* `Transaccion` cuyo `TransactionId` o `CustomerId` sea vacío o contenga solo espacios, el `Validador_Transacciones` debe rechazarla con el motivo `CAMPOS_OBLIGATORIOS`.

**Validates: Requirements 3.1**

### Property 4: Rechazo por monto inválido

*Para todo* `Amount` menor o igual a cero, el `Validador_Transacciones` debe rechazar la `Transaccion` con el motivo `MONTO_INVALIDO`.

**Validates: Requirements 3.2**

### Property 5: Rechazo por moneda inválida

*Para toda* `Currency` distinta de `USD`, `DOP` y `EUR`, el `Validador_Transacciones` debe rechazar la `Transaccion` con el motivo `MONEDA_INVALIDA`.

**Validates: Requirements 3.3**

### Property 6: Resolución de cliente sin consultas adicionales

*Para todo* `Catalogo_Clientes` precargado y toda `Transaccion`, resolver el estado del cliente mediante el catálogo debe producir el mismo resultado que consultar directamente la fuente de datos que generó el catálogo, sin emitir ninguna consulta adicional a la base de datos.

**Validates: Requirements 4.2, 4.3**

### Property 7: Comisión acotada

*Para toda* `Transaccion` válida, la comisión calculada debe ser mayor o igual que 0 y menor o igual que `Amount` multiplicado por 0,03.

**Validates: Requirements 5.7**

### Property 8: Comisión VIP no mayor que ACTIVE

*Para todo* `Amount` igual, la comisión calculada para un cliente `VIP` debe ser menor o igual que la comisión calculada para un cliente `ACTIVE`.

**Validates: Requirements 5.8**

### Property 9: Idempotencia de la persistencia

*Para todo* `Archivo_Transacciones` y todo `BatchDate`, ejecutar el `BatchProcessor` dos veces con el mismo `BatchDate` debe producir en `processed_transactions` el mismo conjunto de registros (mismas filas, mismos valores) que una sola ejecución.

**Validates: Requirements 6.7, 6.8**

### Property 10: Enmascaramiento de PAN

*Para toda* cadena que coincida con un patrón de PAN de 13 a 19 dígitos, la función de enmascaramiento debe producir una salida en la que los únicos dígitos visibles sean los primeros 6 y los últimos 4, y el resto de los dígitos aparezcan reemplazados por un carácter de máscara.

**Validates: Requirements 13.8**

### Property 11: Invariante del Resumen de Ejecución

*Para toda* ejecución sobre un `Archivo_Transacciones`, la suma de los contadores de transacciones procesadas, rechazadas y fallidas en el `Resumen_Ejecucion` debe ser igual al total de transacciones leídas (excluyendo el encabezado).

**Validates: Requirements 11.6**

### Reflexión sobre redundancia de propiedades

Se revisaron las propiedades candidatas derivadas de los criterios de aceptación de los Requirements 1 a 16:

- Las propiedades de rechazo por validación (3, 4, 5) se mantienen separadas porque cada una verifica un motivo de rechazo distinto (`CAMPOS_OBLIGATORIOS`, `MONTO_INVALIDO`, `MONEDA_INVALIDA`); combinarlas perdería la trazabilidad por motivo específico que exige el Requirement 3.4.
- La propiedad de "resolución O(1) sin consultas adicionales" (6) subsume la necesidad de verificar por separado que un `CustomerId` ausente produce `UNKNOWN` y que un cliente `BLOCKED` es rechazado (Requirements 4.3/4.4), ya que ambos casos se expresan como instancias del mismo catálogo de prueba generado aleatoriamente (incluyendo clientes ausentes y `BLOCKED`), por lo que no se duplican como propiedades independientes.
- Las propiedades de comisión acotada (7) y comisión VIP no mayor (8) no son redundantes entre sí: la primera es un invariante absoluto sobre el rango de la comisión, la segunda es una propiedad metamórfica que compara dos ejecuciones con el mismo `Amount` y distinto estado de cliente. Ninguna implica la otra.
- La propiedad de idempotencia (9) subsume cualquier propiedad más débil sobre "no duplicar registros al reinsertar", por lo que no se añade una propiedad separada para ese caso.
- Los criterios no testables como propiedad (por ejemplo, el formato de logs, la estructura de `Program.cs`, el uso de `NpgsqlDataSource`, el cumplimiento de nomenclatura, o el tiempo de ejecución relativo del Requirement 9.6) se cubren con pruebas unitarias, de integración o verificación estática, no con PBT.

## Error Handling

- **Líneas corruptas (parseo):** el `Parser_Transacciones` nunca lanza para datos malformados; devuelve una `LineaInvalida` que el orquestador envía a `failed_transactions` con número de línea, motivo y `CorrelationId`, y continúa con la siguiente línea (Requirement 2.4, 11.1).
- **Validación de negocio:** `ITransactionValidator` devuelve un `ValidationResult` con motivo explícito; nunca lanza excepciones para datos de negocio inválidos.
- **Excepciones inesperadas por transacción:** el orquestador envuelve el procesamiento de cada `Transaccion` en un bloque que captura excepciones, registra `TransactionId`, número de línea y `CorrelationId`, envía el registro a `failed_transactions` y continúa (Requirement 11.1). Ningún `catch (Exception)` queda sin registrar ni relanzar (11.2).
- **Fallos de persistencia:** si un lote falla por error no transitorio (violación de restricción distinta de conflicto de clave, error de sintaxis, etc.), se revierte la transacción de BD completa del lote, se registra el error y las filas del lote se envían a `failed_transactions` con motivo `ERROR_PERSISTENCIA` (6.10). Los errores transitorios de conexión a PostgreSQL se reintentan mediante la Política_Resiliencia (11.4).
- **Fallos de notificación:** tras agotar `MaxRetryAttempts` con *Exponential Backoff + Jitter*, el lote se registra como fallido en `failed_transactions` con motivo `ERROR_NOTIFICACION`, sin bloquear el procesamiento de los lotes siguientes (8.6).
- **Umbral de error:** el orquestador calcula el porcentaje de registros en `failed_transactions` sobre el total leído; si supera `MaxErrorPercent`, detiene la ejecución, registra el motivo y finaliza con código de salida distinto de cero (11.3).
- **Cancelación:** al cancelarse el token, se detiene la lectura, se completa o revierte el lote en curso como unidad completa (nunca un lote a medias), se registra el `Resumen_Ejecucion` con estado `CANCELADO`, y el proceso finaliza en máximo 30 segundos (10.4, 10.5).
- **Secretos faltantes:** si al arrancar falta una clave de configuración obligatoria (cadena de conexión, URL o API key del webhook), se registra el nombre de la clave faltante (nunca su valor) y el proceso finaliza con código de salida distinto de cero (12.6).
- **Datos de tarjeta en el archivo:** si una columna del CSV coincide con un patrón de PAN o SAD, la carga de ese campo se rechaza y se registra un evento de seguridad sin el valor del campo (13.2).
- **Logging seguro en todos los casos anteriores:** ningún mensaje de error incluye valores de tarjeta, secretos, ni la serialización completa de una `Transaccion`; se registran propiedades individuales (`TransactionId`, `CustomerId`, motivo) con `ILogger<T>` y plantillas de mensaje nombradas (11.5, 13.7).

## Testing Strategy

**Enfoque dual**, según Requirement 16:

- **Pruebas unitarias** (ejemplos concretos y casos borde): `ITransactionValidator` (cada motivo de rechazo y el caso válido), `ICommissionCalculator` (límites exactos de tramo: 99.99, 100, 999.99, 1000, y estado `VIP`/`ACTIVE`/`BLOCKED`/`UNKNOWN`), `ITransactionParser` (línea bien formada, línea con columnas faltantes, `amount` no numérico, `timestamp` no ISO 8601, encabezado omitido), puntos de integración entre componentes (orquestador con dependencias simuladas), y casos de error (conflicto de idempotencia ya existente, lote que falla y se revierte).
- **Pruebas basadas en propiedades (PBT)**: se usa **FsCheck** (o `CsCheck` como alternativa) integrado con xUnit, dado que es la librería de PBT más establecida para .NET. Cada prueba de propiedad:
  - Ejecuta como mínimo 100 iteraciones (configuración `Config.QuickThrowOnFailure.WithMaxTest(100)` o equivalente).
  - Se etiqueta con un comentario que referencia la propiedad del diseño, con el formato: `// Feature: batch-reconciliation-refactor, Property N: <enunciado>`.
  - Implementa exactamente una propiedad del diseño mediante una única prueba basada en propiedades (no se combinan varias propiedades de diseño en una sola prueba PBT).

  Mapeo Propiedad de diseño → prueba PBT:
  1. Property 1 (ida y vuelta del parseo) → `ParserRoundTripTests`, genera `Transaccion` aleatorias (incluyendo montos con hasta 2 decimales, monedas válidas, timestamps UTC) y verifica `Parse(Format(t)) == t`.
  2. Property 2 (clasificación de líneas corruptas) → `ParserCorruptLineTests`, genera líneas con número de columnas aleatorio distinto de 6, o con campos `amount`/`timestamp` corruptos, y verifica que siempre se obtiene `LineaInvalida` sin excepción.
  3. Property 3, 4, 5 (rechazos de validación) → `ValidatorRejectionTests`, tres pruebas de propiedad independientes, cada una generando transacciones que violan solo la regla correspondiente y verificando el motivo exacto.
  4. Property 6 (resolución de cliente sin N+1) → `CustomerCatalogResolutionTests`, genera catálogos aleatorios de clientes (incluyendo ausentes y `BLOCKED`) y transacciones aleatorias, usando un espía/mock de acceso a datos para verificar cero consultas adicionales tras la precarga.
  5. Property 7 (comisión acotada) → `CommissionBoundsTests`, genera `Amount` y estado de cliente aleatorios.
  6. Property 8 (comisión VIP ≤ ACTIVE) → `CommissionVipNotGreaterTests`, genera `Amount` aleatorio y compara ambos estados para el mismo monto.
  7. Property 9 (idempotencia) → prueba de integración basada en propiedades (con PostgreSQL real o `Testcontainers`), genera lotes aleatorios de transacciones válidas, ejecuta la persistencia dos veces con el mismo `BatchDate` y compara el conjunto resultante.
  8. Property 10 (enmascaramiento de PAN) → `PanMaskingTests`, genera cadenas numéricas de 13 a 19 dígitos.
  9. Property 11 (invariante del resumen) → prueba de integración basada en propiedades sobre el orquestador con un repositorio y notificador simulados, generando archivos CSV aleatorios en memoria.

- **Pruebas de integración con PostgreSQL real** (Requirement 16.3): ejecutan el `BatchProcessor` completo sobre `data/transacciones_diarias.csv` y verifican que `processed_transactions` contiene los mismos registros y comisiones que la implementación original para las filas válidas (prueba de regresión de comportamiento, 1 ejemplo con el archivo real).
- **Pruebas de integración con 1 a 3 ejemplos** (Requirement 16.4): política de reintentos del `IWebhookNotifier` (simulando respuestas 503 seguidas de éxito), cancelación durante el procesamiento (simulando `SIGTERM` a mitad de archivo) y escritura en `failed_transactions` (forzando un fallo de persistencia).
- **Verificación estática** (Requirement 16.5): el pipeline de CI ejecuta un análisis (por ejemplo `grep`/Roslyn analyzer) que falla si aparece `File.ReadAllLines`, `File.ReadAllText`, `.Result`, `.Wait()`, `Thread.Sleep`, `Console.WriteLine`, `new HttpClient()` o `catch (Exception)` sin registro/relanzamiento en el código de `BatchPagos`.
- **Prueba de no regresión de totales** (Requirement 16.6): se ejecuta el `BatchProcessor` antes y después del refactor sobre el mismo archivo y se comparan los totales de rechazadas por validación y los montos de comisión por `TransactionId`.

**Por qué PBT es aplicable aquí**: las Properties 1–8 y 10 prueban funciones puras (parseo/formateo, validación, cálculo de comisión, resolución en diccionario, enmascaramiento) con un espacio de entrada grande (cadenas, decimales, fechas) donde la variación de entrada revela casos borde reales (límites de tramo, formatos de fecha, longitudes de PAN). Las Properties 9 y 11 son de mayor costo (requieren BD o E/S simulada) pero siguen variando significativamente con la entrada, por lo que se ejecutan como pruebas de integración basadas en propiedades con mocks o `Testcontainers`, en lugar de descartarse. No se aplica PBT a aspectos de infraestructura (configuración de Docker, `TargetFramework`, nomenclatura, formato de logs), que se verifican con pruebas de configuración/estáticas de un solo caso.
