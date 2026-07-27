# PosDemo.GraphQl — backend demo del dominio `pos`

Microservicio GraphQL mínimo (.NET 10 + HotChocolate 15 + Dapper) que expone datos
**reales** de ventas POS desde SQL Server. Es la fuente que el **Query Engine (QE)** consulta
cuando ejecuta un Plan con `sourceAdapter: graphql` sobre el dominio `pos`.

> Este proyecto es **externo a QE**: existe para pruebas e2e del adaptador GraphQL en
> desarrollo. No forma parte del release de QE.

```
QE  --(POST /graphql, header X-Identity-Context)-->  PosDemo.GraphQl :5290
                                                            |
                                                            v  Dapper / SqlClient
                                                      SQL Server :1433  (BD G70401)
                                                            |
                                                            v
                                                      dbo.vw_pos_demo
```

---

## Requisitos previos

| Requisito | Notas |
|-----------|-------|
| Docker + Docker Compose v2 | Levanta SQL Server 2022; no necesitas SQL Server ni `sqlcmd` en el host |
| .NET 10 SDK | `dotnet --version` debe reportar `10.x` |
| `G70401.bak` (~8 GB) | Backup de la BD Siesa POS. **No está en el repo** — pídelo al equipo dueño del demo |
| ~25 GB libres en disco | El `.bak` más la BD restaurada |

Todos los comandos se ejecutan **desde la raíz del repo** y usan rutas relativas: no hay
ninguna ruta absoluta de una máquina concreta en la configuración.

---

## Paso a paso

### 1. Clonar el repo

```bash
git clone <url-del-repo> demo-graphql
cd demo-graphql
```

> **Opcional — atajo con Claude Code:** ya dentro del repo tienes la skill `init-demo`, que
> ejecuta y verifica los pasos 2 a 8 por ti (te pedirá la ruta del `G70401.bak` cuando la
> necesite). Abre Claude Code en la raíz del repo y escribe **`/init-demo`**, o pídelo en
> lenguaje natural: *"prepara el repo"*.
>
> **No es obligatoria.** Si no usas Claude Code —o prefieres ver qué pasa en cada paso—
> sigue los pasos manuales de abajo: son el procedimiento completo y equivalente.

### 2. Configurar variables (`.env`)

```bash
cp .env.example .env
```

`.env` (gitignorado) trae valores que ya funcionan tal cual:

- `SA_PASSWORD=PosDemo!Str0ngPass` — clave del `sa` del contenedor. **Debe coincidir** con
  `ConnectionStrings:PosDb` en `PosDemo.GraphQl/appsettings.json`. Si la cambias, cámbiala en
  ambos sitios (o exporta `ConnectionStrings__PosDb` con la cadena completa).
- `POS_BACKUP_DIR=./backup` — carpeta del host que se monta como `/backup:ro` en el contenedor.

### 3. Colocar el backup

Con el valor por defecto basta con dejar el `.bak` dentro del repo:

```bash
mkdir -p backup
cp /ruta/donde/lo/descargaste/G70401.bak backup/
```

`backup/` está en `.gitignore`, así que el `.bak` nunca se sube. Si prefieres no duplicar
8 GB, apunta `POS_BACKUP_DIR` en `.env` a la carpeta donde ya lo tengas (ruta absoluta) y
omite la copia.

### 4. Levantar SQL Server

```bash
docker compose up -d
docker compose ps          # espera hasta que pos-sqlserver aparezca (healthy)
```

### 5. Restaurar la BD G70401

```bash
sql/restore.sh             # lee SA_PASSWORD de .env; --force para re-restaurar
```

Idempotente: si `G70401` ya existe no hace nada. La restauración tarda **5–15 min** (8.2 GB);
el script imprime progreso cada 5 %.

### 6. Crear la vista del demo

```bash
docker exec -i pos-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa \
  -P "$(grep '^SA_PASSWORD=' .env | cut -d= -f2-)" -d G70401 -i /dev/stdin < sql/vw_pos_demo.sql
```

Crea/actualiza `dbo.vw_pos_demo`: 17 columnas planas sobre las tablas POS. Es
`CREATE OR ALTER`, se puede repetir sin riesgo.

### 7. Arrancar el servicio GraphQL

```bash
dotnet run --project PosDemo.GraphQl
```

Escucha en `http://localhost:5290` (`launchSettings.json`, perfil `http`):

- `GET  /healthz` → `{"status":"ok"}`
- `POST /graphql` → endpoint del QE
- `GET  /graphql` → Banana Cake Pop (IDE web para explorar el esquema a mano)

### 8. Verificar

```bash
curl :5290/healthz
# {"status":"ok"}

curl -X POST :5290/graphql -H 'Content-Type: application/json' \
  -d '{"query":"{ __typename }"}'
# {"data":{"__typename":"Query"}}

# Datos reales: detalle filtrado por fecha
curl -X POST :5290/graphql -H 'Content-Type: application/json' \
  -d '{"query":"{ pos(fecha_desde:\"2026-02-01\") { fecha familia valor_neto } }"}'
```

Si el tercer comando devuelve filas, el stack está listo para que el QE lo consuma.

---

## La API que consume el QE

Un solo campo raíz: `pos(...)`. Sin `agrupar_por` devuelve **detalle** (línea de venta);
con `agrupar_por` + `medidas` agrega **server-side** (GROUP BY en la BD) y devuelve pocas filas.

**Filtros** (todos opcionales): `fecha_desde`, `fecha_hasta` (`YYYY-MM-DD`),
`centro_operacion` (exacto), `familia` (`LIKE %…%`), `item_referencia` (exacto).

