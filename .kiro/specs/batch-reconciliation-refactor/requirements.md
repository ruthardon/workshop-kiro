# Requirements Document

## Introduction

Este documento define los requisitos para refactorizar el proceso batch de conciliación nocturna (`BatchProcessor`, proyecto `workshop-kiro/src/BatchPagos`) con el fin de mejorar su rendimiento, su uso de memoria y su tolerancia a fallos, y de alinearlo con los estándares corporativos (`workshop-kiro/docs/ingenieria-estandares-corp.md`) y con los archivos de steering en `workshop-kiro/.kiro/steering/` (`dotnet-batch-standards.md`, `pci-security.md`, `sql-database.md`).

Estado actual (`Program.cs`, `db/init.sql`):

- Lee todo el CSV con `File.ReadAllLines`.
- Procesa las filas de forma secuencial, sin `CancellationToken`.
- Abre una conexión a PostgreSQL por fila para consultar el estado del cliente (N+1) y otra para insertar, ambas con `.Wait()`, `.Result` o llamadas síncronas.
- Simula la latencia de la API externa con `Thread.Sleep` y emite una notificación por fila.
- Incluye la cadena de conexión y una URL de webhook con API key en el código fuente.
- Registra con `Console.WriteLine`.
- Captura `Exception` sin registrarla.
- Todo el código, incluida la lógica de negocio, está en `Program.cs`.
- La tabla `processed_transactions` no tiene columnas de auditoría ni `BatchDate`, usa `NUMERIC(14,2)` y no existe tabla de errores.
- El proyecto apunta a `net9.0`, mientras que el estándar corporativo define .NET 8.

Alcance: el código del batch, el esquema de base de datos asociado, la configuración de ejecución (`docker-compose.yml`) y las pruebas. Fuera de alcance: cambios en las reglas de negocio de validación y comisión (se conservan sin cambio), el frontend Angular y la integración real con un broker o servicio externo distinto del webhook existente.

## Glossary

- **BatchProcessor**: Proceso batch de conciliación nocturna que lee el archivo de transacciones diarias, valida, enriquece, calcula comisiones, persiste y notifica.
- **Archivo_Transacciones**: Archivo CSV con columnas `transaction_id,customer_id,amount,currency,timestamp,merchant`, ubicado en la ruta configurada.
- **Transaccion**: Registro de una fila del Archivo_Transacciones, representado como `sealed record` inmutable.
- **Lector_Streaming**: Componente productor que lee el Archivo_Transacciones línea por línea mediante `StreamReader` e `IAsyncEnumerable<T>`.
- **Canal**: Instancia acotada de `System.Threading.Channels` que desacopla el Lector_Streaming (productor) de los consumidores.
- **Validador_Transacciones**: Componente que aplica las reglas de validación de una Transaccion.
- **Catalogo_Clientes**: Estructura en memoria `FrozenDictionary<string, string>` con el estado de cada cliente (`ACTIVE`, `VIP`, `BLOCKED`), precargada antes del procesamiento.
- **Calculador_Comision**: Componente que calcula la comisión de una Transaccion.
- **Repositorio_Transacciones**: Componente de acceso a datos que persiste Transacciones procesadas y registros de error en PostgreSQL con consultas parametrizadas.
- **Tabla_Errores**: Tabla `failed_transactions` que funciona como Dead Letter Table para registros rechazados por fallo técnico o por datos corruptos.
- **Notificador_Webhook**: Cliente HTTP tipado, creado con `IHttpClientFactory`, que notifica al servicio externo.
- **Clave_Idempotencia**: Combinación de `TransactionId` y `BatchDate` que identifica de forma única un registro procesado.
- **BatchDate**: Fecha de negocio (UTC, formato `yyyy-MM-dd`) del lote, recibida por configuración o argumento de ejecución.
- **CorrelationId**: Identificador único (GUID) generado por ejecución e incluido en todos los logs y en la cabecera `X-Correlation-Id` de las llamadas HTTP.
- **Opciones_Batch**: Clase `BatchOptions` enlazada mediante `IOptions<T>` con los parámetros `ChunkSize`, `MaxDegreeOfParallelism`, `ChannelCapacity`, `CsvPath`, `BatchDate`, `MaxRetryAttempts` y `HttpTimeoutSeconds`.
- **Politica_Resiliencia**: Política de reintentos con Exponential Backoff y Jitter implementada con `Microsoft.Extensions.Http.Resilience` o `Polly`.
- **Gestor_Secretos**: Fuente externa de secretos (variables de entorno inyectadas por el contenedor o pipeline, Vault o Key Vault corporativo, y `dotnet user-secrets` en desarrollo local).
- **PAN**: Número de cuenta primario de una tarjeta.
- **SAD**: Datos sensibles de autenticación (CVV, CVC, CID, banda magnética, PIN).
- **Resumen_Ejecucion**: Registro final con los contadores de transacciones leídas, procesadas, rechazadas y fallidas, el tiempo total y el pico de memoria.

