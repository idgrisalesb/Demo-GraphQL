---
name: init-demo
description: Prepara este repo (demo-graphql) tras clonarlo — .env, restaurar la BD G70401 desde el .bak, crear dbo.vw_pos_demo y arrancar el backend GraphQL en :5290 para que el Query Engine lo consuma. Úsala cuando el dev diga "/init-demo", "prepara el repo", "inicializa el demo", "setup del demo", "levanta el stack", "no me arranca el demo pos", o tras clonar por primera vez.
---

# Setup del demo POS

Deja el stack listo: SQL Server con `G70401` restaurada, la vista `dbo.vw_pos_demo` creada y
`PosDemo.GraphQl` respondiendo en `http://localhost:5290/graphql`.

El `README.md` es la fuente de verdad del procedimiento; esta skill ejecuta sus **pasos 2 a 8**
(la numeración de abajo coincide con la del README), verificando cada uno antes de seguir al
siguiente. **No inventes rutas ni passwords**: todo sale de `.env`.

## Precondición: ya estás dentro del repo clonado

El paso 1 del README (`git clone`) lo hizo el dev — es lo que le dio esta skill. Aquí **no se
clona nada**. Confirma que el directorio de trabajo es la raíz del repo:

```bash
ls docker-compose.yml sql/restore.sh PosDemo.GraphQl/PosDemo.GraphQl.csproj
```

Si falla, no continúes: pídele al dev que abra Claude Code en la raíz del repo clonado.

Luego comprueba los prerrequisitos y reporta lo que falte:

```bash
docker --version && docker compose version && dotnet --version && df -h . | tail -1
```

`dotnet` debe ser `10.x`. Hacen falta ~25 GB libres (el `.bak` + la BD restaurada).

## 2. `.env`

```bash
[ -f .env ] || cp .env.example .env
```

Si ya existía, **no lo sobrescribas**. Verifica que el `SA_PASSWORD` de `.env` coincida con el
password de `ConnectionStrings:PosDb` en `PosDemo.GraphQl/appsettings.json`; si difieren, avisa
al dev y pregúntale cuál conservar (cambiarlo implica tocar ambos archivos).

## 3. El backup `G70401.bak`

**No está en el repo y no se puede descargar**: se lo pasa por interno el equipo dueño del demo
(~8 GB). Comprueba si ya está donde el compose lo espera:

```bash
ls -lh "$(grep '^POS_BACKUP_DIR=' .env | cut -d= -f2-)"/G70401.bak 2>/dev/null \
  || ls -lh backup/G70401.bak 2>/dev/null \
  || echo "FALTA G70401.bak"
```

Si falta, **detente aquí** y pregunta al dev en qué ruta del host tiene el archivo:

- Lo tiene en otra carpeta → pon esa ruta absoluta en `POS_BACKUP_DIR` dentro de `.env`
  (no copies 8 GB sin necesidad).
- Quiere dejarlo dentro del repo → `mkdir -p backup` y que lo mueva a `backup/`
  (está gitignorado). El nombre debe ser exactamente `G70401.bak`.
- No lo tiene → dile que lo pida por interno al equipo dueño del demo. Sin el `.bak` no hay
  forma de continuar; no intentes crear datos sintéticos ni una BD vacía.

## 4. Levantar SQL Server

```bash
docker compose up -d
```

Espera a `(healthy)` — puede tardar ~30 s. Sondea, no asumas:

```bash
docker compose ps
```

Si queda `unhealthy`, mira `docker logs pos-sqlserver`: casi siempre es un `SA_PASSWORD` que no
cumple la política de SQL Server (8+ chars, mayúscula, minúscula, dígito, símbolo).

## 5. Restaurar la BD

```bash
sql/restore.sh
```

El script lee `SA_PASSWORD` de `.env`, es idempotente (si `G70401` ya existe, no hace nada) y
tarda **5–15 min**. Lánzalo en background y avisa al dev del tiempo estimado; no lo mates por
lentitud. Usa `--force` solo si el dev pide re-restaurar desde cero.

## 6. Crear la vista

```bash
docker exec -i pos-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa \
  -P "$(grep '^SA_PASSWORD=' .env | cut -d= -f2-)" -d G70401 -i /dev/stdin < sql/vw_pos_demo.sql
```

Es `CREATE OR ALTER`: repetible sin riesgo.

## 7 y 8. Arrancar y verificar

Arranca el servicio en background:

```bash
dotnet run --project PosDemo.GraphQl
```

Y comprueba las tres cosas — health, esquema y datos reales:

```bash
curl -s :5290/healthz
curl -s -X POST :5290/graphql -H 'Content-Type: application/json' -d '{"query":"{ __typename }"}'
curl -s -X POST :5290/graphql -H 'Content-Type: application/json' \
  -d '{"query":"{ pos(fecha_desde:\"2026-02-01\") { fecha familia valor_neto } }"}'
```

El setup solo está terminado si la **tercera** devuelve filas. Si devuelve `errors`:

- `Invalid object name 'dbo.vw_pos_demo'` → el paso 6 no se aplicó (o se aplicó a otra BD).
- `Login failed for user 'sa'` → `SA_PASSWORD` de `.env` ≠ password de `appsettings.json`.
- Array vacío sin errores → la vista existe pero no hay ventas en ese rango; reintenta sin
  `fecha_desde` antes de declarar un problema.

## Cierre

Reporta al dev, en pocas líneas: estado de cada paso, la URL del endpoint
(`http://localhost:5290/graphql`, y `GET` en el navegador para el IDE Banana Cake Pop), y que
la configuración del lado del Query Engine vive en el repo de QE — ver la sección
"Configurar QE contra este backend" del `README.md`.

Para empezar de cero: `docker compose down -v` (borra el volumen y la BD restaurada) y repite
desde el paso 4.
