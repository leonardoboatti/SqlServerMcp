-- Login só de leitura usado pelo servidor MCP. É a última barreira de segurança:
-- mesmo que uma consulta passe pela validação, o banco não deixa alterar nada
-- nem ler tabelas sem permissão.
-- A senha vem da variável do sqlcmd: -v MCP_PASSWORD="..."

USE master;
GO

IF SUSER_ID('mcp_leitura') IS NULL
    CREATE LOGIN mcp_leitura WITH PASSWORD = '$(MCP_PASSWORD)', CHECK_POLICY = ON, DEFAULT_DATABASE = Loja;
ELSE
    ALTER LOGIN mcp_leitura WITH PASSWORD = '$(MCP_PASSWORD)';
GO

USE Loja;
GO

IF USER_ID('mcp_leitura') IS NULL
    CREATE USER mcp_leitura FOR LOGIN mcp_leitura WITH DEFAULT_SCHEMA = dbo;
GO

-- Permissão de SELECT só nas tabelas liberadas. Nada de db_datareader (que liberaria tudo).
GRANT SELECT ON dbo.Clientes        TO mcp_leitura;
GRANT SELECT ON dbo.Produtos        TO mcp_leitura;
GRANT SELECT ON dbo.Pedidos         TO mcp_leitura;
GRANT SELECT ON dbo.ItensPedido     TO mcp_leitura;
GRANT SELECT ON dbo.vw_VendasPorMes TO mcp_leitura;

-- Bloqueio explícito dos dados sensíveis.
DENY SELECT ON dbo.Funcionarios TO mcp_leitura;
GO
