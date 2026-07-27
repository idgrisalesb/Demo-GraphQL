using Dapper;
using HotChocolate;
using Microsoft.Data.SqlClient;

namespace PosDemo.GraphQl;

/// <summary>Función de agregación soportada (mapea 1:1 a SQL).</summary>
public enum FnAgregacion { SUM, AVG, COUNT, MIN, MAX }

/// <summary>Dirección de orden.</summary>
public enum Direccion { ASC, DESC }

/// <summary>Medida a agregar: columna numérica + función. El alias en el resultado ES la columna
/// (para que Dapper mapee a <see cref="PosRow"/> y QE la seleccione por su nombre de layer1).</summary>
public sealed record MedidaInput(string campo, FnAgregacion fn = FnAgregacion.SUM);

/// <summary>Criterio de orden: columna (dimensión o medida) + dirección.</summary>
public sealed record OrdenInput(string campo, Direccion dir = Direccion.ASC);

/// <summary>
/// Línea de venta POS (1 fila = 1 línea de detalle de un documento de venta).
/// Los nombres GraphQL coinciden textualmente con los alias de la vista
/// dbo.vw_pos_demo, con layer1 de schemas/dictionary-pos.yaml y con el
/// contrato schemas/examples/pos.contract.graphql.
///
/// Clase mutable con TODAS las propiedades nullable (no record posicional) a propósito: en modo
/// agregado el SELECT devuelve solo un subconjunto de columnas (dimensiones + medidas) y Dapper mapea
/// por propiedad dejando el resto en null — un record posicional exigiría las 17 en el ctor y fallaría.
/// El modo crudo (SELECT de las 17) sigue mapeando igual.
/// </summary>
public sealed class PosRow
{
    [GraphQLName("fecha")] public string? fecha { get; set; }
    [GraphQLName("centro_operacion")] public string? centro_operacion { get; set; }
    [GraphQLName("tipo_docto")] public string? tipo_docto { get; set; }
    [GraphQLName("numero_docto")] public int? numero_docto { get; set; }
    [GraphQLName("item_referencia")] public string? item_referencia { get; set; }
    [GraphQLName("item_descripcion")] public string? item_descripcion { get; set; }
    [GraphQLName("familia")] public string? familia { get; set; }
    [GraphQLName("cantidad")] public decimal? cantidad { get; set; }
    [GraphQLName("precio_unitario")] public decimal? precio_unitario { get; set; }
    [GraphQLName("valor_bruto")] public decimal? valor_bruto { get; set; }
    [GraphQLName("valor_descuento")] public decimal? valor_descuento { get; set; }
    [GraphQLName("valor_impuesto")] public decimal? valor_impuesto { get; set; }
    [GraphQLName("valor_neto")] public decimal? valor_neto { get; set; }
    [GraphQLName("vendedor")] public string? vendedor { get; set; }
    [GraphQLName("hora")] public string? hora { get; set; }
    [GraphQLName("dia_semana")] public string? dia_semana { get; set; }
    [GraphQLName("anio_mes")] public string? anio_mes { get; set; }
}

public class Query
{
    private const string Sql = """
        SELECT TOP (100000)
            CONVERT(varchar(10), fecha, 120) AS fecha,
            centro_operacion, tipo_docto, numero_docto,
            item_referencia, item_descripcion, familia,
            cantidad, precio_unitario, valor_bruto,
            valor_descuento, valor_impuesto, valor_neto, vendedor,
            hora, dia_semana, anio_mes
        FROM dbo.vw_pos_demo
        WHERE (@fecha_desde IS NULL OR fecha >= TRY_CONVERT(date, @fecha_desde))
          AND (@fecha_hasta IS NULL OR fecha <= TRY_CONVERT(date, @fecha_hasta))
          AND (@centro_operacion IS NULL OR centro_operacion = @centro_operacion)
          AND (@familia IS NULL OR familia LIKE '%' + @familia + '%')
          AND (@item_referencia IS NULL OR item_referencia = @item_referencia)
        ORDER BY fecha DESC, numero_docto DESC
        """;

