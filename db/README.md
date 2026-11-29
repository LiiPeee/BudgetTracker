# Banco de dados

Scripts em `migrations/`, aplicados em ordem pelo executor `src/BudgetTracker.Migrations`, que registra
cada script na tabela `schemaversions` para nunca rodar o mesmo duas vezes.

| Script | O que é |
|---|---|
| `0001_baseline.sql` | Estrutura que produção já tinha em 27/11/2026 |
| `0002_fix_constraints.sql` | Correções de regras |
| `0003_reference_data.sql` | Registros de apoio (tipos, recorrências, categorias) |

## Uso

A conexão vem de `ConnectionStrings__BudgetTracker`, a mesma variável da API. Não cole a senha em
arquivos do repositório; defina a variável só no terminal.

```powershell
$env:ConnectionStrings__BudgetTracker = "<connection string>"
```

```powershell
dotnet run --project src/BudgetTracker.Migrations -- --list
```

```powershell
dotnet run --project src/BudgetTracker.Migrations
```

- `--list` só mostra o que está pendente.
- Sem argumentos, aplica os pendentes.
- Um banco que já tem tabelas, mas nenhum histórico, é recusado: a base recriaria tabelas existentes.
- A conexão é lida como na API: `appsettings.json`, `appsettings.{ambiente}.json` e variáveis de ambiente.

## No deploy

O container roda as migrações antes de iniciar a API. Se uma falhar, ou for recusada, o container
não sobe e o deploy anterior continua no ar. Numa emergência, `SKIP_MIGRATIONS=true` pula essa etapa.

## Produção: uma vez só

Produção recebeu `0001` a `0003` à mão. Antes do primeiro uso, registre-os sem rodar:

```powershell
dotnet run --project src/BudgetTracker.Migrations -- --mark-applied 0003
```

Depois disso, `--list` deve responder `No pending migrations.`

**Pelo deploy, sem terminal:** crie no Render a variável `MIGRATIONS_BASELINE` com o valor `0003`. No
primeiro deploy, `0001` a `0003` são registrados sem rodar e só os scripts novos executam. Antes de
registrar, o executor confere que todas as tabelas da base existem. Com o histórico criado, a
variável não faz mais nada e pode ser removida.

## Regras

- Toda mudança de estrutura entra como um novo script numerado; scripts já aplicados nunca são editados.
- Faça backup antes de aplicar em produção.
- Enquanto houver versão antiga da API ou do app em uso, só mudanças que não quebram o que existe
  (acrescentar coluna, não renomear nem remover).
- Todos os testes de integração montam o banco com este executor.