## Requirements

### Requirement 1: Lectura del archivo por flujo

**User Story:** Como ingeniero de operaciones, quiero que el batch lea el archivo CSV por flujo, para que el consumo de memoria no crezca con el tamaño del archivo.

#### Acceptance Criteria

1. THE Lector_Streaming SHALL leer el Archivo_Transacciones línea por línea mediante `StreamReader` e `IAsyncEnumerable<Transaccion>`.
2. THE BatchProcessor SHALL omitir el uso de `File.ReadAllLines`, `File.ReadAllText` y `MemoryStream` sin límite de tamaño.
3. THE Lector_Streaming SHALL publicar las Transacciones en un Canal acotado cuya capacidad sea el valor `ChannelCapacity` de Opciones_Batch.
4. WHILE el Canal está lleno, THE Lector_Streaming SHALL esperar de forma asíncrona hasta que exista capacidad disponible.
5. WHEN el Lector_Streaming llega al final del Archivo_Transacciones, THE Lector_Streaming SHALL marcar el Canal como completado.
6. WHEN el Archivo_Transacciones tiene 5.000 filas o 5.000.000 de filas, THE BatchProcessor SHALL mantener el uso máximo de memoria administrada por debajo de 200 MB.
7. IF el Archivo_Transacciones no existe o no se puede abrir, THEN THE BatchProcessor SHALL registrar un error con el CorrelationId y la ruta configurada, y finalizar con código de salida distinto de cero.

### Requirement 2: Parseo y modelo de datos inmutable

**User Story:** Como desarrollador, quiero modelos inmutables y un parseo explícito de cada línea, para que los datos corruptos se detecten sin afectar al resto del lote.

#### Acceptance Criteria

1. THE BatchProcessor SHALL representar cada fila del Archivo_Transacciones como un `sealed record` inmutable con los campos `TransactionId`, `CustomerId`, `Amount`, `Currency`, `Timestamp` y `Merchant`.
2. THE BatchProcessor SHALL interpretar el campo `amount` como `decimal` usando `CultureInfo.InvariantCulture`.
3. THE BatchProcessor SHALL interpretar el campo `timestamp` como fecha y hora UTC en formato ISO 8601.
4. IF una fila no tiene exactamente 6 columnas, o el campo `amount` o `timestamp` no puede convertirse a su tipo, THEN THE BatchProcessor SHALL enviar la fila a la Tabla_Errores con el número de línea, el motivo y el CorrelationId, y continuar con la fila siguiente.
5. THE Parser_Transacciones SHALL convertir una Transaccion a su línea CSV mediante un Pretty_Printer.
6. FOR ALL Transacciones válidas, parsear la línea CSV, formatearla con el Pretty_Printer y parsearla de nuevo SHALL producir una Transaccion equivalente (propiedad de ida y vuelta).
7. THE BatchProcessor SHALL omitir la línea de encabezado del Archivo_Transacciones sin contarla como Transaccion.

### Requirement 3: Validación de transacciones

**User Story:** Como analista de conciliación, quiero conservar las reglas de validación actuales, para que el refactor no cambie los resultados de negocio.

#### Acceptance Criteria

1. IF `TransactionId` o `CustomerId` están vacíos o contienen solo espacios, THEN THE Validador_Transacciones SHALL rechazar la Transaccion con el motivo `CAMPOS_OBLIGATORIOS`.
2. IF `Amount` es menor o igual a cero, THEN THE Validador_Transacciones SHALL rechazar la Transaccion con el motivo `MONTO_INVALIDO`.
3. IF `Currency` es distinta de `USD`, `DOP` y `EUR`, THEN THE Validador_Transacciones SHALL rechazar la Transaccion con el motivo `MONEDA_INVALIDA`.
4. WHEN el Validador_Transacciones rechaza una Transaccion, THE BatchProcessor SHALL registrar el motivo y el `TransactionId` en el log estructurado, incrementar el contador de rechazadas y no persistir la Transaccion en `processed_transactions`.
5. THE Validador_Transacciones SHALL exponerse mediante la interfaz `ITransactionValidator` registrada en el contenedor de inyección de dependencias.