    // Consulta POS. Sin agrupar_por → SQL crudo (detalle, comportamiento actual). Con agrupar_por →
    // SQL agregado server-side (GROUP BY + agregación + ORDER BY en la DB): el servicio hace el cálculo
    // pesado y devuelve pocas filas — no vuelca el detalle al navegador.
    // ponytail: reusa PosRow (Dapper mapea alias=columna). Limitación: una agregación por columna (no
    // SUM y AVG de la misma en un query). Un servicio real usaría un tipo agregado dedicado / alias libre.
    [GraphQLName("pos")]
    public async Task<IReadOnlyList<PosRow>> GetPos(
        [GraphQLName("fecha_desde")] string? fechaDesde,
        [GraphQLName("fecha_hasta")] string? fechaHasta,
        [GraphQLName("centro_operacion")] string? centroOperacion,
        [GraphQLName("familia")] string? familia,
        [GraphQLName("item_referencia")] string? itemReferencia,
        [GraphQLName("agrupar_por")] string[]? agruparPor,
        [GraphQLName("medidas")] MedidaInput[]? medidas,
        [GraphQLName("orden")] OrdenInput[]? orden,
        [GraphQLName("limite")] int? limite,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(configuration.GetConnectionString("PosDb"));

        var filtros = new
        {
            fecha_desde = fechaDesde,
            fecha_hasta = fechaHasta,
            centro_operacion = centroOperacion,
            familia,
            item_referencia = itemReferencia
        };

        // Modo crudo: sin agrupar_por, ejecuta el SQL de detalle actual sin cambios.
        if (agruparPor is not { Length: > 0 })
        {
            var detalle = await connection.QueryAsync<PosRow>(new CommandDefinition(
                Sql, filtros, cancellationToken: cancellationToken));
            return detalle.ToList();
        }

        // Modo agregado: construye GROUP BY + fn(medidas) + ORDER BY, todo por whitelist Col().
        if (medidas is not { Length: > 0 })
            throw new GraphQLException("medidas requiere al menos una medida cuando se agrupa.");

        var dims = string.Join(", ", agruparPor.Select(Col));
        var aggs = string.Join(", ", medidas.Select(m => $"{m.fn}({Col(m.campo)}) AS {Col(m.campo)}"));
        var orderBy = orden is { Length: > 0 }
            ? "ORDER BY " + string.Join(", ", orden.Select(o => $"{Col(o.campo)} {o.dir}"))
            : string.Empty;
        var top = limite is > 0 ? limite.Value : 100000;

        var sqlAgg = $"""
            SELECT TOP ({top}) {dims}, {aggs}
            FROM dbo.vw_pos_demo
            WHERE (@fecha_desde IS NULL OR fecha >= TRY_CONVERT(date, @fecha_desde))
              AND (@fecha_hasta IS NULL OR fecha <= TRY_CONVERT(date, @fecha_hasta))
              AND (@centro_operacion IS NULL OR centro_operacion = @centro_operacion)
              AND (@familia IS NULL OR familia LIKE '%' + @familia + '%')
              AND (@item_referencia IS NULL OR item_referencia = @item_referencia)
            GROUP BY {dims}
            {orderBy}
            """;

        var rows = await connection.QueryAsync<PosRow>(new CommandDefinition(
            sqlAgg, filtros, cancellationToken: cancellationToken));
        return rows.ToList();
    }

    // Columnas válidas de la vista — whitelist para agrupar/agregar/ordenar. NINGÚN identificador
    // llega al SQL sin pasar por aquí (anti-inyección); los valores de filtro siguen parametrizados.
    private static readonly HashSet<string> Columnas = new(StringComparer.OrdinalIgnoreCase)
    {
        "fecha", "centro_operacion", "tipo_docto", "numero_docto", "item_referencia",
        "item_descripcion", "familia", "cantidad", "precio_unitario", "valor_bruto",
        "valor_descuento", "valor_impuesto", "valor_neto", "vendedor", "hora", "dia_semana", "anio_mes",
    };

    private static string Col(string name) =>
        Columnas.Contains(name) ? name : throw new GraphQLException($"Columna no permitida: '{name}'.");
}
