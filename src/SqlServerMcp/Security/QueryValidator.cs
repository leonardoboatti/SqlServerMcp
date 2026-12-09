using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlServerMcp.Security;

/// <summary>Consulta aprovada, com as tabelas que ela lê.</summary>
public sealed record ValidatedQuery(string Sql, IReadOnlyList<string> Tables);

/// <summary>Consulta recusada. A mensagem volta para o agente, para ele poder corrigir a consulta.</summary>
public sealed class QueryValidationException(string message) : Exception(message);

/// <summary>
/// Valida o SQL com o analisador oficial de T-SQL da Microsoft (ScriptDom) antes de enviar ao banco.
/// Só aceita um único SELECT que leia tabelas da <see cref="TableAllowList"/>.
/// </summary>
/// <remarks>
/// O analisador lê a estrutura do comando, então comentários, quebras de linha, colchetes
/// e vários comandos separados por ponto e vírgula não enganam a validação, como enganariam
/// uma busca por texto. Mesmo assim, ele é a primeira barreira: o login do banco deve ter
/// apenas permissão de leitura.
/// </remarks>
public sealed class QueryValidator(TableAllowList allowList)
{
    public ValidatedQuery Validate(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new QueryValidationException("Informe uma consulta SELECT.");
        }

        var parser = new TSql160Parser(initialQuotedIdentifiers: true);
        TSqlFragment fragment;
        using (var reader = new StringReader(sql))
        {
            fragment = parser.Parse(reader, out var errors);
            if (errors.Count > 0)
            {
                var error = errors[0];
                throw new QueryValidationException($"SQL inválido na linha {error.Line}, coluna {error.Column}: {error.Message}");
            }
        }

        var statements = ((TSqlScript)fragment).Batches.SelectMany(b => b.Statements).ToList();
        if (statements.Count == 0)
        {
            throw new QueryValidationException("Informe uma consulta SELECT.");
        }

        if (statements.Count > 1)
        {
            throw new QueryValidationException($"Envie apenas um comando por vez. Foram encontrados {statements.Count}.");
        }

        if (statements[0] is not SelectStatement select)
        {
            throw new QueryValidationException(
                $"Apenas consultas SELECT são permitidas. Comando recebido: {Describe(statements[0])}.");
        }

        if (select.Into is not null)
        {
            throw new QueryValidationException("SELECT INTO cria uma tabela e não é permitido.");
        }

        var visitor = new ReferenceVisitor();
        select.Accept(visitor);

        if (visitor.Violations.Count > 0)
        {
            throw new QueryValidationException(visitor.Violations[0]);
        }

        var tables = ResolveTables(select, visitor.Tables);
        return new ValidatedQuery(sql, tables);
    }

    /// <summary>
    /// Confere cada tabela citada. Nomes que correspondem a uma CTE visível naquele ponto
    /// não são tabelas e ficam de fora.
    /// </summary>
    private List<string> ResolveTables(SelectStatement select, List<SchemaObjectName> references)
    {
        var ctes = select.WithCtesAndXmlNamespaces?.CommonTableExpressions ?? [];
        var tables = new List<string>();

        foreach (var reference in references)
        {
            if (reference.ServerIdentifier is not null || reference.DatabaseIdentifier is not null)
            {
                throw new QueryValidationException(
                    $"Consultas a outros bancos ou servidores não são permitidas: {Format(reference)}.");
            }

            var schema = reference.SchemaIdentifier?.Value;
            var name = reference.BaseIdentifier.Value;

            if (schema is null && IsVisibleCte(name, reference, ctes))
            {
                continue;
            }

            if (!allowList.IsAllowed(schema, name))
            {
                throw new QueryValidationException(
                    $"A tabela {allowList.Normalize(schema, name)} não está liberada. Use listar_tabelas para ver as tabelas disponíveis.");
            }

            var normalized = allowList.Normalize(schema, name);
            if (!tables.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                tables.Add(normalized);
            }
        }

        return tables;
    }

    /// <summary>
    /// Dentro da definição da CTE número i, só são visíveis ela mesma (recursão) e as anteriores.
    /// Na consulta principal, todas são visíveis. Sem essa regra, uma CTE definida depois poderia
    /// "esconder" uma tabela bloqueada citada numa CTE anterior.
    /// </summary>
    private static bool IsVisibleCte(string name, SchemaObjectName reference, IList<CommonTableExpression> ctes)
    {
        for (var i = 0; i < ctes.Count; i++)
        {
            var cte = ctes[i];
            var start = cte.StartOffset;
            var end = cte.StartOffset + cte.FragmentLength;

            if (reference.StartOffset >= start && reference.StartOffset < end)
            {
                return ctes.Take(i + 1).Any(c => Same(c.ExpressionName.Value, name));
            }
        }

        return ctes.Any(c => Same(c.ExpressionName.Value, name));
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Format(SchemaObjectName name) =>
        string.Join('.', name.Identifiers.Select(i => i.Value));

    private static string Describe(TSqlStatement statement) => statement switch
    {
        InsertStatement => "INSERT",
        UpdateStatement => "UPDATE",
        DeleteStatement => "DELETE",
        MergeStatement => "MERGE",
        TruncateTableStatement => "TRUNCATE",
        ExecuteStatement => "EXEC",
        WaitForStatement => "WAITFOR",
        DeclareVariableStatement => "DECLARE",
        _ when statement.GetType().Name.StartsWith("Drop", StringComparison.Ordinal) => "DROP",
        _ when statement.GetType().Name.StartsWith("Create", StringComparison.Ordinal) => "CREATE",
        _ when statement.GetType().Name.StartsWith("Alter", StringComparison.Ordinal) => "ALTER",
        _ => statement.GetType().Name.Replace("Statement", string.Empty).ToUpperInvariant()
    };

    /// <summary>Percorre a árvore do SELECT juntando as tabelas citadas e os recursos proibidos.</summary>
    private sealed class ReferenceVisitor : TSqlFragmentVisitor
    {
        public List<SchemaObjectName> Tables { get; } = [];

        public List<string> Violations { get; } = [];

        public override void Visit(NamedTableReference node) => Tables.Add(node.SchemaObject);

        public override void Visit(FullTextTableReference node) => Tables.Add(node.TableName);

        public override void Visit(OpenRowsetTableReference node) => External("OPENROWSET");

        public override void Visit(BulkOpenRowset node) => External("OPENROWSET");

        public override void Visit(InternalOpenRowset node) => External("OPENROWSET");

        public override void Visit(OpenQueryTableReference node) => External("OPENQUERY");

        public override void Visit(AdHocTableReference node) => External("OPENDATASOURCE");

        public override void Visit(SchemaObjectFunctionTableReference node) =>
            Violations.Add($"Funções que retornam tabela não são permitidas: {Format(node.SchemaObject)}.");

        public override void Visit(FunctionCall node)
        {
            // Funções do usuário exigem schema (dbo.funcao). Elas podem ler tabelas fora da lista liberada.
            if (node.CallTarget is MultiPartIdentifierCallTarget target)
            {
                var name = string.Join('.', target.MultiPartIdentifier.Identifiers.Select(i => i.Value).Append(node.FunctionName.Value));
                Violations.Add($"Funções definidas pelo usuário não são permitidas: {name}.");
            }
        }

        // NEXT VALUE FOR avança uma sequence, ou seja, altera o banco.
        public override void Visit(NextValueForExpression node) =>
            Violations.Add("NEXT VALUE FOR altera uma sequence e não é permitido.");

        private void External(string function) =>
            Violations.Add($"{function} acessa fontes externas e não é permitido.");
    }
}
