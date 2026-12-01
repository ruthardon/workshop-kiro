# Manual Corporativo de Arquitectura, Desarrollo Full-Stack y Cumplimiento PCI DSS
**Versión:** 5.1 | **Ámbito:** Backend (.NET 8), Frontend (Angular), Bases de Datos (SQL) | **Clasificación:** Uso Interno Obligatorio

---

## 1. Propósito y Alcance
Este documento establece los lineamientos técnicos obligatorios para todo el desarrollo de software dentro de la organización. El incumplimiento de las secciones de seguridad, arquitectura de datos y manejo de información financiera invalida el paso a producción de cualquier artefacto.

---

## 2. Arquitectura y Diseño de Procesos Batch (Backend .NET 8)
Todo proceso batch o de ingestión masiva de datos (conciliaciones, facturación, liquidaciones) debe diseñarse bajo principios de alta disponibilidad, baja huella de memoria y tolerancia a fallos.

### 2.1 Gestión de Memoria y Streaming
* **Prohibición de carga completa en memoria:** Queda estrictamente prohibido leer archivos completos en memoria utilizando `File.ReadAllLines()`, `File.ReadAllText()` o `MemoryStream` sin límites.
* **Procesamiento por flujo (Streaming):** Utilizar `StreamReader` combinado con iteradores asíncronos (`IAsyncEnumerable<T>`) o `System.Threading.Channels` para desacoplar la lectura (Productor) del procesamiento (Consumidor).
* **Límite de tamaño de lote (Chunking):** Las operaciones de escritura hacia bases de datos (`SqlBulkCopy`, `AddRangeAsync`) o brókeres de mensajería (RabbitMQ, Kafka, Service Bus) deben agruparse en lotes de entre **25 y 500 registros** máximo por transacción.

### 2.2 Concurrencia y Paralelismo Controlado
* **Prohibición de bloqueo de hilos:** Nunca utilizar `.Result`, `.Wait()` o `Task.Run()` sobre operaciones I/O-bound. Toda la cadena de ejecución debe ser asíncrona de extremo a extremo (`async/await`).
* **Control de grado de paralelismo:** Para procesamiento paralelo, utilizar `Parallel.ForEachAsync` o `SemaphoreSlim` configurando explícitamente `MaxDegreeOfParallelism` (valor recomendado: `Environment.ProcessorCount * 2`, configurable vía `appsettings.json`).
* **Prevención de consultas N+1:** Antes de iterar sobre un lote de transacciones, los datos maestros repetitivos deben precargarse en estructuras en memoria de acceso $O(1)$ (`Dictionary<TKey, TValue>` o `FrozenDictionary`).

### 2.3 Resiliencia y Apagado Elegante (Graceful Shutdown)
* **Propagación de CancellationToken:** Todo método asíncrono debe recibir `CancellationToken cancellationToken = default` como último parámetro y propagarlo a todas las llamadas de E/S (HTTP, Base de Datos, Sistemas de Archivos, Mensajería).
* **Políticas de reintento:** Toda comunicación externa debe estar envuelta en políticas de resiliencia (`Microsoft.Extensions.Http.Resilience` o `Polly`) con *Exponential Backoff + Jitter* para errores transitorios (HTTP 429, 502, 503, 504 y bloqueos temporales de red/BD).
* **Idempotencia:** Cada registro procesado debe contar con una llave de idempotencia (`TransactionId` + `BatchDate`) para evitar cargos o registros duplicados en reintentos.

---

## 3. Estándares de Codificación en C# (.NET 8)

### 3.1 Estructura y Principios SOLID
* **Inyección de Dependencias (DI):** Prohibido instanciar servicios de infraestructura o clientes HTTP con `new` dentro de la lógica de negocio. Todo servicio debe registrarse en `IServiceCollection` con el ciclo de vida adecuado (`Singleton`, `Scoped`, `Transient`) y consumirse mediante interfaces.
* **Uso de `IHttpClientFactory`:** Prohibido instanciar `new HttpClient()` directamente para evitar el agotamiento de sockets (*Socket Exhaustion*). Utilizar clientes tipados mediante `AddHttpClient<TClient, TImplementation>()`.
* **Separación de responsabilidades:** `Program.cs` únicamente debe contener la configuración del *Host*, registro de dependencias y arranque. Ninguna regla de negocio puede residir en `Program.cs`.
* **Inmutabilidad en DTOs:** Los modelos de transferencia de datos y registros de archivos deben definirse como `sealed record` o `readonly record struct`.