### Requirement 4: Enriquecimiento sin consultas N+1

**User Story:** Como ingeniero de rendimiento, quiero precargar los datos de clientes una sola vez, para que el batch no ejecute una consulta por transacción.

#### Acceptance Criteria

1. WHEN el BatchProcessor inicia una ejecución, THE Repositorio_Transacciones SHALL cargar en una sola consulta el estado de todos los clientes en el Catalogo_Clientes antes de leer la primera Transaccion.
2. WHILE el BatchProcessor procesa Transacciones, THE BatchProcessor SHALL resolver el estado del cliente mediante búsqueda en el Catalogo_Clientes con complejidad O(1) y sin consultas adicionales a la base de datos por Transaccion.
3. IF el `CustomerId` de una Transaccion no existe en el Catalogo_Clientes, THEN THE BatchProcessor SHALL asignar el estado `UNKNOWN` y rechazar la Transaccion con el motivo `CLIENTE_NO_HABILITADO`.
4. IF el estado del cliente es `BLOCKED`, THEN THE BatchProcessor SHALL rechazar la Transaccion con el motivo `CLIENTE_NO_HABILITADO`.
5. THE Repositorio_Transacciones SHALL listar explícitamente las columnas en cada consulta y omitir `SELECT *`.
6. THE BatchProcessor SHALL ejecutar el recorrido completo de una ejecución con una única consulta de precarga de clientes, medible por el número de comandos `SELECT` emitidos contra `customers`.

### Requirement 5: Cálculo de comisión

**User Story:** Como analista financiero, quiero que el cálculo de comisión conserve la regla vigente con precisión decimal, para que los montos conciliados no cambien.

#### Acceptance Criteria

1. WHEN `Amount` es menor que 100, THE Calculador_Comision SHALL aplicar una tasa de 0,03.
2. WHEN `Amount` es mayor o igual que 100 y menor que 1000, THE Calculador_Comision SHALL aplicar una tasa de 0,025.
3. WHEN `Amount` es mayor o igual que 1000, THE Calculador_Comision SHALL aplicar una tasa de 0,02.
4. WHEN el estado del cliente es `VIP`, THE Calculador_Comision SHALL dividir la tasa entre 2.
5. THE Calculador_Comision SHALL calcular la comisión como `Amount` por la tasa, usando `decimal` y redondeo a 2 decimales con `Math.Round`.
6. THE Calculador_Comision SHALL evitar el uso de `float` y `double` en cualquier cálculo monetario.
7. FOR ALL Transacciones válidas, la comisión calculada SHALL ser mayor o igual que 0 y menor o igual que `Amount` multiplicado por 0,03.
8. FOR ALL Transacciones válidas, la comisión de un cliente `VIP` SHALL ser menor o igual que la comisión de un cliente `ACTIVE` con el mismo `Amount`.

### Requirement 6: Persistencia por lotes, idempotente y con transacciones cortas

**User Story:** Como ingeniero de operaciones, quiero persistir en lotes y con idempotencia, para que los reintentos no dupliquen registros y la carga a la base de datos sea eficiente.

#### Acceptance Criteria

