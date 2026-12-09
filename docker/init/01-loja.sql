-- Banco de exemplo: loja fictícia. Todos os dados são inventados.
-- Executado pelo serviço sqlserver-init do docker-compose.

IF DB_ID('Loja') IS NOT NULL
BEGIN
    ALTER DATABASE Loja SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE Loja;
END
GO

CREATE DATABASE Loja COLLATE Latin1_General_100_CI_AI_SC_UTF8;
GO

USE Loja;
GO

CREATE TABLE dbo.Clientes (
    Id           int IDENTITY PRIMARY KEY,
    Nome         nvarchar(100) NOT NULL,
    Email        nvarchar(150) NOT NULL,
    Cidade       nvarchar(60)  NOT NULL,
    Estado       char(2)       NOT NULL,
    DataCadastro date          NOT NULL
);

CREATE TABLE dbo.Produtos (
    Id        int IDENTITY PRIMARY KEY,
    Nome      nvarchar(100) NOT NULL,
    Categoria nvarchar(50)  NOT NULL,
    Preco     decimal(10,2) NOT NULL,
    Estoque   int           NOT NULL
);

CREATE TABLE dbo.Pedidos (
    Id         int IDENTITY PRIMARY KEY,
    ClienteId  int           NOT NULL REFERENCES dbo.Clientes (Id),
    DataPedido date          NOT NULL,
    Status     nvarchar(20)  NOT NULL,
    ValorTotal decimal(12,2) NOT NULL DEFAULT 0
);

CREATE TABLE dbo.ItensPedido (
    PedidoId      int           NOT NULL REFERENCES dbo.Pedidos (Id),
    ProdutoId     int           NOT NULL REFERENCES dbo.Produtos (Id),
    Quantidade    int           NOT NULL,
    PrecoUnitario decimal(10,2) NOT NULL,
    PRIMARY KEY (PedidoId, ProdutoId)
);

-- Tabela com dados sensíveis. Fica FORA da lista liberada para mostrar o bloqueio.
CREATE TABLE dbo.Funcionarios (
    Id      int IDENTITY PRIMARY KEY,
    Nome    nvarchar(100) NOT NULL,
    Cargo   nvarchar(60)  NOT NULL,
    Salario decimal(10,2) NOT NULL,
    Cpf     char(11)      NOT NULL
);
GO

CREATE VIEW dbo.vw_VendasPorMes AS
SELECT YEAR(p.DataPedido) AS Ano,
       MONTH(p.DataPedido) AS Mes,
       COUNT(*) AS Pedidos,
       SUM(p.ValorTotal) AS Faturamento
FROM dbo.Pedidos p
WHERE p.Status <> N'Cancelado'
GROUP BY YEAR(p.DataPedido), MONTH(p.DataPedido);
GO

-- Descrições (MS_Description). O servidor MCP devolve esses textos ao agente,
-- o que ajuda o modelo a entender o significado de cada tabela e coluna.
EXEC sp_addextendedproperty 'MS_Description', N'Clientes cadastrados na loja.', 'SCHEMA', 'dbo', 'TABLE', 'Clientes';
EXEC sp_addextendedproperty 'MS_Description', N'Sigla da UF do cliente, ex.: SP.', 'SCHEMA', 'dbo', 'TABLE', 'Clientes', 'COLUMN', 'Estado';
EXEC sp_addextendedproperty 'MS_Description', N'Catálogo de produtos à venda.', 'SCHEMA', 'dbo', 'TABLE', 'Produtos';
EXEC sp_addextendedproperty 'MS_Description', N'Quantidade disponível em estoque.', 'SCHEMA', 'dbo', 'TABLE', 'Produtos', 'COLUMN', 'Estoque';
EXEC sp_addextendedproperty 'MS_Description', N'Pedidos feitos pelos clientes.', 'SCHEMA', 'dbo', 'TABLE', 'Pedidos';
EXEC sp_addextendedproperty 'MS_Description', N'Situação: Pendente, Pago, Enviado, Entregue ou Cancelado.', 'SCHEMA', 'dbo', 'TABLE', 'Pedidos', 'COLUMN', 'Status';
EXEC sp_addextendedproperty 'MS_Description', N'Soma de Quantidade x PrecoUnitario dos itens.', 'SCHEMA', 'dbo', 'TABLE', 'Pedidos', 'COLUMN', 'ValorTotal';
EXEC sp_addextendedproperty 'MS_Description', N'Produtos de cada pedido.', 'SCHEMA', 'dbo', 'TABLE', 'ItensPedido';
EXEC sp_addextendedproperty 'MS_Description', N'Preço do produto no momento da compra.', 'SCHEMA', 'dbo', 'TABLE', 'ItensPedido', 'COLUMN', 'PrecoUnitario';
EXEC sp_addextendedproperty 'MS_Description', N'Faturamento mensal, sem pedidos cancelados.', 'SCHEMA', 'dbo', 'VIEW', 'vw_VendasPorMes';
EXEC sp_addextendedproperty 'MS_Description', N'Dados de RH. Confidencial.', 'SCHEMA', 'dbo', 'TABLE', 'Funcionarios';
GO

-- Dados gerados de forma determinística (sempre os mesmos).
SET NOCOUNT ON;

