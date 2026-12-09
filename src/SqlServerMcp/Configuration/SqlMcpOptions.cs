namespace SqlServerMcp.Configuration;

/// <summary>Configuração do servidor. Pode vir do appsettings.json, de variáveis de ambiente (SqlMcp__*) ou de argumentos.</summary>
public sealed class SqlMcpOptions
{
    public const string SectionName = "SqlMcp";

    /// <summary>Conexão com o banco. Use um login que só tenha permissão de leitura nas tabelas liberadas.</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Tabelas e views que o agente pode consultar, separadas por vírgula.
    /// Aceita <c>schema.tabela</c>, <c>tabela</c> (usa o <see cref="DefaultSchema"/>) e <c>schema.*</c>.
    /// </summary>
    public string AllowedTables { get; set; } = string.Empty;

    /// <summary>Schema usado quando a consulta ou a lista de tabelas não informa um.</summary>
    public string DefaultSchema { get; set; } = "dbo";

    /// <summary>Linhas devolvidas quando o agente não informa um limite.</summary>
    public int DefaultRows { get; set; } = 50;

    /// <summary>Limite máximo de linhas por consulta, mesmo que o agente peça mais.</summary>
    public int MaxRows { get; set; } = 500;

    /// <summary>Tempo máximo de execução de cada consulta.</summary>
    public int CommandTimeoutSeconds { get; set; } = 15;

    /// <summary>Tamanho máximo do texto SQL aceito.</summary>
    public int MaxQueryLength { get; set; } = 10_000;

    /// <summary>Textos maiores que isto são cortados no resultado, para não lotar o contexto do modelo.</summary>
    public int MaxCellLength { get; set; } = 1_000;
}