### 3.2 Convenciones de Nomenclatura y Estilo
* **Tipos, Métodos y Propiedades:** `PascalCase` (ej. `SettlementBatchService`, `ProcessTransactionAsync`).
* **Interfaces:** Prefijo `I` seguido de `PascalCase` (ej. `ITransactionValidator`).
* **Variables locales y parámetros:** `camelCase` (ej. `batchSize`, `customerId`).
* **Campos privados de clase:** Prefijo `_` seguido de `camelCase` (ej. `_logger`, `_messagePublisher`).
* **Sufijo Async:** Todo método que retorne `Task`, `Task<T>`, `ValueTask` o `IAsyncEnumerable<T>` debe terminar con `Async`.

### 3.3 Manejo de Excepciones
* **Prohibición de bloques vacíos:** Queda estrictamente prohibido capturar `Exception` sin registrar el error o relanzarlo (`catch (Exception) { }` es motivo de rechazo inmediato).
* **Aislamiento de fallos en Batch:** El fallo de un registro individual por datos corruptos no debe abortar todo el lote; debe enviarse a una cola/tabla de errores (*Dead Letter Queue / Table*) y continuar con el resto.

---

## 4. Estándares de Desarrollo Frontend (Angular 17+)

### 4.1 Arquitectura y Organización
* **Standalone Components:** Todo nuevo componente, directiva o pipe debe ser `standalone: true`. Queda prohibida la creación de nuevos `NgModules` heredados salvo integración estricta con librerías de terceros sin soporte.
* **Arquitectura Feature-Driven:** El código debe organizarse por dominios de negocio (`/features/settlements`, `/features/transactions`) con carga perezosa (*Lazy Loading* mediante `loadComponent` o `loadChildren`). Los elementos compartidos residen en `/shared` (componentes tontos/presentacionales) y servicios transversales en `/core`.
* **Smart vs. Dumb Components:** Separar componentes contenedores (inyectan servicios, manejan estado y llamadas HTTP) de componentes presentacionales (solo reciben datos vía `input()` y emiten eventos vía `output()`).

### 4.2 Gestión de Estado y Reactividad
* **Angular Signals como estándar:** Priorizar `signal()`, `computed()` y `effect()` para el estado local y derivado de la interfaz. Reservar **RxJS** para flujos de eventos asíncronos complejos, llamadas HTTP y combinación de streams.
* **Prevención de fugas de memoria (Memory Leaks):** Queda estrictamente prohibido suscribirse manualmente a Observables (`.subscribe()`) sin gestionar su ciclo de vida. Se debe usar el pipe `async`, `toSignal()`, o el operador `takeUntilDestroyed()`.
* **Change Detection:** Todo componente debe configurarse con `changeDetection: ChangeDetectionStrategy.OnPush` para optimizar el renderizado del DOM.

### 4.3 Tipado Estricto y Calidad de Código
* **Cero uso de `any`:** El archivo `tsconfig.json` debe operar en modo `strict: true`. El uso de `any` está prohibido; utilizar `unknown` con *Type Guards* o interfaces estrictas.
* **Control Flow moderno:** Utilizar la sintaxis nativa de plantillas (`@if`, `@for` con `track` obligatorio, `@switch`) en lugar de directivas estructurales antiguas (`*ngIf`, `*ngFor`).
* **Interceptores Funcionales:** La inyección de tokens de autorización (`Bearer`), manejo global de errores HTTP y cabeceras de trazabilidad (`X-Correlation-Id`) debe centralizarse mediante `HttpInterceptorFn`.

---

## 5. Estándares de Bases de Datos Relacionales (SQL Server / PostgreSQL)

### 5.1 Diseño de Esquemas y Modelado
* **Integridad Referencial:** Toda tabla debe definir explícitamente su `PRIMARY KEY`, claves foráneas (`FOREIGN KEY`) con políticas explícitas de borrado (`ON DELETE NO ACTION` por defecto en tablas transaccionales) y restricciones `NOT NULL` en columnas obligatorias.
* **Tipos de datos financieros:** Queda estrictamente prohibido usar `FLOAT` o `REAL` para montos monetarios, tasas o comisiones. Se debe utilizar `DECIMAL(19, 4)` o `NUMERIC(19, 4)` para garantizar precisión exacta.
* **Fechas y Zonas Horarias:** Todas las marcas de tiempo deben almacenarse en **UTC** utilizando `DATETIME2(3)` (SQL Server) o `TIMESTAMPTZ` (PostgreSQL).
* **Columnas de Auditoría Obligatorias:** Toda tabla transaccional o maestra debe incluir: `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy` y `IsDeleted` (borrado lógico para datos auditables).

