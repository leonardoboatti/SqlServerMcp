using Microsoft.Data.SqlClient;

namespace SqlServerMcp.Tests;

public class SqlServerDatabaseTests
{
    [DatabaseFact]
    public async Task Lista_so_as_tabelas_liberadas_com_descricao_e_linhas()
    {
        var tables = await TestDatabase.Create().ListTablesAsync(CancellationToken.None);

        Assert.Equal(
            ["dbo.Clientes", "dbo.ItensPedido", "dbo.Pedidos", "dbo.Produtos", "dbo.vw_VendasPorMes"],
            tables.Select(t => t.Name));
        Assert.DoesNotContain(tables, t => t.Name.Contains("Funcionarios"));

        var pedidos = tables.Single(t => t.Name == "dbo.Pedidos");
        Assert.Equal("tabela", pedidos.Type);
        Assert.Equal(400, pedidos.ApproximateRows);
        Assert.Equal("Pedidos feitos pelos clientes.", pedidos.Description);

        Assert.Equal("view", tables.Single(t => t.Name == "dbo.vw_VendasPorMes").Type);
    }

    [DatabaseFact]
    public async Task Descreve_colunas_chave_primaria_e_chaves_estrangeiras()
    {
        var table = await TestDatabase.Create().DescribeTableAsync("dbo", "Pedidos", CancellationToken.None);

        Assert.NotNull(table);
        var id = table.Columns.Single(c => c.Name == "Id");
        Assert.True(id.PrimaryKey);
        Assert.True(id.Identity);
        Assert.Equal("decimal(12,2)", table.Columns.Single(c => c.Name == "ValorTotal").Type);
        Assert.Equal("nvarchar(20)", table.Columns.Single(c => c.Name == "Status").Type);
        Assert.Contains("Cancelado", table.Columns.Single(c => c.Name == "Status").Description);

        var fk = Assert.Single(table.ForeignKeys);
        Assert.Equal("ClienteId", fk.Column);
        Assert.Equal("dbo.Clientes", fk.ReferencesTable);
        Assert.Equal("Id", fk.ReferencesColumn);
    }

    [DatabaseFact]
    public async Task Nao_mostra_chave_estrangeira_para_tabela_bloqueada()
    {
        var database = TestDatabase.Create("dbo.Pedidos");

        var table = await database.DescribeTableAsync("dbo", "Pedidos", CancellationToken.None);

        Assert.NotNull(table);
        Assert.Empty(table.ForeignKeys);
    }

    [DatabaseFact]
    public async Task Tabela_inexistente_retorna_null()
    {
        Assert.Null(await TestDatabase.Create().DescribeTableAsync("dbo", "NaoExiste", CancellationToken.None));
    }

    [DatabaseFact]
    public async Task Executa_consulta_com_acentos_e_tipos_variados()
    {
        var result = await TestDatabase.Create().QueryAsync(
            "SELECT Nome, Preco, Estoque FROM dbo.Produtos WHERE Categoria = N'Informática' ORDER BY Preco DESC",
            50,
            CancellationToken.None);

        Assert.Equal(["Nome", "Preco", "Estoque"], result.Columns);
        Assert.False(result.Truncated);
        Assert.Equal("Notebook 14\"", result.Rows[0][0]);
        Assert.Equal(3899.00m, result.Rows[0][1]);
    }

    [DatabaseFact]
    public async Task Colunas_date_voltam_sem_horario()
    {
        var result = await TestDatabase.Create().QueryAsync(
            "SELECT TOP 1 DataPedido, CAST('2026-01-02T03:04:05' AS datetime2(0)) AS Momento FROM dbo.Pedidos",
            1,
            CancellationToken.None);

        Assert.IsType<DateOnly>(result.Rows[0][0]);
        Assert.IsType<DateTime>(result.Rows[0][1]);
    }

    [DatabaseFact]
    public async Task Corta_o_resultado_no_limite_de_linhas()
    {
        var result = await TestDatabase.Create().QueryAsync("SELECT * FROM dbo.Clientes", 10, CancellationToken.None);

        Assert.Equal(10, result.RowCount);
        Assert.True(result.Truncated);
    }

    [DatabaseFact]
    public async Task Login_de_leitura_bloqueia_escrita_mesmo_sem_a_validacao()
    {
        // Chama o banco direto, sem o QueryValidator, para provar a última barreira: a permissão do login.
        var error = await Assert.ThrowsAsync<SqlException>(() =>
            TestDatabase.Create().QueryAsync("UPDATE dbo.Clientes SET Nome = 'x'", 10, CancellationToken.None));

        Assert.Equal(229, error.Number);
    }

    [DatabaseFact]
    public async Task Login_de_leitura_bloqueia_tabela_sensivel_mesmo_sem_a_validacao()
    {
        var error = await Assert.ThrowsAsync<SqlException>(() =>
            TestDatabase.Create().QueryAsync("SELECT * FROM dbo.Funcionarios", 10, CancellationToken.None));

        Assert.Equal(229, error.Number);
    }
}
