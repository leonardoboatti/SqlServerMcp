using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using SqlServerMcp.Tools;

namespace SqlServerMcp.Tests;

/// <summary>
/// Sobe o servidor como processo separado e conversa com ele pelo protocolo MCP (stdio),
/// do mesmo jeito que um cliente de IA faria.
/// </summary>
public class McpServerEndToEndTests
{
    // Endereço que nunca é usado: as consultas recusadas não chegam ao banco.
    private const string UnusedConnection = "Server=127.0.0.1,1;Database=Nenhum;User Id=x;Password=x;Connect Timeout=1";

    private static async Task<McpClient> StartServerAsync(string connectionString)
    {
        var serverDll = typeof(SqlTools).Assembly.Location;

        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "sqlserver-mcp",
            Command = "dotnet",
            Arguments = [serverDll],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["SqlMcp__ConnectionString"] = connectionString,
                ["SqlMcp__AllowedTables"] = TestDatabase.AllowedTables,
                ["SqlMcp__DefaultRows"] = "5"
            }
        });

        return await McpClient.CreateAsync(transport);
    }

    private static string Text(CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    [Fact]
    public async Task Expoe_as_tres_ferramentas_marcadas_como_somente_leitura()
    {
        await using var client = await StartServerAsync(UnusedConnection);

        var tools = await client.ListToolsAsync();

        Assert.Equal(["descrever_tabela", "executar_consulta", "listar_tabelas"], tools.Select(t => t.Name).Order());
        Assert.All(tools, t =>
        {
            Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.False(t.ProtocolTool.Annotations?.DestructiveHint);
            Assert.False(string.IsNullOrWhiteSpace(t.Description));
        });
    }

    [Theory]
    [InlineData("DELETE FROM dbo.Clientes", "Apenas consultas SELECT")]
    [InlineData("SELECT * FROM dbo.Funcionarios", "dbo.Funcionarios não está liberada")]
    [InlineData("SELECT 1; DROP TABLE dbo.Clientes", "apenas um comando")]
    public async Task Recusa_consulta_perigosa_com_mensagem_para_o_agente(string sql, string message)
    {
        await using var client = await StartServerAsync(UnusedConnection);

        var result = await client.CallToolAsync("executar_consulta", new Dictionary<string, object?> { ["sql"] = sql });

        Assert.True(result.IsError);
        Assert.Contains(message, Text(result));
    }

    [Fact]
    public async Task Recusa_descrever_tabela_bloqueada()
    {
        await using var client = await StartServerAsync(UnusedConnection);

        var result = await client.CallToolAsync("descrever_tabela", new Dictionary<string, object?> { ["tabela"] = "Funcionarios" });

        Assert.True(result.IsError);
        Assert.Contains("não está liberada", Text(result));
    }

    [DatabaseFact]
    public async Task Fluxo_completo_listar_descrever_e_consultar()
    {
        await using var client = await StartServerAsync(TestDatabase.ConnectionString!);

        var tables = await client.CallToolAsync("listar_tabelas", new Dictionary<string, object?>());
        Assert.NotEqual(true, tables.IsError);
        Assert.Contains("dbo.Pedidos", Text(tables));
        Assert.DoesNotContain("Funcionarios", Text(tables));

        var description = await client.CallToolAsync("descrever_tabela", new Dictionary<string, object?> { ["tabela"] = "dbo.Pedidos" });
        Assert.NotEqual(true, description.IsError);
        Assert.Contains("ClienteId", Text(description));

        var query = await client.CallToolAsync("executar_consulta", new Dictionary<string, object?>
        {
            ["sql"] = "SELECT Estado, COUNT(*) AS Clientes FROM dbo.Clientes GROUP BY Estado ORDER BY Clientes DESC"
        });
        Assert.NotEqual(true, query.IsError);

        using var json = JsonDocument.Parse(Text(query));
        Assert.Equal(["Estado", "Clientes"], json.RootElement.GetProperty("columns").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(5, json.RootElement.GetProperty("rowCount").GetInt32());
        Assert.True(json.RootElement.GetProperty("truncated").GetBoolean());
    }
}
