using Dapper;
using Microsoft.Data.SqlClient;

namespace PosDemo.GraphQl;

/// <summary>
/// Línea de venta POS (1 fila = 1 línea de detalle de un documento de venta).
/// Los nombres GraphQL coinciden textualmente con los alias de la vista
/// dbo.vw_pos_demo, con layer1 de schemas/dictionary-pos.yaml y con el
/// contrato schemas/examples/pos.contract.graphql.
/// </summary>
public sealed record PosRow(
    [property: GraphQLName("fecha")] string? fecha,
    [property: GraphQLName("centro_operacion")] string? centro_operacion,
    [property: GraphQLName("tipo_docto")] string? tipo_docto,
    [property: GraphQLName("numero_docto")] int numero_docto,
    [property: GraphQLName("item_referencia")] string? item_referencia,
    [property: GraphQLName("item_descripcion")] string? item_descripcion,
    [property: GraphQLName("familia")] string? familia,
    [property: GraphQLName("cantidad")] decimal cantidad,
    [property: GraphQLName("precio_unitario")] decimal precio_unitario,
    [property: GraphQLName("valor_bruto")] decimal valor_bruto,
    [property: GraphQLName("valor_descuento")] decimal valor_descuento,
    [property: GraphQLName("valor_impuesto")] decimal valor_impuesto,
    [property: GraphQLName("valor_neto")] decimal valor_neto,
    [property: GraphQLName("vendedor")] string? vendedor,
    [property: GraphQLName("hora")] string? hora,
    [property: GraphQLName("dia_semana")] string? dia_semana,
    [property: GraphQLName("anio_mes")] string? anio_mes);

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

    [GraphQLName("pos")]
    public async Task<IReadOnlyList<PosRow>> GetPos(
        [GraphQLName("fecha_desde")] string? fechaDesde,
        [GraphQLName("fecha_hasta")] string? fechaHasta,
        [GraphQLName("centro_operacion")] string? centroOperacion,
        [GraphQLName("familia")] string? familia,
        [GraphQLName("item_referencia")] string? itemReferencia,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(configuration.GetConnectionString("PosDb"));

        var rows = await connection.QueryAsync<PosRow>(new CommandDefinition(
            Sql,
            new
            {
                fecha_desde = fechaDesde,
                fecha_hasta = fechaHasta,
                centro_operacion = centroOperacion,
                familia,
                item_referencia = itemReferencia
            },
            cancellationToken: cancellationToken));

        return rows.ToList();
    }
}