1. THE Repositorio_Transacciones SHALL agrupar las escrituras en `processed_transactions` en lotes de tamaño `ChunkSize`, con valor permitido entre 25 y 500 registros.
2. IF el valor de `ChunkSize` configurado está fuera del rango de 25 a 500, THEN THE BatchProcessor SHALL rechazar la configuración al arrancar, registrar el error de validación y finalizar con código de salida distinto de cero.
3. WHEN un lote alcanza `ChunkSize` registros, o el Canal se completa con registros pendientes, THE Repositorio_Transacciones SHALL persistir el lote en una sola transacción de base de datos.
4. THE Repositorio_Transacciones SHALL mantener cada transacción de base de datos sin llamadas a servicios externos ni esperas ajenas a la propia escritura del lote.
5. THE Repositorio_Transacciones SHALL usar una instancia de `NpgsqlDataSource` registrada en el contenedor de inyección de dependencias, para reutilizar conexiones en lugar de crear una conexión por fila.
6. THE Repositorio_Transacciones SHALL identificar cada registro persistido por la Clave_Idempotencia (`TransactionId` más `BatchDate`).
7. WHEN el BatchProcessor procesa una Transaccion cuya Clave_Idempotencia ya existe en `processed_transactions`, THE Repositorio_Transacciones SHALL conservar el registro existente sin modificarlo y sin generar un registro duplicado.
8. FOR ALL Archivos_Transacciones, ejecutar el BatchProcessor dos veces con el mismo BatchDate SHALL producir en `processed_transactions` el mismo conjunto de registros que una sola ejecución (idempotencia).
9. THE Repositorio_Transacciones SHALL usar únicamente parámetros tipados en todas las sentencias SQL y omitir la concatenación de cadenas para construir SQL.
10. IF una transacción de base de datos de un lote falla por error no transitorio, THEN THE Repositorio_Transacciones SHALL revertir el lote, registrar el error con el CorrelationId y enviar a la Tabla_Errores las Transacciones del lote con el motivo `ERROR_PERSISTENCIA`.

### Requirement 7: Esquema de base de datos y migraciones

**User Story:** Como DBA, quiero que el esquema cumpla el estándar corporativo y se versione, para que los cambios sean auditables y reversibles.

#### Acceptance Criteria

1. THE Esquema_BD SHALL definir `amount` y `commission` en `processed_transactions` con tipo `NUMERIC(19,4)`.
2. THE Esquema_BD SHALL definir en `processed_transactions` la columna `batch_date` de tipo `DATE NOT NULL` y la clave primaria compuesta (`transaction_id`, `batch_date`).
3. THE Esquema_BD SHALL incluir en `processed_transactions`, `customers` y `failed_transactions` las columnas de auditoría `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy` e `IsDeleted`, con las marcas de tiempo en `TIMESTAMPTZ` almacenadas en UTC.
4. THE Esquema_BD SHALL definir la tabla `failed_transactions` con las columnas `transaction_id`, `batch_date`, `line_number`, `reason`, `correlation_id`, y SHALL almacenar en ella solo identificadores y motivos, sin PAN ni SAD.
5. THE Esquema_BD SHALL declarar una clave foránea de `processed_transactions.customer_id` hacia `customers.customer_id` con la política `ON DELETE NO ACTION`.
6. THE Esquema_BD SHALL incluir un índice sobre `processed_transactions (batch_date)` y un índice sobre `processed_transactions (customer_id)`.
7. THE Esquema_BD SHALL aplicarse mediante scripts de migración versionados, idempotentes y reversibles, y `db/init.sql` SHALL dejar de ser el único mecanismo de cambio de esquema.
8. THE Scripts_SQL SHALL omitir `CURSOR`, bucles `WHILE` fila por fila y `SELECT *`.
9. WHEN se aplica una migración sobre un esquema que ya la contiene, THE Esquema_BD SHALL permanecer sin cambios y sin errores.

### Requirement 8: Notificación al servicio externo

**User Story:** Como integrador, quiero que las notificaciones usen un cliente HTTP tipado y resiliente, para que fallos transitorios no pierdan notificaciones ni bloqueen hilos.

#### Acceptance Criteria

1. THE Notificador_Webhook SHALL registrarse mediante `AddHttpClient<TClient, TImplementation>()` y omitir `new HttpClient()`.
2. WHEN el BatchProcessor persiste un lote con éxito, THE Notificador_Webhook SHALL enviar la notificación del lote después de confirmar la transacción de base de datos.
3. THE Notificador_Webhook SHALL agrupar las notificaciones en mensajes de entre 25 y 500 registros por llamada.
4. THE Notificador_Webhook SHALL incluir la cabecera `X-Correlation-Id` con el CorrelationId en cada llamada.
5. WHEN la respuesta HTTP es 429, 502, 503 o 504, o se produce un fallo temporal de red, THE Politica_Resiliencia SHALL reintentar la llamada hasta `MaxRetryAttempts` veces con Exponential Backoff y Jitter.
6. IF la notificación falla después de agotar los reintentos, THEN THE BatchProcessor SHALL registrar el error con el CorrelationId, enviar los `TransactionId` del lote a la Tabla_Errores con el motivo `ERROR_NOTIFICACION` y continuar con el lote siguiente.
7. THE Notificador_Webhook SHALL aplicar un tiempo de espera de `HttpTimeoutSeconds` segundos a cada llamada HTTP.
8. THE Notificador_Webhook SHALL validar los certificados TLS y usar TLS 1.2 o superior.
9. THE BatchProcessor SHALL omitir el uso de `Thread.Sleep`, `.Result`, `.Wait()` y `Task.Run()` sobre operaciones de E/S.

