using Microsoft.Extensions.Options;
using SqlServerMcp.Configuration;
using SqlServerMcp.Database;
using SqlServerMcp.Security;

namespace SqlServerMcp.Tests;

/// <summary>
/// Roda só quando SQLMCP_TEST_CONNECTION aponta para o banco Loja do docker-compose,
/// conectado com o login de leitura mcp_leitura.
/// </summary>
public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (TestDatabase.ConnectionString is null)
        {
            Skip = $"Defina {TestDatabase.Variable} para rodar os testes com SQL Server.";
        }
    }
}

public static class TestDatabase
{
    public const string Variable = "SQLMCP_TEST_CONNECTION";

    public const string AllowedTables = "dbo.Clientes,dbo.Produtos,dbo.Pedidos,dbo.ItensPedido,dbo.vw_VendasPorMes";

    public static string? ConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } value ? value : null;

    public static SqlServerDatabase Create(string allowedTables = AllowedTables) => new(
        Options.Create(new SqlMcpOptions { ConnectionString = ConnectionString!, AllowedTables = allowedTables }),
        new TableAllowList(allowedTables, "dbo"));
}
