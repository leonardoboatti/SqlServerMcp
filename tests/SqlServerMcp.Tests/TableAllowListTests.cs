using SqlServerMcp.Security;

namespace SqlServerMcp.Tests;

public class TableAllowListTests
{
    [Fact]
    public void Aceita_schema_tabela_tabela_sem_schema_e_schema_inteiro()
    {
        var list = new TableAllowList("dbo.Clientes, Pedidos; vendas.*", "dbo");

        Assert.True(list.IsAllowed("dbo", "Clientes"));
        Assert.True(list.IsAllowed(null, "Clientes"));
        Assert.True(list.IsAllowed("dbo", "Pedidos"));
        Assert.True(list.IsAllowed("vendas", "QualquerTabela"));
        Assert.False(list.IsAllowed("dbo", "Funcionarios"));
        Assert.False(list.IsAllowed("rh", "Clientes"));
    }

    [Fact]
    public void Ignora_maiusculas_e_colchetes()
    {
        var list = new TableAllowList("[dbo].[Clientes]", "dbo");

        Assert.True(list.IsAllowed("DBO", "clientes"));
    }

    [Fact]
    public void Lista_vazia_bloqueia_tudo()
    {
        var list = new TableAllowList("", "dbo");

        Assert.True(list.IsEmpty);
        Assert.False(list.IsAllowed("dbo", "Clientes"));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("*.*")]
    [InlineData("*.Clientes")]
    [InlineData("banco.dbo.Clientes")]
    public void Recusa_entradas_amplas_demais_ou_invalidas(string entry)
    {
        Assert.Throws<ArgumentException>(() => new TableAllowList(entry, "dbo"));
    }

    [Fact]
    public void Lista_as_entradas_em_ordem()
    {
        var list = new TableAllowList("dbo.Pedidos,dbo.Clientes,vendas.*", "dbo");

        Assert.Equal(["dbo.Clientes", "dbo.Pedidos", "vendas.*"], list.Entries);
    }
}
