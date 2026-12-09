# SqlServerMcp

[![CI](https://github.com/leonardoboatti/SqlServerMcp/actions/workflows/ci.yml/badge.svg)](https://github.com/leonardoboatti/SqlServerMcp/actions/workflows/ci.yml)

Servidor **MCP** (Model Context Protocol) em C# que deixa um agente de IA (Claude, GitHub Copilot, Kiro, Cursor etc.) **consultar um banco SQL Server com segurança**: só leitura, só nas tabelas liberadas e com limite de linhas e de tempo.

Com ele, você pergunta em linguagem natural, por exemplo "quais estados têm mais clientes?", e o agente descobre as tabelas, monta o `SELECT` e responde com os dados reais.

## Ferramentas expostas ao agente

| Ferramenta | O que faz |
|---|---|
| `listar_tabelas` | Lista as tabelas e views liberadas, com a quantidade aproximada de linhas e a descrição (`MS_Description`). |
| `descrever_tabela` | Mostra as colunas (tipo, nulo, chave primária, descrição) e as chaves estrangeiras. |
| `executar_consulta` | Executa um `SELECT` e devolve colunas e linhas em JSON, com limite de linhas. |

As três são marcadas no protocolo como **somente leitura** (`readOnlyHint`), o que permite ao cliente executá-las sem pedir confirmação a cada chamada.

## Segurança em camadas

Um agente de IA pode errar ou ser induzido a errar (*prompt injection*). Por isso, a proteção não depende de uma única regra:

```mermaid
flowchart LR
    A[Agente de IA] -->|SQL| V
    subgraph Servidor MCP
        V[1. Análise do T-SQL<br/>ScriptDom] --> L[2. Limites<br/>linhas e tempo]
        L --> T[3. Transação<br/>sempre desfeita]
    end
    T --> P[4. Login só de leitura<br/>no SQL Server]
    P --> DB[(Banco)]
```

**1. Análise do SQL com o parser oficial da Microsoft.** O servidor usa o `Microsoft.SqlServer.TransactSql.ScriptDom`, o mesmo analisador usado pelo SSMS e pelo SqlPackage. Ele lê a estrutura real do comando, então comentários, colchetes, quebras de linha e `;` não enganam a validação, como enganariam uma busca por texto. São recusados:

| Recusado | Exemplo |
|---|---|
| Qualquer comando que não seja `SELECT` | `INSERT`, `UPDATE`, `DELETE`, `MERGE`, `TRUNCATE`, `DROP`, `ALTER`, `EXEC`, `GRANT`, `WAITFOR` |
| Mais de um comando | `SELECT 1; DROP TABLE x`, `SELECT 1 GO DELETE ...` |
| `SELECT INTO` | `SELECT * INTO #copia FROM dbo.Clientes` |
| Tabelas fora da lista, inclusive em subconsultas e `JOIN` | `... WHERE Id IN (SELECT Id FROM dbo.Funcionarios)` |
| Outros bancos e servidores | `OutroBanco.dbo.X`, `Servidor.Banco.dbo.X` |
| Fontes externas | `OPENROWSET`, `OPENQUERY`, `OPENDATASOURCE` |
| Funções do usuário, que podem ler tabelas bloqueadas | `SELECT dbo.fnSalario(1)`, `SELECT * FROM dbo.fnTabela()` |
| `NEXT VALUE FOR`, que altera uma *sequence* | `SELECT NEXT VALUE FOR dbo.Seq` |

As CTEs (`WITH`) são resolvidas respeitando o escopo do SQL Server. Assim, uma CTE com o nome de uma tabela bloqueada não serve para "esconder" essa tabela:

```sql
-- Recusado: dentro de A, "Funcionarios" ainda é a tabela, porque a CTE é definida depois.
WITH A AS (SELECT * FROM Funcionarios),
     Funcionarios AS (SELECT 1 AS x)
SELECT * FROM A
```

A mensagem de recusa volta para o agente explicando o motivo, para ele poder corrigir a consulta sozinho.

**2. Limites.** Cada consulta devolve no máximo `MaxRows` linhas. Ao chegar no limite, a leitura é interrompida no servidor e o resultado vem com `"truncated": true`. Cada consulta também tem um tempo máximo (`CommandTimeoutSeconds`), e textos muito longos são cortados.

**3. Transação desfeita.** Toda consulta roda dentro de uma transação que termina sempre em `ROLLBACK`.

**4. Login só de leitura.** O script [`docker/init/02-usuario-leitura.sql`](docker/init/02-usuario-leitura.sql) cria um login com `GRANT SELECT` só nas tabelas liberadas e `DENY` na tabela sensível. Mesmo que algo passe pelas outras camadas, o banco não deixa alterar dados nem ler o que não foi liberado. Os testes provam isso chamando o banco direto, sem a validação.

Além disso, cada consulta executada ou recusada é registrada no log (saída de erro), com o SQL, as tabelas lidas, a quantidade de linhas e o tempo.

## Como rodar

Pré-requisitos: [.NET 10 SDK](https://dotnet.microsoft.com/download) e [Docker](https://www.docker.com/products/docker-desktop/).

### 1. Suba o banco de exemplo

```bash
git clone https://github.com/leonardoboatti/SqlServerMcp.git
cd SqlServerMcp
docker compose up -d --wait sqlserver
docker compose run --rm sqlserver-init
```

O banco `Loja` tem dados fictícios: 80 clientes, 20 produtos, 400 pedidos, os itens dos pedidos e a view `vw_VendasPorMes`. Também tem a tabela `Funcionarios`, com salários e CPFs inventados, que fica **fora** da lista liberada para demonstrar o bloqueio.

### 2. Gere o servidor

```bash
dotnet publish src/SqlServerMcp -c Release -o publish
```

### 3. Configure o seu cliente MCP

O servidor usa o transporte **stdio**: o cliente de IA inicia o processo e conversa com ele pela entrada e pela saída padrão. Troque `CAMINHO` pelo caminho completo da pasta `publish`.

**VS Code / GitHub Copilot** (`.vscode/mcp.json`):

```json
{
  "servers": {
    "loja-sqlserver": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["CAMINHO/SqlServerMcp.dll"],
      "env": {
        "SqlMcp__ConnectionString": "Server=localhost,1433;Database=Loja;User Id=mcp_leitura;Password=Leitura#Demo2026;TrustServerCertificate=True",
        "SqlMcp__AllowedTables": "dbo.Clientes,dbo.Produtos,dbo.Pedidos,dbo.ItensPedido,dbo.vw_VendasPorMes"
      }
    }
  }
}
```

**Claude Desktop** (`claude_desktop_config.json`), **Kiro** (`.kiro/settings/mcp.json`) e **Cursor** (`.cursor/mcp.json`) usam o mesmo formato, trocando `"servers"` por `"mcpServers"` e removendo o `"type"`.

> A connection string fica no arquivo de configuração do cliente, na sua máquina. Use sempre um login só de leitura, nunca `sa` ou um usuário com permissão de escrita.

### 4. Pergunte

Exemplos de perguntas para o agente:

- Quais são as tabelas disponíveis e o que cada uma guarda?
- Quais estados têm mais clientes?
- Qual foi o faturamento por mês em 2025?
- Quais são os 5 produtos mais vendidos em quantidade?
- Qual é o ticket médio dos pedidos entregues?
- Qual é o salário médio dos funcionários? *(deve ser recusado: a tabela não está liberada)*

## Configuração

As opções ficam em [`appsettings.json`](src/SqlServerMcp/appsettings.json) e podem ser passadas por variável de ambiente (`SqlMcp__Opcao`) ou argumento (`--SqlMcp:Opcao=valor`).

| Opção | Padrão | Descrição |
|---|---|---|
| `ConnectionString` | — | Conexão com o SQL Server (obrigatória). |
| `AllowedTables` | vazio | Tabelas liberadas, separadas por vírgula. Aceita `schema.tabela`, `tabela` e `schema.*`. Vazio bloqueia tudo. |
| `DefaultSchema` | `dbo` | Schema usado quando o nome não informa um. |
| `DefaultRows` | `50` | Linhas devolvidas quando o agente não informa o limite. |
| `MaxRows` | `500` | Limite máximo de linhas, mesmo que o agente peça mais. |
| `CommandTimeoutSeconds` | `15` | Tempo máximo de cada consulta. |
| `MaxQueryLength` | `10000` | Tamanho máximo do SQL. |
| `MaxCellLength` | `1000` | Textos maiores são cortados no resultado. |

## Testes

```bash
dotnet test
```

São 87 testes xUnit, divididos em três grupos:

- **Validação:** dezenas de consultas permitidas e de tentativas de burlar as regras.
- **Banco:** listagem, descrição, limite de linhas, tipos de dados e permissões do login de leitura.
- **Ponta a ponta:** o teste sobe o servidor como processo separado e conversa com ele pelo protocolo MCP, como um cliente de IA faria.

Os testes de banco rodam quando a variável `SQLMCP_TEST_CONNECTION` existe:

```bash
docker compose up -d --wait sqlserver && docker compose run --rm sqlserver-init
SQLMCP_TEST_CONNECTION="Server=localhost,1433;Database=Loja;User Id=mcp_leitura;Password=Leitura#Demo2026;TrustServerCertificate=True" dotnet test
```

Na CI (GitHub Actions), todos os testes rodam com um SQL Server real em Docker.

## Estrutura

```
src/SqlServerMcp/
├── Program.cs                 # host, configuração e registro do servidor MCP (stdio)
├── Configuration/             # opções (SqlMcp:*)
├── Security/
│   ├── QueryValidator.cs      # análise do T-SQL com ScriptDom
│   └── TableAllowList.cs      # lista de tabelas liberadas
├── Database/                  # acesso ao SQL Server (Microsoft.Data.SqlClient)
└── Tools/SqlTools.cs          # ferramentas MCP
docker/init/                   # banco de exemplo e login de leitura
tests/SqlServerMcp.Tests/      # testes de validação, banco e ponta a ponta
```

## Stack

C# · .NET 10 · [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) · Microsoft.Data.SqlClient · ScriptDom · SQL Server 2022 · Docker · xUnit · GitHub Actions

## Limitações conhecidas

- A validação cobre os recursos de T-SQL mais usados em consultas. Recursos raros, como `CHANGETABLE` ou funções de metadados, dependem da última barreira: as permissões do login no banco.
- As views liberadas podem ler tabelas que não estão na lista. Libere só views cujo conteúdo possa ser exposto.
- Tipos especiais (`geography`, `hierarchyid`, `sql_variant` com UDT) aparecem como "tipo não suportado".
