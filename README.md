# PosDemo.GraphQl — backend demo del dominio `pos`

Microservicio GraphQL mínimo (.NET 10 + HotChocolate 15 + Dapper) que expone datos
**reales** de ventas POS desde SQL Server. Es la fuente que el **Query Engine (QE)** consulta
cuando ejecuta un Plan con `sourceAdapter: graphql` sobre el dominio `pos`.

> Este proyecto es **externo a QE**: se usa únicamente para pruebas e2e en desarrollo del
> adaptador GraphQL del Query Engine. Vive en su propio repo y no forma parte del release de QE.

```
QE  --(POST /graphql, header X-Identity-Context)-->  PosDemo.GraphQl :5290
                                                            |
                                                            v  Dapper / SqlClient
                                                      SQL Server :1433  (BD G70401)
                                                            |
                                                            v
                                                      dbo.vw_pos_demo
```

## Estructura

| Ruta | Qué es |
|------|--------|
| `PosDemo.GraphQl/Program.cs` | Bootstrap: GraphQL server, middleware `X-Identity-Context`, `/healthz`, `/graphql` |
| `PosDemo.GraphQl/Query.cs` | Tipo `PosRow` + resolver `pos(...)` (consulta `dbo.vw_pos_demo` vía Dapper) |
| `PosDemo.GraphQl/appsettings.json` | `ConnectionStrings:PosDb` |
| `PosDemo.GraphQl/Properties/launchSettings.json` | Puerto `5290` |
| `docker-compose.yml` | SQL Server 2022 (`pos-sqlserver`), BD G70401 |
| `sql/restore.sh` | Restaura `G70401.bak` dentro del contenedor |
| `sql/vw_pos_demo.sql` | Crea/actualiza la vista `dbo.vw_pos_demo` |
| `sql/inspect-tables.sql` | Diagnóstico: tablas por nº de filas |
| `.env` / `.env.example` | `SA_PASSWORD`, `POS_BACKUP_DIR` |

## Puesta en marcha

Requisitos: Docker, .NET 10 SDK, y `G70401.bak` accesible (por defecto en
`/home/idgrisalesbv/Descargas/BD_POS/`; cambia la ruta con `POS_BACKUP_DIR`).
Ejecuta los comandos desde la raíz de este repo.

```bash
# 0. (Opcional) Copia el placeholder de variables y ajústalo
cp .env.example .env

# 1. Levantar SQL Server
docker compose up -d

# 2. Restaurar la BD (idempotente; --force para re-restaurar)
SA_PASSWORD=PosDemo!Str0ngPass sql/restore.sh

# 3. Crear la vista del demo
docker exec -i pos-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa \
  -P "PosDemo!Str0ngPass" -d G70401 -i /dev/stdin < sql/vw_pos_demo.sql

# 4. Arrancar el servicio GraphQL (puerto 5290)
dotnet run --project PosDemo.GraphQl
```

## Smoke tests

```bash
curl :5290/healthz                                                   # {"status":"ok"}
curl -X POST :5290/graphql -H 'Content-Type: application/json' \
  -d '{"query":"{ __typename }"}'                                    # {"data":{"__typename":"Query"}}
curl -X POST :5290/graphql -H 'Content-Type: application/json' \
  -d '{"query":"{ pos(fecha_desde:\"2026-02-01\") { fecha familia valor_neto } }"}'
```

## Cómo configurar QE para probar contra este backend

Estos artefactos/ajustes viven en el **repo del Query Engine** (no aquí) y son la otra mitad
del contrato. QE ya los trae como configuración de **desarrollo/pruebas** (marcados con
advertencias "solo dev/test — no parte del release final"):

| En el repo de QE | Para qué |
|------------------|----------|
| `apps/backend/src/QueryEngine.API/appsettings.Development.json` → `DomainDictionaries[pos]` | Registra el diccionario `pos` (solo en Development) |
| `schemas/registry/pos.registry-entry.yaml` | Apunta QE al endpoint `http://localhost:5290/graphql` |
| `schemas/examples/pos.contract.graphql` | SDL estático que QE usa para validar campos/filtros (no hay introspección en runtime) |
| `schemas/dictionary-pos.yaml` | Diccionario semántico (layer1/2/3) del dominio |
| `schemas/registry/identity-context-propagation-contract.md` | Propagación de identidad (`X-Identity-Context`) |

Si los artefactos están firmados con la dev key, re-fírmalos en QE con
`scripts/publish-registry-entry.js` tras cualquier cambio.

> **Mantener alineado:** el esquema expuesto aquí coincide **textualmente** con esos artefactos.
> Si cambias columnas de `vw_pos_demo` o campos del resolver, actualiza a la vez los 14 campos
> de `PosRow` ⇄ alias de `vw_pos_demo` ⇄ `layer1.pos` del diccionario en QE.

### Test e2e del QE contra este backend

En el repo de QE existe `apps/backend/tests/QueryEngine.UnitTests/GraphQl/Manual_PosDemoEndToEndTests.cs`
(skippable; requiere este stack vivo):

```bash
# (desde la raíz del repo de QE, con este backend demo corriendo en :5290)
POS_DEMO_E2E=1 dotnet test apps/backend/tests/QueryEngine.UnitTests \
  --filter "FullyQualifiedName~Manual_PosDemoEndToEnd"
```

## Nota de recuperación

Los fuentes de este proyecto se perdieron y nunca estuvieron en git (solo los `sql/`).
Fueron reconstruidos desde el binario compilado `PosDemo.GraphQl.dll` (decompilación) y la
definición de `vw_pos_demo` se recuperó desde la BD viva (`OBJECT_DEFINITION`). **Commitea
estos fuentes al inicializar el repo para no volver a perderlos.**