### 5.2 Rendimiento y Optimización de Consultas
* **Prohibición de `SELECT *`:** Toda consulta en código de aplicación, vistas o procedimientos almacenados debe especificar explícitamente las columnas requeridas.
* **Consultas Parametrizadas:** Prohibida la concatenación dinámica de strings para construir SQL (prevención de *SQL Injection*). Todo acceso desde C# debe usar parámetros tipados (EF Core o Dapper).
* **Estrategia de Indexación:** Toda columna utilizada frecuentemente en cláusulas `WHERE`, `JOIN` u `ORDER BY` (especialmente llaves foráneas y fechas de corte de batch) debe contar con índices apropiados, evitando la sobre-indexación en tablas con alta frecuencia de escritura (`INSERT`/`UPDATE`).
* **Operaciones Set-Based (Conjuntos):** En procedimientos almacenados o scripts SQL de conciliación, prohibido el uso de cursores (`CURSOR`) o bucles `WHILE` fila por fila; todas las transformaciones deben ejecutarse mediante operaciones basadas en conjuntos (`MERGE`, `UPDATE ... FROM`, CTEs).

### 5.3 Gestión de Transacciones y Migraciones
* **Transacciones cortas:** Mantener las transacciones explícitas (`BEGIN TRANSACTION`) lo más breves posible, evitando llamadas a servicios externos o esperas de usuario dentro de un bloque transaccional para prevenir bloqueos (*Deadlocks*).
* **Control de versiones de esquema:** Todo cambio en estructura de base de datos debe realizarse mediante scripts de migración versionados, idempotentes y reversibles (EF Core Migrations, Flyway o Liquibase). Prohibido modificar esquemas directamente en producción.

---

## 6. Seguridad y Cumplimiento PCI DSS (v4.0) - Transversal
Aplica obligatoriamente a **Backend, Frontend y Bases de Datos**:

### 6.1 Protección de Datos de Tarjeta (Requisito 3 de PCI DSS)
* **Prohibición de almacenamiento de SAD:** Nunca almacenar el código **CVV / CVC / CID**, banda magnética o PIN en bases de datos, logs, variables globales o almacenamiento del navegador (`localStorage` / `sessionStorage`).
* **Enmascaramiento del PAN:** Tanto en respuestas de API, vistas de Angular como en columnas de consulta SQL de auditoría, el número de tarjeta debe mostrarse enmascarado mostrando solo los primeros 6 y últimos 4 dígitos (`453201******8899`).
* **Cifrado a nivel de columna y reposo (Database):** Si por requisito de negocio aprobado se persiste un PAN, debe almacenarse cifrado mediante **AES-256** utilizando llaves gestionadas externamente en un **KMS Corporativo / HSM** (junto con cifrado transparente de datos TDE), acompañado de un hash indexable (`HMAC-SHA256` con *salt*) para búsquedas sin descifrar toda la tabla.

### 6.2 Seguridad en Frontend (Requisito 6.4.3 y 11.6.1 de PCI DSS)
* **Prohibición de manipulación directa de PAN en formularios propios:** La captura de tarjetas en Angular debe delegarse a iframes alojados por la pasarela certificada (*Hosted Fields* / Tokenización directa) para mantener la aplicación fuera del alcance SAQ-D.
* **Sanitización XSS:** Prohibido el uso de `bypassSecurityTrustHtml` en Angular. Todo contenido dinámico debe ser sanitizado por el framework.
* **Control de Scripts de Terceros:** Todo script externo cargado en `index.html` debe contar con integridad de subrecursos (**SRI** - atributo `integrity`) y estar inventariado bajo políticas estrictas de **Content Security Policy (CSP)**.

### 6.3 Gestión de Secretos, Criptografía y Logs (Requisitos 3, 4 y 10)
* **Cero secretos en código o frontend:** Prohibido almacenar credenciales, cadenas de conexión, tokens o llaves de API en archivos `.cs`, `.ts`, `.sql`, `appsettings.json` o `environment.ts`.
* **Inyección externa de configuración y secretos:** En entornos productivos, los secretos deben inyectarse en tiempo de ejecución desde un **Gestor de Secretos Centralizado** (ej. HashiCorp Vault, Key Vault corporativo o almacenes de secretos del orquestador) o mediante variables de entorno seguras inyectadas por el pipeline/contenedor, mapeándose en .NET exclusivamente vía `IConfiguration` y el patrón `IOptions<T>`. En desarrollo local se debe utilizar `dotnet user-secrets`.
* **Cifrado en tránsito:** Toda comunicación entre servicios, bases de datos y APIs externas debe forzar **TLS 1.2 o superior** (prohibido deshabilitar la validación de certificados SSL/TLS en `HttpClientHandler`).
* **Sanitización de Logs:** Prohibido el uso de `Console.WriteLine` (C#) o `console.log` (Angular) en código productivo. Los logs estructurados (`ILogger<T>`) deben incluir un `CorrelationId` único por ejecución y nunca imprimir objetos completos que contengan datos de tarjeta o PII.