namespace SqlServerMcp.Security;

/// <summary>
/// Lista de tabelas e views liberadas para o agente. Tudo que não está na lista é bloqueado.
/// A comparação ignora maiúsculas e minúsculas, como o SQL Server com collation padrão.
/// </summary>
public sealed class TableAllowList
{
    private readonly HashSet<string> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _schemas = new(StringComparer.OrdinalIgnoreCase);

    public TableAllowList(string? specification, string defaultSchema)
    {
        DefaultSchema = defaultSchema;

        var entries = (specification ?? string.Empty)
            .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var entry in entries)
        {
            var parts = entry.Replace("[", string.Empty).Replace("]", string.Empty).Split('.');

            switch (parts)
            {
                case [var table] when table != "*":
                    _tables.Add(Key(defaultSchema, table));
                    break;
                case [var schema, "*"] when schema != "*":
                    _schemas.Add(schema);
                    break;
                case [var schema, var table] when schema != "*" && table != "*":
                    _tables.Add(Key(schema, table));
                    break;
                default:
                    throw new ArgumentException(
                        $"Entrada inválida em AllowedTables: '{entry}'. Use schema.tabela, tabela ou schema.*.");
            }
        }

        Entries = [.. _schemas.Select(s => $"{s}.*").Concat(_tables).Order(StringComparer.OrdinalIgnoreCase)];
    }

    public string DefaultSchema { get; }

    public IReadOnlyList<string> Entries { get; }

    public bool IsEmpty => Entries.Count == 0;

    public bool IsAllowed(string? schema, string table)
    {
        var effectiveSchema = string.IsNullOrEmpty(schema) ? DefaultSchema : schema;
        return _schemas.Contains(effectiveSchema) || _tables.Contains(Key(effectiveSchema, table));
    }

    public string Normalize(string? schema, string table) =>
        $"{(string.IsNullOrEmpty(schema) ? DefaultSchema : schema)}.{table}";

    private static string Key(string schema, string table) => $"{schema}.{table}";
}
