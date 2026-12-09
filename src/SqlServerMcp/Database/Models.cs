namespace SqlServerMcp.Database;

public sealed record TableInfo(string Name, string Type, long? ApproximateRows, string? Description);

public sealed record ColumnInfo(
    string Name,
    string Type,
    bool Nullable,
    bool PrimaryKey,
    bool Identity,
    string? Description);

public sealed record ForeignKeyInfo(string Column, string ReferencesTable, string ReferencesColumn);

public sealed record TableDescription(
    string Name,
    string Type,
    string? Description,
    IReadOnlyList<ColumnInfo> Columns,
    IReadOnlyList<ForeignKeyInfo> ForeignKeys);

public sealed record QueryResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<object?[]> Rows,
    int RowCount,
    bool Truncated,
    long ElapsedMilliseconds);