**Agregación**: `agrupar_por: [String]`, `medidas: [{ campo, fn }]` con
`fn ∈ {SUM, AVG, COUNT, MIN, MAX}`, `orden: [{ campo, dir }]` con `dir ∈ {ASC, DESC}`,
`limite: Int` (default 100 000).

```graphql
{
  pos(fecha_desde: "2026-01-01", fecha_hasta: "2026-03-31",
      agrupar_por: ["anio_mes", "familia"],
      medidas: [{ campo: "valor_neto", fn: SUM }],
      orden: [{ campo: "valor_neto", dir: DESC }],
      limite: 20) {
    anio_mes familia valor_neto
  }
}
```

**Campos de `PosRow`** (17, mismos nombres en vista, GraphQL y `layer1` del diccionario):
`fecha`, `centro_operacion`, `tipo_docto`, `numero_docto`, `item_referencia`,
`item_descripcion`, `familia`, `cantidad`, `precio_unitario`, `valor_bruto`,
`valor_descuento`, `valor_impuesto`, `valor_neto`, `vendedor`, `hora`, `dia_semana`, `anio_mes`.

Los identificadores usados en `agrupar_por` / `medidas` / `orden` pasan por whitelist
(`Query.Col`); los valores de filtro van parametrizados. Una columna admite **una** agregación
por consulta (no `SUM` y `AVG` de la misma en el mismo query).

**Identidad**: el middleware decodifica `X-Identity-Context` (Base64 de JSON compacto) y lo
loguea. Este demo **no aplica RBAC** — solo verifica que la propagación llega.

---

## Estructura

| Ruta | Qué es |
|------|--------|
| `PosDemo.GraphQl/Program.cs` | Bootstrap: GraphQL server, middleware `X-Identity-Context`, `/healthz`, `/graphql` |
| `PosDemo.GraphQl/Query.cs` | Tipo `PosRow` + resolver `pos(...)` (detalle y agregado sobre `dbo.vw_pos_demo`) |
| `PosDemo.GraphQl/appsettings.json` | `ConnectionStrings:PosDb` |
| `PosDemo.GraphQl/Properties/launchSettings.json` | Puerto `5290` |
| `docker-compose.yml` | SQL Server 2022 (`pos-sqlserver`) + healthcheck |
| `sql/restore.sh` | Restaura `G70401.bak` dentro del contenedor (idempotente) |
| `sql/vw_pos_demo.sql` | Crea/actualiza `dbo.vw_pos_demo` |
| `sql/inspect-tables.sql` | Diagnóstico: tablas por nº de filas |
| `.env.example` | Plantilla de `SA_PASSWORD` y `POS_BACKUP_DIR` |
| `nuget.config` | Fuentes NuGet (solo nuget.org + package source mapping) |

---

## Problemas comunes

| Síntoma | Causa / solución |
|---------|------------------|
| `pos-sqlserver` queda `unhealthy` | `SA_PASSWORD` no cumple la política de SQL Server (8+ chars, mayús/minús, dígito, símbolo). Revisa `docker logs pos-sqlserver` |
| `restore.sh`: *el contenedor no está corriendo* | Falta el paso 4 (`docker compose up -d`) |
| `Cannot open backup device '/backup/G70401.bak'` | El `.bak` no está en `POS_BACKUP_DIR` o el nombre no es exactamente `G70401.bak`. Comprueba con `docker exec pos-sqlserver ls -l /backup` |
| `Login failed for user 'sa'` al arrancar `dotnet run` | `SA_PASSWORD` de `.env` ≠ password de `appsettings.json` |
| `Invalid object name 'dbo.vw_pos_demo'` | Falta el paso 6 (crear la vista) |
| Puerto 1433 o 5290 ocupado | Cambia el mapeo en `docker-compose.yml` / `applicationUrl` en `launchSettings.json` |
| Quiero empezar de cero | `docker compose down -v` (borra el volumen y la BD restaurada) y repite desde el paso 4 |

---

## Configurar QE contra este backend

Estos artefactos viven en el **repo del Query Engine**, no aquí, y son la otra mitad del
contrato. QE ya los trae como configuración de **desarrollo/pruebas** (marcados
"solo dev/test — no parte del release final"):

| En el repo de QE | Para qué |
|------------------|----------|
| `apps/backend/src/QueryEngine.API/appsettings.Development.json` → `DomainDictionaries[pos]` | Registra el diccionario `pos` (solo en Development) |
| `schemas/registry/pos.registry-entry.yaml` | Apunta QE a `http://localhost:5290/graphql` |
| `schemas/examples/pos.contract.graphql` | SDL estático para validar campos/filtros (QE no introspecciona en runtime) |
| `schemas/dictionary-pos.yaml` | Diccionario semántico (layer1/2/3) del dominio |
| `schemas/registry/identity-context-propagation-contract.md` | Propagación de `X-Identity-Context` |

Si los artefactos están firmados con la dev key, re-fírmalos en QE con
`scripts/publish-registry-entry.js` tras cualquier cambio.

> **Mantener alineado:** el esquema expuesto aquí coincide **textualmente** con esos
> artefactos. Si cambias columnas de `vw_pos_demo` o campos del resolver, actualiza a la vez
> `PosRow` ⇄ alias de `vw_pos_demo` ⇄ `layer1.pos` del diccionario en QE.

### Test e2e del QE contra este backend

En el repo de QE existe
`apps/backend/tests/QueryEngine.UnitTests/GraphQl/Manual_PosDemoEndToEndTests.cs`
(skippable; requiere este stack vivo):

```bash
# desde la raíz del repo de QE, con este backend corriendo en :5290
POS_DEMO_E2E=1 dotnet test apps/backend/tests/QueryEngine.UnitTests \
  --filter "FullyQualifiedName~Manual_PosDemoEndToEnd"
```
