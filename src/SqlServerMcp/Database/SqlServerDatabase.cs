using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using SqlServerMcp.Configuration;
using SqlServerMcp.Security;

namespace SqlServerMcp.Database;

/// <summary>Acesso ao SQL Server. Toda consulta de metadados usa parâmetros e respeita a lista de tabelas liberadas.</summary>
public sealed class SqlServerDatabase(IOptions<SqlMcpOptions> options, TableAllowList allowList)
{
    private readonly SqlMcpOptions _options = options.Value;

    public async Task<IReadOnlyList<TableInfo>> ListTablesAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT s.name, o.name, o.type,
                   (SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = o.object_id AND p.index_id IN (0, 1)),
                   CAST(ep.value AS nvarchar(4000))
            FROM sys.objects o
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            LEFT JOIN sys.extended_properties ep
                   ON ep.class = 1 AND ep.major_id = o.object_id AND ep.minor_id = 0 AND ep.name = 'MS_Description'
            WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
            ORDER BY s.name, o.name
            """;

        await using var connection = await OpenAsync(cancellationToken);
        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var tables = new List<TableInfo>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var schema = reader.GetString(0);
            var name = reader.GetString(1);
            if (!allowList.IsAllowed(schema, name))
            {
                continue;
            }

            tables.Add(new TableInfo(
                $"{schema}.{name}",
                TypeName(reader.GetString(2)),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return tables;
    }

    /// <summary>Retorna colunas, chave primária e chaves estrangeiras, ou null se a tabela não existir.</summary>
    public async Task<TableDescription?> DescribeTableAsync(string schema, string table, CancellationToken cancellationToken)
    {
        const string objectSql = """
            SELECT o.object_id, o.type, CAST(ep.value AS nvarchar(4000))
            FROM sys.objects o
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            LEFT JOIN sys.extended_properties ep
                   ON ep.class = 1 AND ep.major_id = o.object_id AND ep.minor_id = 0 AND ep.name = 'MS_Description'
            WHERE s.name = @schema AND o.name = @table AND o.type IN ('U', 'V')
            """;

        const string columnsSql = """
            SELECT c.name, t.name, c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity,
                   CASE WHEN pk.column_id IS NULL THEN 0 ELSE 1 END,
                   CAST(ep.value AS nvarchar(4000))
            FROM sys.columns c
            JOIN sys.types t ON t.user_type_id = c.user_type_id
            LEFT JOIN (
                SELECT ic.object_id, ic.column_id
                FROM sys.indexes i
                JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                WHERE i.is_primary_key = 1
            ) pk ON pk.object_id = c.object_id AND pk.column_id = c.column_id
            LEFT JOIN sys.extended_properties ep
                   ON ep.class = 1 AND ep.major_id = c.object_id AND ep.minor_id = c.column_id AND ep.name = 'MS_Description'
            WHERE c.object_id = @object_id
            ORDER BY c.column_id
            """;

        const string foreignKeysSql = """
            SELECT pc.name, rs.name, rt.name, rc.name
            FROM sys.foreign_key_columns fkc
            JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
            JOIN sys.objects rt ON rt.object_id = fkc.referenced_object_id
            JOIN sys.schemas rs ON rs.schema_id = rt.schema_id
            JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
            WHERE fkc.parent_object_id = @object_id
            ORDER BY fkc.constraint_object_id, fkc.constraint_column_id
            """;

        await using var connection = await OpenAsync(cancellationToken);

        int objectId;
        string type;
        string? description;
        await using (var command = CreateCommand(objectSql, connection))
        {
            command.Parameters.Add(new SqlParameter("@schema", SqlDbType.NVarChar, 128) { Value = schema });
            command.Parameters.Add(new SqlParameter("@table", SqlDbType.NVarChar, 128) { Value = table });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            objectId = reader.GetInt32(0);
            type = TypeName(reader.GetString(1));
            description = reader.IsDBNull(2) ? null : reader.GetString(2);
        }

        var columns = new List<ColumnInfo>();
        await using (var command = CreateCommand(columnsSql, connection))
        {
            command.Parameters.Add(new SqlParameter("@object_id", SqlDbType.Int) { Value = objectId });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add(new ColumnInfo(
                    reader.GetString(0),
                    FormatType(reader.GetString(1), reader.GetInt16(2), reader.GetByte(3), reader.GetByte(4)),
                    reader.GetBoolean(5),
                    reader.GetInt32(7) == 1,
                    reader.GetBoolean(6),
                    reader.IsDBNull(8) ? null : reader.GetString(8)));
            }
        }

        var foreignKeys = new List<ForeignKeyInfo>();
        await using (var command = CreateCommand(foreignKeysSql, connection))
        {
            command.Parameters.Add(new SqlParameter("@object_id", SqlDbType.Int) { Value = objectId });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                // Relacionamentos com tabelas bloqueadas não aparecem, para não revelar o que não está liberado.
                if (allowList.IsAllowed(reader.GetString(1), reader.GetString(2)))
                {
                    foreignKeys.Add(new ForeignKeyInfo(
                        reader.GetString(0),
                        $"{reader.GetString(1)}.{reader.GetString(2)}",
                        reader.GetString(3)));
                }
            }
        }

        return new TableDescription($"{schema}.{table}", type, description, columns, foreignKeys);
    }

    /// <summary>
    /// Executa uma consulta já validada. Lê no máximo <paramref name="maxRows"/> linhas e roda dentro
    /// de uma transação que sempre é desfeita, como camada extra de proteção.
    /// </summary>
    public async Task<QueryResult> QueryAsync(string sql, int maxRows, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        try
        {
            await using var command = CreateCommand(sql, connection);
            command.Transaction = transaction;

            var rows = new List<object?[]>();
            var truncated = false;
            string[] columns;

            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                columns = Enumerable.Range(0, reader.FieldCount)
                    .Select(i => string.IsNullOrEmpty(reader.GetName(i)) ? $"coluna{i + 1}" : reader.GetName(i))
                    .ToArray();

                while (await reader.ReadAsync(cancellationToken))
                {
                    if (rows.Count == maxRows)
                    {
                        truncated = true;
                        // Interrompe a consulta no servidor em vez de ler o resto das linhas.
                        command.Cancel();
                        break;
                    }

                    var values = new object?[reader.FieldCount];
                    for (var i = 0; i < values.Length; i++)
                    {
                        values[i] = ReadValue(reader, i);
                    }

                    rows.Add(values);
                }
            }

            return new QueryResult(columns, rows, rows.Count, truncated, stopwatch.ElapsedMilliseconds);
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(_options.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private SqlCommand CreateCommand(string sql, SqlConnection connection) =>
        new(sql, connection) { CommandTimeout = _options.CommandTimeoutSeconds };

    private object? ReadValue(SqlDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        object value;
        try
        {
            value = reader.GetValue(ordinal);
        }
        catch (Exception ex) when (ex is InvalidCastException or FileNotFoundException or NotSupportedException)
        {
            return $"(tipo {reader.GetDataTypeName(ordinal)} não suportado)";
        }

        return value switch
        {
            DateTime date when reader.GetDataTypeName(ordinal) == "date" => DateOnly.FromDateTime(date),
            string text when text.Length > _options.MaxCellLength =>
                string.Concat(text.AsSpan(0, _options.MaxCellLength), $"... ({text.Length} caracteres)"),
            byte[] bytes => $"(binário, {bytes.Length} bytes)",
            _ => value
        };
    }

    private static string TypeName(string type) => type.Trim() == "V" ? "view" : "tabela";

    private static string FormatType(string type, short maxLength, byte precision, byte scale) => type switch
    {
        "varchar" or "char" or "varbinary" or "binary" => $"{type}({(maxLength == -1 ? "max" : maxLength)})",
        "nvarchar" or "nchar" => $"{type}({(maxLength == -1 ? "max" : maxLength / 2)})",
        "decimal" or "numeric" => $"{type}({precision},{scale})",
        "datetime2" or "time" or "datetimeoffset" => $"{type}({scale})",
        _ => type
    };
}