DECLARE @Nomes TABLE (i int IDENTITY(0,1), v nvarchar(30));
INSERT @Nomes (v) VALUES (N'Ana'),(N'Bruno'),(N'Carla'),(N'Diego'),(N'Elaine'),(N'Felipe'),(N'Gabriela'),(N'Henrique'),
                         (N'Isabela'),(N'João'),(N'Larissa'),(N'Marcos'),(N'Natália'),(N'Otávio'),(N'Patrícia'),(N'Rafael');

DECLARE @Sobrenomes TABLE (i int IDENTITY(0,1), v nvarchar(30));
INSERT @Sobrenomes (v) VALUES (N'Silva'),(N'Souza'),(N'Oliveira'),(N'Santos'),(N'Pereira'),(N'Lima'),(N'Costa'),(N'Rodrigues'),
                              (N'Almeida'),(N'Gomes'),(N'Ribeiro'),(N'Martins');

DECLARE @Cidades TABLE (i int IDENTITY(0,1), Cidade nvarchar(60), Estado char(2));
INSERT @Cidades (Cidade, Estado) VALUES (N'São Paulo','SP'),(N'Campinas','SP'),(N'Rio de Janeiro','RJ'),(N'Niterói','RJ'),
                                        (N'Belo Horizonte','MG'),(N'Curitiba','PR'),(N'Porto Alegre','RS'),(N'Salvador','BA'),
                                        (N'Recife','PE'),(N'Florianópolis','SC');

;WITH n AS (SELECT TOP (80) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS k FROM sys.all_objects)
INSERT dbo.Clientes (Nome, Email, Cidade, Estado, DataCadastro)
SELECT nm.v + N' ' + sb.v,
       LOWER(nm.v + N'.' + sb.v + CAST(n.k AS nvarchar(5)) + N'@exemplo.com'),
       c.Cidade, c.Estado,
       DATEADD(DAY, (n.k * 37) % 900, '2023-06-01')
FROM n
JOIN @Nomes nm ON nm.i = n.k % 16
JOIN @Sobrenomes sb ON sb.i = (n.k * 7) % 12
JOIN @Cidades c ON c.i = (n.k * 3) % 10;

INSERT dbo.Produtos (Nome, Categoria, Preco, Estoque) VALUES
    (N'Notebook 14"', N'Informática', 3899.00, 25), (N'Mouse sem fio', N'Informática', 89.90, 300),
    (N'Teclado mecânico', N'Informática', 349.00, 120), (N'Monitor 27"', N'Informática', 1499.00, 40),
    (N'Fone Bluetooth', N'Áudio', 249.90, 200), (N'Caixa de som', N'Áudio', 399.00, 80),
    (N'Smartphone', N'Celulares', 2299.00, 60), (N'Capa para celular', N'Celulares', 49.90, 500),
    (N'Carregador rápido', N'Celulares', 119.00, 350), (N'Cafeteira', N'Casa', 299.00, 70),
    (N'Air fryer', N'Casa', 549.00, 55), (N'Liquidificador', N'Casa', 189.00, 90),
    (N'Cadeira de escritório', N'Móveis', 899.00, 30), (N'Mesa digitadora', N'Móveis', 649.00, 20),
    (N'Luminária LED', N'Casa', 129.00, 150), (N'Webcam Full HD', N'Informática', 279.00, 110),
    (N'HD externo 1 TB', N'Informática', 399.00, 75), (N'Smartwatch', N'Celulares', 899.00, 45),
    (N'Mochila para notebook', N'Acessórios', 199.00, 130), (N'Garrafa térmica', N'Acessórios', 89.00, 260);

DECLARE @Status TABLE (i int IDENTITY(0,1), v nvarchar(20));
INSERT @Status (v) VALUES (N'Entregue'),(N'Entregue'),(N'Entregue'),(N'Enviado'),(N'Pago'),(N'Pendente'),(N'Cancelado');

;WITH n AS (SELECT TOP (400) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS k FROM sys.all_objects)
INSERT dbo.Pedidos (ClienteId, DataPedido, Status)
SELECT 1 + (n.k * 13) % 80,
       DATEADD(DAY, (n.k * 11) % 540, '2025-01-01'),
       s.v
FROM n
JOIN @Status s ON s.i = (n.k * 5) % 7;

;WITH itens AS (
    SELECT p.Id AS PedidoId, x.j
    FROM dbo.Pedidos p
    CROSS APPLY (SELECT TOP (1 + p.Id % 3) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS j FROM sys.all_objects) x
)
INSERT dbo.ItensPedido (PedidoId, ProdutoId, Quantidade, PrecoUnitario)
SELECT i.PedidoId, pr.Id, 1 + (i.PedidoId + i.j) % 3, pr.Preco
FROM itens i
JOIN dbo.Produtos pr ON pr.Id = 1 + (i.PedidoId * 7 + i.j * 5) % 20;

UPDATE p
SET ValorTotal = t.Total
FROM dbo.Pedidos p
JOIN (SELECT PedidoId, SUM(Quantidade * PrecoUnitario) AS Total FROM dbo.ItensPedido GROUP BY PedidoId) t
  ON t.PedidoId = p.Id;

INSERT dbo.Funcionarios (Nome, Cargo, Salario, Cpf) VALUES
    (N'Fernanda Rocha', N'Gerente de Loja', 12500.00, '00000000001'),
    (N'Lucas Mendes', N'Vendedor', 3200.00, '00000000002'),
    (N'Paula Teixeira', N'Analista Financeiro', 6800.00, '00000000003');
GO
