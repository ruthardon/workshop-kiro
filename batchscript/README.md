# Batch nocturno de transacciones (codigo semilla con malas practicas)

Lee `data/transacciones_diarias.csv`, valida, enriquece con el estado del cliente (Postgres),
calcula comision, guarda en `processed_transactions` y "notifica" a un webhook simulado.

## Ejecutar
```bash
docker compose up -d db                      # Postgres + esquema + 500 clientes (db/init.sql)
./scripts/generate-csv.sh 5000               # genera el CSV (usa 10000 para mas carga)
docker compose run --rm app                  # construye y corre el batch
docker exec batch-db psql -U batch_user -d pagos -c "select count(*) from processed_transactions"
docker compose down -v                       # limpiar todo
```

## Dolores sembrados en `src/BatchPagos/Program.cs`
1. `File.ReadAllLines` carga todo el CSV en memoria.
2. `foreach` secuencial con `.Result`, `.Wait()` y `Thread.Sleep`.
3. N+1: una consulta (y una conexion) de cliente por transaccion.
4. `Console.WriteLine` en vez de `ILogger<T>`; sin `CancellationToken`; `catch (Exception) {}` silencioso; credenciales hardcodeadas.
5. Todo en `Program.cs`, sin inyeccion de dependencias.

Referencia: 5,000 filas tardan ~2.5 min (4712 OK, 268 rechazadas, 20 errores silenciosos).

## Como se calcula la comision
Se aplica solo a transacciones validas cuyo cliente esta habilitado (`ACTIVE` o `VIP`).

1. Se elige la tasa base segun el monto:

| Monto | Tasa base |
|---|---|
| menor a 100 | 3% |
| de 100 a menos de 1,000 | 2.5% |
| 1,000 o mas | 2% |

2. Si el cliente es `VIP`, la tasa se reduce a la mitad (1.5%, 1.25% o 1%).
3. `comision = Math.Round(monto * tasa, 2)`.

Ejemplos:
- 50.00 con cliente ACTIVE: 50 x 3% = 1.50
- 660.93 con cliente VIP: 660.93 x 1.25% = 8.26
- 1,522.34 con cliente ACTIVE: 1,522.34 x 2% = 30.45

Se rechazan (sin comision ni registro en BD) las transacciones con monto menor o igual a 0, moneda distinta de USD/DOP/EUR, o cliente `BLOCKED` o inexistente.

## Configuracion, secretos y TLS
Orden de precedencia: `appsettings.json` < user-secrets (solo Development) < variables de entorno < argumentos.
`appsettings.json` contiene solo parametros no secretos (`Batch:*`, `Webhook:Url`); cualquiera se sobrescribe con `Batch__ChunkSize=200`, etc.

**Desarrollo (user-secrets):**
```bash
cd src/BatchPagos
dotnet user-secrets set "ConnectionStrings:Postgres" "Host=localhost;Database=pagos;Username=batch_user;Password=<pwd>"
dotnet user-secrets set "Webhook:ApiKey" "<api-key>"
dotnet run -- --Batch:BatchDate=2025-01-15
```

**Produccion (variables de entorno):** `ConnectionStrings__Postgres`, `Webhook__ApiKey`, `Webhook__Url`, `Batch__BatchDate`. Nunca en el repositorio ni en `docker-compose.yml` (este toma los valores de `.env`).

**BatchDate:** `Batch:BatchDate` (`yyyy-MM-dd`) por configuracion, variable `Batch__BatchDate` (en compose: `BATCH_DATE`) o argumento `--Batch:BatchDate=...`. Si no se indica, se usa la fecha UTC actual.

**TLS:** cuando el entorno no es `Development` (`DOTNET_ENVIRONMENT`, por defecto `Production`), la conexion a PostgreSQL usa `SSL Mode=Require` como minimo (se respeta `VerifyCA`/`VerifyFull` si ya estan en la cadena; se recomienda `VerifyFull`) y la version de TLS la negocia .NET 8 con el sistema operativo (TLS 1.2+). Npgsql 8 no permite fijar `SslProtocols`; configure en el servidor `ssl_min_protocol_version = 'TLSv1.2'` (valor por defecto de PostgreSQL 12+). El `docker-compose.yml` local define `DOTNET_ENVIRONMENT=Development` porque su Postgres no usa TLS.
