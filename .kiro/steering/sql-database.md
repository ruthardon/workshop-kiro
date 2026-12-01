---
inclusion: fileMatch
fileMatchPattern: "**/*.sql"
---

# Bases de Datos Relacionales (SQL Server / PostgreSQL)

Fuente: `docs/ingenieria-estandares-corp.md` sección 5. Las reglas de `pci-security.md` (PAN, SAD, secretos) también aplican.

## Diseño de esquemas
- Toda tabla define `PRIMARY KEY`, `FOREIGN KEY` con política de borrado explícita (`ON DELETE NO ACTION` por defecto en tablas transaccionales) y `NOT NULL` en columnas obligatorias.
- **Prohibido `FLOAT` y `REAL`** para montos, tasas o comisiones. Usar `DECIMAL(19,4)` o `NUMERIC(19,4)`.
- Fechas en **UTC**: `DATETIME2(3)` (SQL Server) o `TIMESTAMPTZ` (PostgreSQL).
- Toda tabla transaccional o maestra incluye `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy` e `IsDeleted` (borrado lógico para datos auditables).
- PAN: nunca en claro. Si se persiste por requisito aprobado, cifrado AES-256 con llaves en KMS/HSM, más hash `HMAC-SHA256` con salt para búsqueda. Nunca guardar CVV/CVC/CID, banda magnética ni PIN. Columnas de auditoría muestran el PAN enmascarado (6 primeros y 4 últimos).

## Rendimiento y consultas
- **Prohibido `SELECT *`** en código de aplicación, vistas y procedimientos almacenados. Listar las columnas.
- **Prohibido concatenar strings** para construir SQL (SQL Injection). El acceso desde C# usa parámetros tipados (EF Core o Dapper).
- Indexar columnas frecuentes en `WHERE`, `JOIN` y `ORDER BY` (en especial llaves foráneas y fechas de corte de batch). Evitar la sobre-indexación en tablas con muchos `INSERT`/`UPDATE`.
- En procedimientos y scripts de conciliación, **prohibidos `CURSOR` y bucles `WHILE` fila por fila**. Usar operaciones por conjuntos: `MERGE`, `UPDATE ... FROM`, CTEs.

## Transacciones y migraciones
- Transacciones explícitas (`BEGIN TRANSACTION`) lo más cortas posible. Sin llamadas a servicios externos ni esperas de usuario dentro de ellas (previene *deadlocks*).
- Todo cambio de esquema va en scripts de migración **versionados, idempotentes y reversibles** (EF Core Migrations, Flyway o Liquibase). **Prohibido** modificar esquemas directamente en producción.
