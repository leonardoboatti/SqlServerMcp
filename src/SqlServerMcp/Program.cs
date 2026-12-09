using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SqlServerMcp.Configuration;
using SqlServerMcp.Database;
using SqlServerMcp.Security;

// O appsettings.json é lido da pasta do executável, porque o cliente MCP pode iniciar o servidor de qualquer pasta.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

// No transporte stdio, a saída padrão é o canal do protocolo MCP. Os logs vão para a saída de erro.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddOptions<SqlMcpOptions>()
    .Bind(builder.Configuration.GetSection(SqlMcpOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.ConnectionString), "Configure SqlMcp:ConnectionString (variável SqlMcp__ConnectionString).")
    .Validate(o => o.MaxRows is > 0 and <= 10_000, "SqlMcp:MaxRows deve estar entre 1 e 10000.")
    .Validate(o => o.DefaultRows > 0 && o.DefaultRows <= o.MaxRows, "SqlMcp:DefaultRows deve estar entre 1 e MaxRows.")
    .Validate(o => o.CommandTimeoutSeconds is > 0 and <= 300, "SqlMcp:CommandTimeoutSeconds deve estar entre 1 e 300.")
    .ValidateOnStart();

builder.Services.AddSingleton(sp =>
{
    var options = sp.GetRequiredService<IOptions<SqlMcpOptions>>().Value;
    return new TableAllowList(options.AllowedTables, options.DefaultSchema);
});
builder.Services.AddSingleton<QueryValidator>();
builder.Services.AddSingleton<SqlServerDatabase>();

builder.Services
    .AddMcpServer(o => o.ServerInfo = new() { Name = "sqlserver-mcp", Version = "1.0.0" })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

var app = builder.Build();

var allowList = app.Services.GetRequiredService<TableAllowList>();
var logger = app.Services.GetRequiredService<ILogger<Program>>();
if (allowList.IsEmpty)
{
    logger.LogWarning("Nenhuma tabela liberada. Configure SqlMcp:AllowedTables (ex.: dbo.Clientes,dbo.Pedidos ou dbo.*).");
}
else
{
    logger.LogInformation("Tabelas liberadas: {Tabelas}", string.Join(", ", allowList.Entries));
}

await app.RunAsync();
