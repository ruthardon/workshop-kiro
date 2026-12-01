# Implementation Plan: Refactor del Batch de Conciliación Nocturna

## Overview

El plan convierte el diseño en pasos de código incrementales sobre `workshop-kiro/src/BatchPagos` (C#, .NET 8). Primero se prepara el proyecto, el esquema de base de datos y los modelos. Después se implementan los componentes puros (parser, validador, comisión, enmascaramiento de PAN), luego los componentes con E/S (repositorio, notificador, lector), el orquestador y, al final, el cableado en `Program.cs`, la configuración sin secretos y las verificaciones de regresión. Las pruebas basadas en propiedades usan FsCheck con xUnit y se colocan junto a la implementación que validan.

## Tasks

- [x] 1. Preparar el proyecto y la solución de pruebas
  - [x] 1.1 Actualizar `BatchPagos.csproj` y `Dockerfile` al estándar corporativo
    - Cambiar `TargetFramework` a `net8.0` y la imagen base del `Dockerfile` a .NET 8
    - Habilitar `Nullable`
    - Agregar paquetes: `Microsoft.Extensions.Hosting`, `Npgsql`, `Microsoft.Extensions.Http.Resilience`, `Microsoft.Extensions.Options.DataAnnotations`
    - _Requirements: 14.7, 14.8_

  - [x] 1.2 Crear el proyecto `BatchPagos.Tests`
    - Crear el proyecto xUnit con referencias a FsCheck.Xunit, Testcontainers.PostgreSql y un framework de mocks
    - Referenciar `BatchPagos` y agregar ambos proyectos a la solución
    - _Requirements: 16.1, 16.2_

- [x] 2. Esquema de base de datos y migraciones versionadas
  - [x] 2.1 Crear scripts de migración versionados e idempotentes
    - Crear scripts numerados (`001_init.sql`, `002_...`) con su script de reversión
    - `processed_transactions`: `amount` y `commission` en `NUMERIC(19,4)`, `batch_date DATE NOT NULL`, clave primaria (`transaction_id`, `batch_date`), clave foránea a `customers` con `ON DELETE NO ACTION`, índices sobre `batch_date` y `customer_id`
    - Crear `failed_transactions` con `transaction_id`, `batch_date`, `line_number`, `reason`, `correlation_id`
    - Agregar `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`, `IsDeleted` (`TIMESTAMPTZ` en UTC) a las tres tablas
    - Usar `IF NOT EXISTS` y evitar `CURSOR`, `WHILE` y `SELECT *`
    - _Requirements: 7.1, 7.2, 7.3, 7.4, 7.5, 7.6, 7.7, 7.8, 7.9_

  - [x] 2.2 Integrar la aplicación de migraciones al arranque del entorno
    - Hacer que `db/init.sql` y `docker-compose.yml` apliquen las migraciones y no sean el único mecanismo de cambio de esquema
    - Retirar la contraseña `batch_pass` de `docker-compose.yml` y leerla desde variables de entorno
    - _Requirements: 7.7, 12.2, 12.9_

  - [ ]* 2.3 Escribir pruebas de integración de las migraciones
    - Aplicar las migraciones dos veces sobre un PostgreSQL de Testcontainers y verificar que el esquema no cambia ni falla
    - _Requirements: 7.9_

- [x] 3. Modelos y opciones de configuración
  - [x] 3.1 Implementar los modelos y `BatchOptions`
    - Crear `sealed record` para `Transaccion`, `ProcessedTransaction`, `FailedTransaction`, `ExecutionSummary` y `ParsedLine`/`LineaInvalida`
    - Crear `ValidationResult` como `readonly record struct`
    - Crear `BatchOptions` con `ChunkSize`, `MaxDegreeOfParallelism`, `ChannelCapacity`, `CsvPath`, `BatchDate`, `MaxRetryAttempts`, `HttpTimeoutSeconds` y `MaxErrorPercent`
    - Validar al arrancar `ChunkSize` entre 25 y 500 y `MaxDegreeOfParallelism` mayor o igual que 1; usar `Environment.ProcessorCount * 2` si no se configura
    - _Requirements: 2.1, 6.1, 6.2, 9.3, 9.4, 14.6_

  - [ ]* 3.2 Escribir pruebas unitarias de la validación de `BatchOptions`
    - Probar `ChunkSize` de 24, 25, 500 y 501, `MaxDegreeOfParallelism` de 0 y el valor por defecto
    - _Requirements: 6.2, 9.3, 9.4_

- [x] 4. Parser y Pretty_Printer de transacciones
  - [x] 4.1 Implementar `ITransactionParser`
    - `Parse`: omitir encabezado, exigir 6 columnas, convertir `amount` con `CultureInfo.InvariantCulture` y `timestamp` como UTC ISO 8601
    - Devolver `LineaInvalida` con número de línea y motivo en lugar de lanzar excepciones
    - `Format`: generar la línea CSV de una `Transaccion`
    - Rechazar columnas con patrón de PAN o SAD y registrar un evento de seguridad sin el valor
    - _Requirements: 2.2, 2.3, 2.4, 2.5, 2.7, 13.2_

  - [ ]* 4.2 Escribir prueba de propiedad para la ida y vuelta del parseo
    - **Property 1: Ida y vuelta del parseo**
    - **Validates: Requirements 2.6**

  - [ ]* 4.3 Escribir prueba de propiedad para líneas corruptas
    - **Property 2: Clasificación de líneas corruptas**
    - **Validates: Requirements 2.4**

  - [ ]* 4.4 Escribir pruebas unitarias del parser
    - Probar línea correcta, columnas faltantes, `amount` no numérico, `timestamp` no ISO 8601 y encabezado omitido
    - _Requirements: 2.2, 2.3, 2.4, 2.7, 16.1_

- [x] 5. Validador de transacciones
  - [x] 5.1 Implementar `ITransactionValidator`
    - Reglas `CAMPOS_OBLIGATORIOS`, `MONTO_INVALIDO` y `MONEDA_INVALIDA` (`USD`, `DOP`, `EUR`) sin cambiar el comportamiento actual
    - _Requirements: 3.1, 3.2, 3.3, 3.5_

  - [ ]* 5.2 Escribir prueba de propiedad para campos obligatorios vacíos
    - **Property 3: Rechazo por campos obligatorios vacíos**
    - **Validates: Requirements 3.1**

  - [ ]* 5.3 Escribir prueba de propiedad para monto inválido
    - **Property 4: Rechazo por monto inválido**
    - **Validates: Requirements 3.2**

  - [ ]* 5.4 Escribir prueba de propiedad para moneda inválida
    - **Property 5: Rechazo por moneda inválida**
    - **Validates: Requirements 3.3**

  - [ ]* 5.5 Escribir pruebas unitarias del validador
    - Probar cada motivo de rechazo y el caso válido
    - _Requirements: 3.1, 3.2, 3.3, 16.1_

- [x] 6. Calculador de comisión
  - [x] 6.1 Implementar `ICommissionCalculator`
    - Tasas 0,03 (menor que 100), 0,025 (de 100 a menos de 1000) y 0,02 (1000 o más), dividida entre 2 para `VIP`
    - Usar `decimal` y `Math.Round(_, 2)`; no usar `float` ni `double`
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.5, 5.6_

  - [ ]* 6.2 Escribir prueba de propiedad para la comisión acotada
    - **Property 7: Comisión acotada**
    - **Validates: Requirements 5.7**

  - [ ]* 6.3 Escribir prueba de propiedad para la comisión VIP
    - **Property 8: Comisión VIP no mayor que ACTIVE**
    - **Validates: Requirements 5.8**

  - [ ]* 6.4 Escribir pruebas unitarias del calculador
    - Probar los límites 99,99, 100, 999,99 y 1000 con estados `VIP` y `ACTIVE`
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 16.1_

- [x] 7. Protección y enmascaramiento de PAN
  - [x] 7.1 Implementar `IPanProtector`
    - `Mask`: mostrar solo los primeros 6 y los últimos 4 dígitos
    - `Encrypt`: AES-256 con llave de un proveedor abstracto de KMS y hash `HMAC-SHA256` con salt; sin activarlo en el flujo actual
    - _Requirements: 13.3, 13.4_

  - [ ]* 7.2 Escribir prueba de propiedad para el enmascaramiento de PAN
    - **Property 10: Enmascaramiento de PAN**
    - **Validates: Requirements 13.8**

- [x] 8. Checkpoint - Componentes puros
  - Ensure all tests pass, ask the user if questions arise.

- [x] 9. Repositorio de transacciones
  - [x] 9.1 Implementar `ITransactionRepository` con `NpgsqlDataSource`
    - `LoadCustomerCatalogAsync` con una sola consulta de columnas explícitas que devuelve un `FrozenDictionary<string, string>`
    - `PersistBatchAsync`: una transacción corta por lote, `INSERT ... ON CONFLICT (transaction_id, batch_date) DO NOTHING`, parámetros tipados, sin llamadas externas dentro de la transacción
    - Revertir el lote ante error no transitorio y enviarlo a `RecordFailuresAsync` con `ERROR_PERSISTENCIA`
    - `RecordFailuresAsync` sobre `failed_transactions`
    - Reintentar errores transitorios de conexión con Exponential Backoff y Jitter
    - _Requirements: 4.1, 4.5, 6.3, 6.4, 6.5, 6.6, 6.7, 6.9, 6.10, 11.4_

  - [ ]* 9.2 Escribir prueba de propiedad para la idempotencia de la persistencia
    - **Property 9: Idempotencia de la persistencia**
    - **Validates: Requirements 6.7, 6.8**

  - [ ]* 9.3 Escribir pruebas de integración de persistencia y errores
    - Forzar un fallo de persistencia y verificar la reversión del lote y el registro en `failed_transactions`
    - _Requirements: 6.10, 16.4_

- [x] 10. Catálogo de clientes y enriquecimiento
  - [x] 10.1 Implementar la resolución de estado de cliente
    - Resolver con `TryGetValue` sobre el `FrozenDictionary`; asignar `UNKNOWN` si no existe
    - Rechazar con `CLIENTE_NO_HABILITADO` si el estado es `UNKNOWN` o `BLOCKED`
    - _Requirements: 4.2, 4.3, 4.4_

  - [ ]* 10.2 Escribir prueba de propiedad para la resolución de cliente
    - **Property 6: Resolución de cliente sin consultas adicionales**
    - **Validates: Requirements 4.2, 4.3**

- [x] 11. Notificador de webhook
  - [x] 11.1 Implementar `IWebhookNotifier` como cliente tipado
    - Registrar con `AddHttpClient<IWebhookNotifier, WebhookNotifier>()`
    - Enviar la API key en cabecera, agregar `X-Correlation-Id`, agrupar de 25 a 500 registros por llamada y aplicar `HttpTimeoutSeconds`
    - Reintentar 429, 502, 503, 504 y fallos de red hasta `MaxRetryAttempts` con Exponential Backoff y Jitter
    - Exigir TLS 1.2 o superior con validación de certificados
    - Al agotar reintentos, devolver el fallo para registrar `ERROR_NOTIFICACION`
    - _Requirements: 8.1, 8.2, 8.3, 8.4, 8.5, 8.6, 8.7, 8.8, 8.9, 12.5_

  - [ ]* 11.2 Escribir pruebas de integración de la política de reintentos
    - Simular 503 seguidos de éxito y 503 persistente hasta agotar reintentos
    - _Requirements: 8.5, 8.6, 16.4_

- [x] 12. Lector por flujo
  - [x] 12.1 Implementar `ITransactionReader`
    - Leer con `StreamReader` e `IAsyncEnumerable` y publicar en un `Channel` acotado con `BoundedChannelFullMode.Wait`
    - Completar el canal al final del archivo
    - Registrar un error con el CorrelationId y la ruta si el archivo no existe, y propagar un fallo controlado para salir con código distinto de cero
    - Propagar el `CancellationToken` a la lectura y a la escritura del canal
    - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 1.7, 10.2_

  - [ ]* 12.2 Escribir pruebas unitarias del lector
    - Probar archivo inexistente, respeto de la capacidad del canal y cierre del canal
    - _Requirements: 1.3, 1.4, 1.5, 1.7_

- [x] 13. Orquestador del batch
  - [x] 13.1 Implementar `IBatchOrchestrator`
    - Generar el `CorrelationId`, precargar el catálogo una sola vez y registrar los valores efectivos de `BatchOptions` sin secretos
    - Consumir el canal con `Parallel.ForEachAsync` y `MaxDegreeOfParallelism`, aplicando validación, enriquecimiento y comisión
    - Agrupar en lotes de `ChunkSize`, persistir y notificar después de confirmar el lote
    - Enviar a `failed_transactions` las líneas inválidas y las excepciones por transacción, sin `catch (Exception)` silencioso
    - Detener la ejecución si se supera `MaxErrorPercent`
    - Ante cancelación, dejar de leer, cerrar el lote en curso de forma completa y registrar el resumen con estado `CANCELADO` en menos de 30 segundos
    - Registrar el progreso cada 1.000 transacciones y el `Resumen_Ejecucion` con `ILogger<T>`, sin PII ni serializar la `Transaccion` completa
    - _Requirements: 3.4, 4.1, 4.6, 6.3, 8.2, 8.6, 9.1, 9.2, 10.1, 10.2, 10.4, 10.5, 10.6, 11.1, 11.2, 11.3, 11.5, 13.5, 13.7, 15.1, 15.2, 15.3, 15.4, 15.5_

  - [ ]* 13.2 Escribir prueba de propiedad para el invariante del resumen
    - **Property 11: Invariante del Resumen de Ejecución**
    - **Validates: Requirements 11.6**

  - [ ]* 13.3 Escribir pruebas de integración de cancelación y umbral de errores
    - Cancelar a mitad de archivo, verificar el estado `CANCELADO` y que una segunda ejecución no duplica registros
    - Verificar la detención al superar `MaxErrorPercent`
    - _Requirements: 10.4, 10.6, 11.3, 16.4_

- [x] 14. Cableado y configuración
  - [x] 14.1 Reescribir `Program.cs` con el Host genérico
    - Registrar `NpgsqlDataSource` (Singleton), `BatchOptions`, `AddHttpClient<IWebhookNotifier, WebhookNotifier>()` con resiliencia y cada componente por su interfaz
    - Ligar la cancelación a `IHostApplicationLifetime` (`SIGTERM` y `Ctrl+C`)
    - Validar secretos obligatorios al arrancar, registrando solo el nombre de la clave, y devolver código de salida distinto de cero según el resultado
    - Eliminar `Console.WriteLine`, la cadena de conexión y la URL con API key del código fuente
    - _Requirements: 10.3, 12.1, 12.2, 12.6, 13.6, 14.1, 14.2, 14.3, 14.4, 14.5, 15.3_

  - [x] 14.2 Configurar `appsettings.json`, secretos y TLS
    - Crear `appsettings.json` con los parámetros de `BatchOptions`, sustituibles por variables de entorno
    - Documentar y usar `dotnet user-secrets` en desarrollo y variables de entorno en producción
    - Exigir TLS 1.2 o superior en la conexión a PostgreSQL fuera de desarrollo local
    - Pasar el `BatchDate` por configuración o argumento y actualizar `docker-compose.yml` sin secretos
    - _Requirements: 12.1, 12.2, 12.3, 12.4, 12.7, 12.8, 12.9_

- [x] 15. Checkpoint - Batch integrado
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 16. Verificación del refactor
  - [ ]* 16.1 Escribir prueba de integración de regresión sobre el CSV real
    - Ejecutar el batch contra PostgreSQL sobre `data/transacciones_diarias.csv` y comparar registros, comisiones y totales de rechazadas con los de la implementación original
    - _Requirements: 16.3, 16.6_

  - [ ]* 16.2 Escribir la verificación estática de patrones prohibidos
    - Fallar si el código de `BatchPagos` contiene `File.ReadAllLines`, `File.ReadAllText`, `.Result`, `.Wait()`, `Thread.Sleep`, `Console.WriteLine`, `new HttpClient()` o `catch (Exception)` sin registro o relanzamiento
    - _Requirements: 16.5_

- [x] 17. Checkpoint final - Ensure all tests pass
  - Ensure all tests pass, ask the user if questions arise.

## Notes

- Las tareas marcadas con `*` son opcionales y pueden omitirse para un MVP más rápido.
- Cada tarea referencia requisitos específicos para trazabilidad.
- Las pruebas de propiedad usan FsCheck con xUnit, mínimo 100 iteraciones, y llevan el comentario `// Feature: batch-reconciliation-refactor, Property N: ...`.
- Las pruebas unitarias validan ejemplos y casos borde; las pruebas de integración usan PostgreSQL con Testcontainers.
- Las credenciales `batch_pass` y `sk_live_123456789` deben rotarse fuera del código por haber estado expuestas (Requirement 12.9).

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["1.2", "2.1", "3.1"] },
    { "id": 2, "tasks": ["2.2", "2.3", "3.2", "4.1", "5.1", "6.1", "7.1"] },
    { "id": 3, "tasks": ["4.2", "4.3", "4.4", "5.2", "5.3", "5.4", "5.5", "6.2", "6.3", "6.4", "7.2"] },
    { "id": 4, "tasks": ["8"] },
    { "id": 5, "tasks": ["9.1", "10.1", "11.1", "12.1"] },
    { "id": 6, "tasks": ["9.2", "9.3", "10.2", "11.2", "12.2"] },
    { "id": 7, "tasks": ["13.1"] },
    { "id": 8, "tasks": ["13.2", "13.3", "14.1"] },
    { "id": 9, "tasks": ["14.2"] },
    { "id": 10, "tasks": ["15"] },
    { "id": 11, "tasks": ["16.1", "16.2"] },
    { "id": 12, "tasks": ["17"] }
  ]
}
```