### Requirement 9: Concurrencia controlada y asincronía de extremo a extremo

**User Story:** Como ingeniero de rendimiento, quiero procesar con paralelismo acotado, para que el tiempo total disminuya sin saturar la base de datos ni los hilos.

#### Acceptance Criteria

1. THE BatchProcessor SHALL ejecutar toda la cadena de lectura, validación, persistencia y notificación con `async/await` de extremo a extremo.
2. THE BatchProcessor SHALL procesar lotes en paralelo mediante `Parallel.ForEachAsync` o `SemaphoreSlim`, con el grado de paralelismo igual al valor `MaxDegreeOfParallelism` de Opciones_Batch.
3. WHERE `MaxDegreeOfParallelism` no está configurado, THE BatchProcessor SHALL usar el valor `Environment.ProcessorCount * 2`.
4. IF `MaxDegreeOfParallelism` es menor que 1, THEN THE BatchProcessor SHALL rechazar la configuración al arrancar y finalizar con código de salida distinto de cero.
5. THE BatchProcessor SHALL nombrar con el sufijo `Async` todos los métodos que retornen `Task`, `Task<T>`, `ValueTask` o `IAsyncEnumerable<T>`.
6. WHEN el BatchProcessor procesa el Archivo_Transacciones de 5.000 filas, THE BatchProcessor SHALL completar la ejecución en un tiempo menor al 20 % del tiempo de la implementación actual medido en el mismo entorno.

### Requirement 10: Cancelación y apagado elegante

**User Story:** Como ingeniero de operaciones, quiero que el batch se detenga de forma ordenada ante una señal de cancelación, para que no queden lotes a medias ni datos inconsistentes.

#### Acceptance Criteria

1. THE BatchProcessor SHALL declarar `CancellationToken cancellationToken = default` como último parámetro en cada método asíncrono.
2. THE BatchProcessor SHALL propagar el `CancellationToken` a toda operación de E/S de archivos, base de datos, HTTP y canales.
3. WHEN el proceso recibe `SIGTERM` o `Ctrl+C`, THE BatchProcessor SHALL cancelar el `CancellationToken` mediante `IHostApplicationLifetime`.
4. WHEN el `CancellationToken` se cancela, THE BatchProcessor SHALL dejar de leer nuevas Transacciones, finalizar o revertir el lote en curso en una transacción completa y registrar el Resumen_Ejecucion con el estado `CANCELADO`.
5. WHEN el BatchProcessor se cancela, THE BatchProcessor SHALL finalizar en un máximo de 30 segundos.
6. WHEN el BatchProcessor se ejecuta de nuevo con el mismo BatchDate después de una cancelación, THE BatchProcessor SHALL completar el procesamiento de las Transacciones pendientes sin duplicar las ya persistidas.

### Requirement 11: Aislamiento de fallos y manejo de excepciones

**User Story:** Como analista de conciliación, quiero que un registro defectuoso no detenga el lote ni se pierda en silencio, para poder revisar cada fallo.

#### Acceptance Criteria

1. IF el procesamiento de una Transaccion individual lanza una excepción, THEN THE BatchProcessor SHALL registrar el error con el `TransactionId`, el número de línea y el CorrelationId, enviar el registro a la Tabla_Errores y continuar con la Transaccion siguiente.
2. THE BatchProcessor SHALL omitir cualquier bloque `catch (Exception)` que no registre el error ni lo relance.
3. IF el número de registros enviados a la Tabla_Errores supera el umbral `MaxErrorPercent` de Opciones_Batch, THEN THE BatchProcessor SHALL detener la ejecución, registrar el motivo y finalizar con código de salida distinto de cero.
4. IF la conexión a PostgreSQL falla con un error transitorio, THEN THE Politica_Resiliencia SHALL reintentar la operación hasta `MaxRetryAttempts` veces con Exponential Backoff y Jitter.
5. WHEN una excepción se registra, THE BatchProcessor SHALL excluir del mensaje de log los valores de tarjeta, los secretos y los objetos completos que contengan PII.
6. FOR ALL Transacciones leídas del Archivo_Transacciones, la suma de procesadas, rechazadas y fallidas SHALL ser igual al total de Transacciones leídas (invariante del Resumen_Ejecucion).

