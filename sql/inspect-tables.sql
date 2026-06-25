-- Reporte de tablas candidatas: nombre, filas y columnas, ordenado por filas desc.
-- Uso: docker exec pos-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$SA_PASSWORD" \
--        -d G70401 -i /dev/stdin -W < sql/inspect-tables.sql
SET NOCOUNT ON;
SELECT s.name AS [schema],
       t.name AS [table],
       SUM(p.rows) AS row_count,
       (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id = t.object_id) AS col_count
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
GROUP BY s.name, t.name, t.object_id
ORDER BY row_count DESC;
