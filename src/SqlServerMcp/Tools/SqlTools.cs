using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using SqlServerMcp.Configuration;
using SqlServerMcp.Database;
using SqlServerMcp.Security;

namespace SqlServerMcp.Tools;

/// <summary>Ferramentas expostas ao agente de IA. Todas são somente leitura.</summary>
[McpServerToolType]
public sealed class SqlTools(
    SqlServerDatabase database,
    QueryValidator validator,
    TableAllowList allowList,
    IOptions<SqlMcpOptions> options,
    ILogger<SqlTools> logger)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    [McpServerTool(Name = "listar_tabelas", Title = "Listar tabelas", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Lista as tabelas e views que podem ser consultadas, com a quantidade aproximada de linhas e a descrição. Use antes de montar uma consulta.")]
    public async Task<string> ListarTabelas(CancellationToken cancellationToken)
    {
        var tables = await Run(() => database.ListTablesAsync(cancellationToken));
        return JsonSerializer.Serialize(tables, Json);
    }

    [McpServerTool(Name = "descrever_tabela", Title = "Descrever tabela", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Mostra as colunas (tipo, nulo, chave primária, descrição) e as chaves estrangeiras de uma tabela ou view liberada.")]
    public async Task<string> DescreverTabela(
        [Description("Nome da tabela, como dbo.Clientes ou Clientes.")] string tabela,
        CancellationToken cancellationToken)
    {
        var (schema, name) = ParseTableName(tabela);
        if (!allowList.IsAllowed(schema, name))
        {
            throw new McpException(
                $"A tabela {allowList.Normalize(schema, name)} não está liberada. Use listar_tabelas para ver as tabelas disponíveis.");
        }

        var description = await Run(() => database.DescribeTableAsync(schema ?? allowList.DefaultSchema, name, cancellationToken))
            ?? throw new McpException($"A tabela {allowList.Normalize(schema, name)} não existe.");

        return JsonSerializer.Serialize(description, Json);
    }

    [McpServerTool(Name = "executar_consulta", Title = "Executar consulta", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("""
        Executa uma consulta SELECT (T-SQL do SQL Server) e devolve colunas e linhas em JSON.
        Regras: um único SELECT; só tabelas de listar_tabelas; sem INSERT, UPDATE, DELETE, EXEC, SELECT INTO,
        funções do usuário ou acesso a outros bancos. Prefira agregar no SQL (COUNT, SUM, GROUP BY)
        em vez de trazer muitas linhas. Se 'truncated' vier true, há mais linhas do que o limite.
        """)]
    public async Task<string> ExecutarConsulta(
        [Description("Consulta SELECT em T-SQL.")] string sql,
        [Description("Máximo de linhas a devolver. Opcional.")] int? limite = null,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (sql?.Length > settings.MaxQueryLength)
        {
            throw new McpException($"A consulta passa do limite de {settings.MaxQueryLength} caracteres.");
        }

        ValidatedQuery query;
        try
        {
            query = validator.Validate(sql);
        }
        catch (QueryValidationException ex)
        {
            logger.LogWarning("Consulta recusada: {Motivo} | SQL: {Sql}", ex.Message, sql);
            throw new McpException(ex.Message);
        }

        var maxRows = Math.Clamp(limite ?? settings.DefaultRows, 1, settings.MaxRows);
        var result = await Run(() => database.QueryAsync(query.Sql, maxRows, cancellationToken));

        logger.LogInformation(
            "Consulta executada: {Linhas} linhas em {Ms} ms, tabelas {Tabelas} | SQL: {Sql}",
            result.RowCount, result.ElapsedMilliseconds, string.Join(", ", query.Tables), query.Sql);

        return JsonSerializer.Serialize(result, Json);
    }

    /// <summary>Converte erros do SQL Server em mensagens que o agente consegue usar para corrigir a consulta.</summary>
    private async Task<T> Run<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (SqlException ex)
        {
            logger.LogWarning(ex, "Erro do SQL Server");
            throw new McpException($"Erro do SQL Server ({ex.Number}): {ex.Message}");
        }
    }

    private static (string? Schema, string Name) ParseTableName(string? value)
    {
        var parts = (value ?? string.Empty).Replace("[", string.Empty).Replace("]", string.Empty)
            .Split('.', StringSplitOptions.TrimEntries);

        return parts switch
        {
            [var name] when name.Length > 0 => (null, name),
            [var schema, var name] when schema.Length > 0 && name.Length > 0 => (schema, name),
            _ => throw new McpException("Informe a tabela como schema.tabela ou tabela.")
        };
    }
}