### Requirement 12: Gestión de secretos y configuración

**User Story:** Como oficial de seguridad, quiero eliminar los secretos del código y de los archivos versionados, para cumplir con PCI DSS.

#### Acceptance Criteria

1. THE BatchProcessor SHALL obtener la cadena de conexión a PostgreSQL y la URL y credenciales del webhook desde `IConfiguration` y `IOptions<T>`.
2. THE BatchProcessor SHALL mantener los secretos fuera de archivos `.cs`, `.sql`, `appsettings.json` y `docker-compose.yml`.
3. WHERE el entorno es producción, THE BatchProcessor SHALL leer los secretos desde el Gestor_Secretos mediante variables de entorno inyectadas en tiempo de ejecución.
4. WHERE el entorno es desarrollo local, THE BatchProcessor SHALL leer los secretos desde `dotnet user-secrets`.
5. THE BatchProcessor SHALL transmitir la API key del webhook en una cabecera HTTP y omitirla de la URL.
6. IF falta un secreto obligatorio al arrancar, THEN THE BatchProcessor SHALL registrar el nombre de la clave faltante sin su valor y finalizar con código de salida distinto de cero.
7. THE BatchProcessor SHALL establecer la conexión a PostgreSQL con cifrado TLS 1.2 o superior en entornos distintos de desarrollo local.
8. THE BatchProcessor SHALL leer los parámetros de Opciones_Batch desde `appsettings.json` y permitir su sustitución mediante variables de entorno.
9. THE Repositorio de código SHALL excluir de los archivos versionados las credenciales actuales (`batch_pass` y `sk_live_123456789`), y THE equipo SHALL rotar dichas credenciales por haber estado expuestas.

### Requirement 13: Cumplimiento PCI DSS en datos y logs

**User Story:** Como oficial de cumplimiento, quiero que el batch no exponga datos de tarjeta, para cumplir los Requisitos 3 y 10 de PCI DSS v4.0.

#### Acceptance Criteria

1. THE BatchProcessor SHALL omitir el almacenamiento de SAD en base de datos, logs y variables globales.
2. IF el Archivo_Transacciones contiene una columna con un PAN o con SAD, THEN THE BatchProcessor SHALL rechazar la carga de ese campo y registrar un evento de seguridad sin el valor del campo.
3. WHERE un PAN se muestra en logs o en columnas de auditoría, THE BatchProcessor SHALL enmascararlo mostrando únicamente los primeros 6 y los últimos 4 dígitos.
4. WHERE el negocio aprueba persistir un PAN, THE Repositorio_Transacciones SHALL cifrarlo con AES-256 usando llaves gestionadas en un KMS o HSM corporativo y almacenar un hash `HMAC-SHA256` con salt para búsquedas.
5. THE BatchProcessor SHALL registrar eventos con `ILogger<T>` y logs estructurados, e incluir el CorrelationId en cada entrada.
6. THE BatchProcessor SHALL omitir `Console.WriteLine` en el código de producción.
7. THE BatchProcessor SHALL registrar objetos con propiedades individuales (`TransactionId`, `CustomerId`, motivo) y omitir la serialización de objetos completos de Transaccion en los logs.
8. FOR ALL cadenas que coinciden con un patrón de PAN de 13 a 19 dígitos, la función de enmascaramiento SHALL producir una salida cuyos únicos dígitos visibles son los primeros 6 y los últimos 4 (propiedad de enmascaramiento).

### Requirement 14: Estructura del código, inyección de dependencias y estándares C#

**User Story:** Como desarrollador, quiero una estructura modular basada en DI, para que el código sea mantenible y verificable por pruebas unitarias.

#### Acceptance Criteria

