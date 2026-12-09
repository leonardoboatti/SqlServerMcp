using SqlServerMcp.Security;

namespace SqlServerMcp.Tests;

public class QueryValidatorTests
{
    private readonly QueryValidator _validator =
        new(new TableAllowList("dbo.Clientes,dbo.Pedidos,dbo.Produtos,dbo.ItensPedido,dbo.vw_VendasPorMes", "dbo"));

    [Theory]
    [InlineData("SELECT * FROM dbo.Clientes")]
    [InlineData("select Nome from Clientes where Estado = 'SP'")]
    [InlineData("SELECT TOP 10 [Nome] FROM [dbo].[Clientes] ORDER BY [Nome]")]
    [InlineData("SELECT c.Nome, COUNT(*) FROM dbo.Clientes c JOIN dbo.Pedidos p ON p.ClienteId = c.Id GROUP BY c.Nome")]
    [InlineData("SELECT * FROM dbo.Pedidos WHERE ClienteId IN (SELECT Id FROM dbo.Clientes WHERE Estado = 'RJ')")]
    [InlineData("SELECT Nome FROM dbo.Clientes UNION ALL SELECT Nome FROM dbo.Produtos")]
    [InlineData("SELECT * FROM dbo.vw_VendasPorMes")]
    [InlineData("SELECT * FROM dbo.Clientes WITH (NOLOCK)")]
    [InlineData("SELECT * FROM dbo.Pedidos ORDER BY DataPedido OFFSET 10 ROWS FETCH NEXT 10 ROWS ONLY")]
    [InlineData("SELECT GETDATE(), UPPER('a'), CAST(1 AS int)")]
    [InlineData("SELECT value FROM STRING_SPLIT('a,b', ',')")]
    [InlineData("SELECT * FROM OPENJSON('[1,2]')")]
    [InlineData("SELECT Id, Nome FROM dbo.Clientes FOR JSON PATH")]
    [InlineData("-- comentario\nSELECT * FROM dbo.Clientes;")]
    [InlineData("WITH Top5 AS (SELECT TOP 5 * FROM dbo.Pedidos ORDER BY ValorTotal DESC) SELECT * FROM Top5")]
    [InlineData("WITH A AS (SELECT Id FROM dbo.Clientes), B AS (SELECT * FROM A) SELECT * FROM B")]
    [InlineData("WITH N AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM N WHERE n < 5) SELECT * FROM N")]
    public void Aceita_consultas_de_leitura(string sql)
    {
        _validator.Validate(sql);
    }

    [Fact]
    public void Devolve_as_tabelas_lidas_sem_repetir_e_sem_ctes()
    {
        var query = _validator.Validate("""
            WITH Recentes AS (SELECT * FROM dbo.Pedidos WHERE DataPedido > '2026-01-01')
            SELECT c.Nome, r.ValorTotal
            FROM Recentes r
            JOIN Clientes c ON c.Id = r.ClienteId
            WHERE c.Id IN (SELECT ClienteId FROM dbo.Pedidos)
            """);

        Assert.Equal(["dbo.Clientes", "dbo.Pedidos"], query.Tables.Order());
    }

    [Theory]
    [InlineData("INSERT INTO dbo.Clientes (Nome) VALUES ('x')", "INSERT")]
    [InlineData("UPDATE dbo.Clientes SET Nome = 'x'", "UPDATE")]
    [InlineData("DELETE FROM dbo.Clientes", "DELETE")]
    [InlineData("MERGE dbo.Clientes AS t USING dbo.Pedidos AS s ON t.Id = s.ClienteId WHEN MATCHED THEN DELETE;", "MERGE")]
    [InlineData("TRUNCATE TABLE dbo.Clientes", "TRUNCATE")]
    [InlineData("DROP TABLE dbo.Clientes", "DROP")]
    [InlineData("CREATE TABLE dbo.X (Id int)", "CREATE")]
    [InlineData("ALTER TABLE dbo.Clientes ADD X int", "ALTER")]
    [InlineData("EXEC xp_cmdshell 'dir'", "EXEC")]
    [InlineData("EXECUTE sp_who", "EXEC")]
    [InlineData("WAITFOR DELAY '00:01:00'", "WAITFOR")]
    [InlineData("GRANT SELECT ON dbo.Clientes TO public", "GRANT")]
    public void Recusa_comandos_que_nao_sao_select(string sql, string command)
    {
        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains("Apenas consultas SELECT", error.Message);
        Assert.Contains(command, error.Message);
    }

    [Theory]
    [InlineData("SELECT * FROM dbo.Clientes; DELETE FROM dbo.Clientes")]
    [InlineData("SELECT 1 /* comentario */; DROP TABLE dbo.Clientes")]
    [InlineData("SELECT 1\nGO\nDELETE FROM dbo.Clientes")]
    [InlineData("SELECT 1 SELECT 2")]
    public void Recusa_mais_de_um_comando(string sql)
    {
        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains("apenas um comando", error.Message);
    }

