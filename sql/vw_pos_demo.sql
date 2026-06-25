-- Vista de demostración para el dominio 'pos' del Query Engine.
-- Aplana las líneas de venta POS de la BD G70401 (Siesa POS) a un esquema plano
-- de 17 columnas (14 base + hora/dia_semana/anio_mes derivadas para reportes
-- operativos) cuyos alias coinciden textualmente con:
--   - el contrato GraphQL  schemas/examples/pos.contract.graphql
--   - layer1 del diccionario schemas/dictionary-pos.yaml
--   - el SELECT de PosDemo.GraphQl (Query.GetPos -> dbo.vw_pos_demo)
--
-- Recuperada desde la BD viva (OBJECT_DEFINITION) tras la pérdida del script fuente.
-- Aplicar tras restaurar G70401 (ver restore.sh):
--   docker exec -i pos-sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa \
--     -P "$SA_PASSWORD" -d G70401 -i /dev/stdin < sql/vw_pos_demo.sql

CREATE OR ALTER VIEW dbo.vw_pos_demo AS
SELECT
    CONVERT(date, d.f9820_id_fecha_docto)                       AS fecha,
    RTRIM(d.f9820_id_co)                                        AS centro_operacion,
    RTRIM(d.f9820_id_tipo_docto)                                AS tipo_docto,
    d.f9820_consec_docto                                        AS numero_docto,
    RTRIM(i.f120_referencia)                                    AS item_referencia,
    i.f120_descripcion                                          AS item_descripcion,
    fam.familia                                                 AS familia,
    m.f9830_cant_1                                              AS cantidad,
    m.f9830_precio_uni                                          AS precio_unitario,
    m.f9830_vlr_bruto                                           AS valor_bruto,
    m.f9830_vlr_dscto_linea + m.f9830_vlr_dscto_global          AS valor_descuento,
    m.f9830_vlr_imp                                             AS valor_impuesto,
    m.f9830_vlr_neto                                            AS valor_neto,
    COALESCE(NULLIF(RTRIM(t.f200_razon_social), ''),
             RTRIM(CONCAT(t.f200_nombres, ' ', t.f200_apellido1))) AS vendedor,
    -- Hora del día (00-23) tomada del timestamp de creación del documento; texto
    -- "HH" para que sea una DIMENSIÓN categórica y ordene correctamente en gráficos.
    RIGHT('0' + CAST(DATEPART(hour, d.f9820_fecha_ts_creacion) AS varchar(2)), 2)  AS hora,
    -- Día de la semana con prefijo numérico (1-Lunes .. 7-Domingo) para orden estable
    -- e independiente de @@DATEFIRST (1900-01-01 fue lunes).
    CASE (DATEDIFF(day, '1900-01-01', CONVERT(date, d.f9820_id_fecha_docto)) % 7)
        WHEN 0 THEN '1-Lunes'   WHEN 1 THEN '2-Martes'  WHEN 2 THEN '3-Miércoles'
        WHEN 3 THEN '4-Jueves'  WHEN 4 THEN '5-Viernes' WHEN 5 THEN '6-Sábado'
        ELSE '7-Domingo' END                                       AS dia_semana,
    -- Mes de la venta (YYYY-MM) para tendencias mensuales agregadas.
    CONVERT(varchar(7), d.f9820_id_fecha_docto, 120)               AS anio_mes
FROM dbo.t9830_pdv_d_movto_venta m
JOIN dbo.t9820_pdv_d_doctos d
    ON d.f9820_guid = m.f9830_guid_docto
JOIN dbo.t121_mc_items_extensiones e
    ON e.f121_rowid = m.f9830_rowid_item_ext
JOIN dbo.t120_mc_items i
    ON i.f120_rowid = e.f121_rowid_item
-- Un ítem puede pertenecer a varias familias. Antes se resolvía con OUTER APPLY
-- (TOP 1) correlacionado por fila → O(filas) subconsultas, inviable a 58k líneas.
-- Ahora se precalcula UNA familia por item_ext (MIN = determinista) en un derivado
-- agrupado y se une una sola vez: mismo resultado de 1 familia por línea, set-based.
LEFT JOIN (
    SELECT fi.f9721_rowid_item_ext              AS rowid_item_ext,
           MIN(f.f9720_descripcion)             AS familia
    FROM dbo.t9721_pdv_familia_items fi
    JOIN dbo.t9720_pdv_familia f ON f.f9720_rowid = fi.f9721_rowid_familia
    GROUP BY fi.f9721_rowid_item_ext
) fam ON fam.rowid_item_ext = m.f9830_rowid_item_ext
LEFT JOIN dbo.t200_mm_terceros t
    ON t.f200_rowid = m.f9830_rowid_tercero_vendedor;