1. THE Program.cs SHALL contener únicamente la configuración del Host, el registro de dependencias y el arranque del BatchProcessor.
2. THE BatchProcessor SHALL separar las responsabilidades en componentes con interfaces: `ITransactionReader`, `ITransactionValidator`, `ICommissionCalculator`, `ITransactionRepository`, `IWebhookNotifier` e `IBatchOrchestrator`.
3. THE BatchProcessor SHALL registrar cada componente en `IServiceCollection` con el ciclo de vida adecuado y consumirlo mediante su interfaz.
4. THE BatchProcessor SHALL omitir la instanciación con `new` de servicios de infraestructura dentro de la lógica de negocio.
5. THE BatchProcessor SHALL nombrar tipos, métodos y propiedades en `PascalCase`, variables locales y parámetros en `camelCase`, campos privados con prefijo `_` y `camelCase`, e interfaces con prefijo `I`.
6. THE BatchProcessor SHALL definir los DTOs y registros de archivo como `sealed record` o `readonly record struct`.
7. THE Proyecto BatchPagos SHALL tener como `TargetFramework` el definido por el estándar corporativo (.NET 8, `net8.0`) y la imagen base del `Dockerfile` SHALL coincidir con esa versión.
8. THE Proyecto BatchPagos SHALL habilitar `Nullable` en el archivo `.csproj`.

### Requirement 15: Observabilidad y resumen de ejecución

**User Story:** Como ingeniero de operaciones, quiero métricas y un resumen por ejecución, para verificar la mejora de rendimiento y diagnosticar fallos.

#### Acceptance Criteria

1. WHEN el BatchProcessor inicia una ejecución, THE BatchProcessor SHALL generar un CorrelationId único y registrar el BatchDate, la ruta del archivo y los valores efectivos de Opciones_Batch, con exclusión de secretos.
2. WHEN el BatchProcessor finaliza una ejecución, THE BatchProcessor SHALL registrar el Resumen_Ejecucion con los contadores de leídas, procesadas, rechazadas y fallidas, el tiempo total, el rendimiento en transacciones por segundo y el pico de memoria.
3. WHEN el BatchProcessor finaliza sin fallos que superen el umbral `MaxErrorPercent`, THE BatchProcessor SHALL terminar con código de salida 0.
4. WHILE el BatchProcessor procesa el archivo, THE BatchProcessor SHALL registrar el progreso cada 1.000 Transacciones leídas, sin registrar un mensaje por cada Transaccion.
5. THE BatchProcessor SHALL registrar cada mensaje de log con el nivel adecuado (`Information`, `Warning`, `Error`) y plantillas de mensaje con propiedades nombradas.

### Requirement 16: Pruebas automatizadas y verificación del refactor

**User Story:** Como líder técnico, quiero pruebas automatizadas, para demostrar que el refactor conserva el comportamiento y cumple los estándares.

#### Acceptance Criteria

1. THE Proyecto de pruebas SHALL incluir pruebas unitarias para el Validador_Transacciones, el Calculador_Comision y el parseo de Transacciones.
2. THE Proyecto de pruebas SHALL incluir pruebas basadas en propiedades para el cálculo de comisión, la ida y vuelta del parseo y el formateo de Transacciones, el enmascaramiento de PAN y la idempotencia de la persistencia.
3. THE Proyecto de pruebas SHALL incluir una prueba de integración contra PostgreSQL que ejecute el BatchProcessor sobre `data/transacciones_diarias.csv` y verifique que `processed_transactions` contiene los mismos registros y comisiones que la implementación original para las filas válidas.
4. THE Proyecto de pruebas SHALL incluir pruebas de integración con 1 a 3 ejemplos para la política de reintentos del Notificador_Webhook, la cancelación y la Tabla_Errores.
5. WHEN se ejecuta el análisis estático del código del BatchProcessor, THE pipeline SHALL reportar cero apariciones de `File.ReadAllLines`, `File.ReadAllText`, `.Result`, `.Wait()`, `Thread.Sleep`, `Console.WriteLine`, `new HttpClient()` y `catch (Exception)` sin registro o relanzamiento.
6. WHEN se ejecuta el BatchProcessor con el mismo Archivo_Transacciones antes y después del refactor, THE pipeline SHALL reportar en el Resumen_Ejecucion los mismos totales de rechazadas por validación y los mismos montos de comisión para cada `TransactionId` procesado.