    [Theory]
    [InlineData("SELECT * FROM dbo.Funcionarios", "dbo.Funcionarios")]
    [InlineData("SELECT * FROM Funcionarios", "dbo.Funcionarios")]
    [InlineData("SELECT * FROM rh.Clientes", "rh.Clientes")]
    [InlineData("SELECT * FROM sys.tables", "sys.tables")]
    [InlineData("SELECT * FROM INFORMATION_SCHEMA.TABLES", "INFORMATION_SCHEMA.TABLES")]
    [InlineData("SELECT c.* FROM dbo.Clientes c JOIN dbo.Funcionarios f ON f.Id = c.Id", "dbo.Funcionarios")]
    [InlineData("SELECT * FROM dbo.Clientes WHERE Id IN (SELECT Id FROM dbo.Funcionarios)", "dbo.Funcionarios")]
    [InlineData("SELECT (SELECT MAX(Salario) FROM dbo.Funcionarios) FROM dbo.Clientes", "dbo.Funcionarios")]
    [InlineData("SELECT * FROM dbo.Clientes WHERE EXISTS (SELECT 1 FROM [dbo].[Funcionarios])", "dbo.Funcionarios")]
    public void Recusa_tabelas_fora_da_lista(string sql, string table)
    {
        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains($"{table} não está liberada", error.Message);
    }

    [Fact]
    public void Cte_com_o_nome_de_uma_tabela_bloqueada_nao_libera_a_tabela_qualificada()
    {
        const string sql = "WITH Funcionarios AS (SELECT * FROM dbo.Clientes) SELECT * FROM dbo.Funcionarios";

        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains("dbo.Funcionarios não está liberada", error.Message);
    }

    [Fact]
    public void Cte_definida_depois_nao_esconde_tabela_bloqueada_numa_cte_anterior()
    {
        // Em "A", Funcionarios ainda não é a CTE (ela vem depois), então é a tabela dbo.Funcionarios.
        const string sql = """
            WITH A AS (SELECT * FROM Funcionarios),
                 Funcionarios AS (SELECT 1 AS x)
            SELECT * FROM A
            """;

        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains("dbo.Funcionarios não está liberada", error.Message);
    }

    [Fact]
    public void Cte_com_o_nome_de_uma_tabela_bloqueada_e_permitida_quando_usada_sem_schema()
    {
        _validator.Validate("WITH Funcionarios AS (SELECT Nome FROM dbo.Clientes) SELECT * FROM Funcionarios");
    }

    [Theory]
    [InlineData("SELECT * FROM OutroBanco.dbo.Clientes")]
    [InlineData("SELECT * FROM ServidorLigado.Loja.dbo.Clientes")]
    [InlineData("SELECT * FROM master..sysdatabases")]
    public void Recusa_outros_bancos_e_servidores(string sql)
    {
        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains("outros bancos ou servidores", error.Message);
    }

    [Theory]
    [InlineData("SELECT * FROM OPENROWSET('SQLNCLI', 'Server=x;Trusted_Connection=yes;', 'SELECT 1')", "OPENROWSET")]
    [InlineData("SELECT * FROM OPENROWSET(BULK 'C:\\segredo.txt', SINGLE_CLOB) AS x", "OPENROWSET")]
    [InlineData("SELECT * FROM OPENQUERY(ServidorLigado, 'SELECT 1')", "OPENQUERY")]
    [InlineData("SELECT * FROM OPENDATASOURCE('SQLNCLI', 'Data Source=x').Loja.dbo.Clientes", "OPENDATASOURCE")]
    public void Recusa_acesso_a_fontes_externas(string sql, string function)
    {
        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains($"{function} acessa fontes externas", error.Message);
    }

    [Theory]
    [InlineData("SELECT dbo.fnSalario(1)", "Funções definidas pelo usuário")]
    [InlineData("SELECT Nome FROM dbo.Clientes WHERE dbo.fnTemAcesso(Id) = 1", "Funções definidas pelo usuário")]
    [InlineData("SELECT * FROM dbo.fnFuncionarios()", "Funções que retornam tabela")]
    [InlineData("SELECT NEXT VALUE FOR dbo.SeqPedido", "NEXT VALUE FOR")]
    [InlineData("SELECT * INTO dbo.Copia FROM dbo.Clientes", "SELECT INTO")]
    [InlineData("SELECT * INTO #temp FROM dbo.Clientes", "SELECT INTO")]
    public void Recusa_recursos_que_burlam_a_lista_ou_alteram_o_banco(string sql, string message)
    {
        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains(message, error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("-- só comentário")]
    public void Recusa_consulta_vazia(string? sql)
    {
        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate(sql));

        Assert.Contains("Informe uma consulta", error.Message);
    }

    [Fact]
    public void Recusa_sql_invalido_informando_a_posicao()
    {
        var error = Assert.Throws<QueryValidationException>(() => _validator.Validate("SELEC * FORM dbo.Clientes"));

        Assert.Contains("SQL inválido na linha 1", error.Message);
    }
}
