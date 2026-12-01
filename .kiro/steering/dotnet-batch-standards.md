---
inclusion: fileMatch
fileMatchPattern: "**/*.cs"
---

# Backend .NET 8: Arquitectura Batch y Estándares C#

Fuente: `docs/ingenieria-estandares-corp.md` secciones 2 y 3. Aplica a todo proceso batch o de ingestión masiva (conciliaciones, facturación, liquidaciones): alta disponibilidad, baja huella de memoria y tolerancia a fallos. Las reglas de `pci-security.md` también aplican.

## Memoria y streaming
- **Prohibido** leer archivos completos en memoria: `File.ReadAllLines()`, `File.ReadAllText()`, `MemoryStream` sin límites.
- Procesar por flujo con `StreamReader` + `IAsyncEnumerable<T>` o `System.Threading.Channels` (productor lee, consumidor procesa).
- **Chunking:** escrituras a BD (`SqlBulkCopy`, `AddRangeAsync`) o brókeres (RabbitMQ, Kafka, Service Bus) en lotes de **25 a 500 registros** máximo por transacción.

## Concurrencia
- **Prohibido** `.Result`, `.Wait()` y `Task.Run()` sobre operaciones I/O-bound. Todo es `async/await` de extremo a extremo.
- Paralelismo con `Parallel.ForEachAsync` o `SemaphoreSlim`, con `MaxDegreeOfParallelism` explícito (recomendado `Environment.ProcessorCount * 2`, configurable en `appsettings.json`).
- **Sin N+1:** antes de iterar, precargar los datos maestros repetitivos en `Dictionary<TKey,TValue>` o `FrozenDictionary` (acceso O(1)).

## Resiliencia y apagado elegante
- Todo método asíncrono recibe `CancellationToken cancellationToken = default` como **último parámetro** y lo propaga a toda E/S (HTTP, BD, archivos, mensajería).
- Toda comunicación externa va envuelta en políticas de resiliencia (`Microsoft.Extensions.Http.Resilience` o `Polly`) con *Exponential Backoff + Jitter* para errores transitorios (HTTP 429, 502, 503, 504, bloqueos temporales de red/BD).
- **Idempotencia:** cada registro procesado lleva una llave de idempotencia (`TransactionId` + `BatchDate`) para evitar cargos o registros duplicados en reintentos.

## Estructura y SOLID
- **DI:** prohibido instanciar con `new` servicios de infraestructura o clientes HTTP en la lógica de negocio. Registrar todo en `IServiceCollection` con el ciclo de vida adecuado (`Singleton`, `Scoped`, `Transient`) y consumirlo por interfaces.
- **`IHttpClientFactory`:** prohibido `new HttpClient()` (evita *socket exhaustion*). Usar clientes tipados con `AddHttpClient<TClient, TImplementation>()`.
- **`Program.cs`** solo contiene configuración del Host, registro de dependencias y arranque. Ninguna regla de negocio ahí.
- **DTOs inmutables:** modelos de transferencia y registros de archivo como `sealed record` o `readonly record struct`.

## Nomenclatura y estilo
| Elemento | Convención | Ejemplo |
|---|---|---|
| Tipos, métodos, propiedades | `PascalCase` | `SettlementBatchService`, `ProcessTransactionAsync` |
| Interfaces | `I` + `PascalCase` | `ITransactionValidator` |
| Locales y parámetros | `camelCase` | `batchSize`, `customerId` |
| Campos privados | `_` + `camelCase` | `_logger`, `_messagePublisher` |
| Métodos que devuelven `Task`, `Task<T>`, `ValueTask`, `IAsyncEnumerable<T>` | sufijo `Async` | `LoadCustomersAsync` |

## Excepciones
- **Prohibido** capturar `Exception` sin registrar el error o relanzarlo. `catch (Exception) { }` es motivo de rechazo inmediato.
- **Aislamiento de fallos:** un registro corrupto no aborta el lote. Se envía a una cola/tabla de errores (*Dead Letter Queue / Table*) y se continúa con el resto.
