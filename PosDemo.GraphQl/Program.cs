using System.Text;
using System.Text.Json;
using PosDemo.GraphQl;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddGraphQLServer()
    .AddQueryType<Query>();

var app = builder.Build();

// Identity-context propagation: QE inyecta el header X-Identity-Context en cada
// request downstream (Base64(UTF-8(compact-JSON)) con user_id/tenant/roles).
// Ver schemas/registry/identity-context-propagation-contract.md.
// Este demo solo lo decodifica y lo registra; NO aplica RBAC (R-RBAC-001).
app.Use(async (HttpContext context, Func<Task> next) =>
{
    if (context.Request.Headers.TryGetValue("X-Identity-Context", out var header))
    {
        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(header.ToString()));
            var identity = JsonSerializer.Deserialize<JsonElement>(json);
            app.Logger.LogInformation("X-Identity-Context recibido: {Identity}", identity);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning("X-Identity-Context ilegible: {Error}", ex.Message);
        }
    }

    await next();
});

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapGraphQL();

app.Run();
