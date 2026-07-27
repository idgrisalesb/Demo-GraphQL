#!/usr/bin/env bash
# Restaura /backup/G70401.bak dentro del contenedor pos-sqlserver como BD [G70401].
# Idempotente: si la BD ya existe no hace nada (usar --force para borrarla y re-restaurar).
# Los logical names se leen de RESTORE FILELISTONLY — no se hardcodean.
set -euo pipefail

CONTAINER="pos-sqlserver"
DB_NAME="G70401"
BAK_PATH="/backup/G70401.bak"

# Lee .env de la raíz del repo (misma fuente que docker compose) para no tener que
# exportar SA_PASSWORD a mano; la variable del entorno, si ya viene, gana.
ENV_FILE="$(dirname "$0")/../.env"
if [ -f "$ENV_FILE" ]; then
  set -a
  # shellcheck disable=SC1090
  . "$ENV_FILE"
  set +a
fi

SA_PASSWORD="${SA_PASSWORD:-PosDemo!Str0ngPass}"
SQLCMD="/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P ${SA_PASSWORD} -b"

run_sql() {
  docker exec "$CONTAINER" $SQLCMD -Q "$1" "${@:2}"
}

if ! docker ps --format '{{.Names}}' | grep -q "^${CONTAINER}$"; then
  echo "ERROR: el contenedor ${CONTAINER} no está corriendo. Ejecuta: docker compose up -d" >&2
  exit 1
fi

echo "Esperando a que SQL Server acepte conexiones..."
for i in $(seq 1 30); do
  if run_sql "SELECT 1" >/dev/null 2>&1; then break; fi
  if [ "$i" -eq 30 ]; then
    echo "ERROR: SQL Server no respondió. Revisa: docker logs ${CONTAINER}" >&2
    exit 1
  fi
  sleep 2
done

DB_EXISTS=$(run_sql "SET NOCOUNT ON; SELECT CASE WHEN DB_ID('${DB_NAME}') IS NULL THEN 0 ELSE 1 END" -h -1 -W | tr -d '[:space:]')

if [ "$DB_EXISTS" = "1" ]; then
  if [ "${1:-}" = "--force" ]; then
    echo "BD ${DB_NAME} existe — eliminándola (--force)..."
    run_sql "ALTER DATABASE [${DB_NAME}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${DB_NAME}];"
  else
    echo "BD ${DB_NAME} ya existe — nada que hacer (usa --force para re-restaurar)."
    exit 0
  fi
fi

echo "Leyendo logical file names del backup (FILELISTONLY)..."
# Salida pipe-separada sin encabezados: LogicalName|PhysicalName|Type|...
FILELIST=$(run_sql "RESTORE FILELISTONLY FROM DISK = '${BAK_PATH}'" -h -1 -W -s '|')

MOVES=""
DATA_IDX=0
LOG_IDX=0
while IFS='|' read -r logical physical type _rest; do
  logical=$(echo "$logical" | xargs)
  type=$(echo "$type" | xargs)
  [ -z "$logical" ] && continue
  case "$type" in
    D)
      suffix=$([ "$DATA_IDX" -eq 0 ] && echo "" || echo "_$DATA_IDX")
      MOVES="${MOVES} MOVE N'${logical}' TO N'/var/opt/mssql/data/${DB_NAME}${suffix}.mdf',"
      DATA_IDX=$((DATA_IDX + 1))
      ;;
    L)
      suffix=$([ "$LOG_IDX" -eq 0 ] && echo "" || echo "_$LOG_IDX")
      MOVES="${MOVES} MOVE N'${logical}' TO N'/var/opt/mssql/data/${DB_NAME}_log${suffix}.ldf',"
      LOG_IDX=$((LOG_IDX + 1))
      ;;
  esac
done <<< "$FILELIST"

if [ -z "$MOVES" ]; then
  echo "ERROR: no se pudieron parsear los logical names del backup. Salida FILELISTONLY:" >&2
  echo "$FILELIST" >&2
  exit 1
fi

echo "Archivos detectados: ${DATA_IDX} de datos, ${LOG_IDX} de log."
echo "Restaurando ${DB_NAME} (esto puede tardar 5-15 min para 8.2 GB)..."

run_sql "RESTORE DATABASE [${DB_NAME}] FROM DISK = '${BAK_PATH}' WITH ${MOVES} STATS = 5, RECOVERY;"

echo "Restauración completada. Verificando..."
run_sql "SET NOCOUNT ON; SELECT name, state_desc FROM sys.databases WHERE name = '${DB_NAME}'" -W
