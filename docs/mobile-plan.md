# Plano: BudgetTracker em Android e iOS

Versão 2, de 27/11/2026. Abrange os repositórios `BudgetTracker` (API) e `BudgetTrackerFront` (web).
Este é o roteiro que o assistente segue. Cada tarefa tem uma caixa para marcar quando concluída.

## 0. Regras de execução

1. Uma tarefa por vez, em uma branch própria (`feat/<fase>-<assunto>`), com um PR pequeno.
2. **TDD sempre:** teste falhando → código mínimo → refatoração. O PR mostra o teste que falhava.
3. Commit, push e PR por pequenas entregas. Desde 28/11/2026 o dono autorizou o assistente a
   mesclar quando o CI está verde e a análise indica que nada do que funciona quebra.
4. Mudança de estrutura do banco só por migração numerada em `db/migrations`.
5. Nada é refatorado sem um teste e2e ou de integração cobrindo o comportamento antes.
6. Refatorar apenas o código que a tarefa toca. Sem reescrita geral.
7. Versões de bibliotecas e regras das lojas são conferidas de novo no início da fase que as usa.
8. Cada fase termina em um **portão**: o que foi verificado, o que não foi, e a aprovação para seguir.

**Definição de pronto** (vale para toda tarefa)

- [ ] Testes novos escritos antes do código, e todos passando
- [ ] Cenários e2e afetados atualizados e passando (seção 7)
- [ ] `dotnet test` e/ou `npm run lint && npm test && npm run build` sem erros
- [ ] CI verde no PR
- [ ] Verificado rodando o app (navegador, emulador ou aparelho)
- [ ] Textos novos nos três idiomas (pt-BR, en, es)
- [ ] API compatível com a versão anterior do app
- [ ] Requisitos de segurança da seção 8 respeitados
- [ ] Nenhum segredo no repositório

## 1. Objetivo e escopo

**Objetivo:** publicar apps Android e iOS com as funções que a web tem hoje, mantendo um só front.

**Dentro:** autenticação, painel, transações, contatos, orçamentos, carteira, relatórios, exportação CSV,
exclusão de conta, biometria e lembretes de vencimento.

**Fora (por enquanto):** modo offline com sincronização, push enviado pelo servidor, widgets, tablet com
layout próprio, funções financeiras novas.

## 2. Ponto de partida

| Área | Hoje | O que falta |
|---|---|---|
| API | .NET 9 em camadas (`Core`, `Application`, `Infrastructure`, `WebApi`), Dapper, PostgreSQL | Testes pelo HTTP |
| Sessão | **Um** token de renovação por conta | Entrar no celular derruba a sessão da web, e vice-versa |
| Banco | `db/migrations` (`0001` a `0003`) e executor `BudgetTracker.Migrations`, usados por todos os testes de integração | Registrar `0001`–`0003` em produção |
| Serviços externos | Endereço do e-mail fixo no código; limites de requisição fixos | Ambos precisam ser configuráveis para os testes e2e |
| Testes | NUnit e Vitest no CI | Nenhum teste e2e |
| Tokens no front | `sessionStorage`, leitura síncrona (`lib/token-store.ts`) | Somem ao fechar o app; armazenamento seguro é assíncrono |
| Exportação | Download por `Blob` (`helper/csv.ts`) | Não funciona bem dentro de um app |
| Google | `@react-oauth/google` (botão web) | Login nativo |
| Layout | Tabelas largas com rolagem horizontal | Versão para telas pequenas |
| Conta | Não há como excluir | Exigido pelas lojas |
| Máquina de desenvolvimento | Windows, 10 GB de RAM | Pouca memória para Docker e emulador juntos |

**Dados de apoio de produção** (conferidos em 27/11/2026, iguais aos enums do código):

| Tabela | id:nome |
|---|---|
| `typetransaction` | 1:EXPENSE, 2:INCOME |
| `typecontact` | 1:PERSONAL, 2:BUSINESS |
| `recurrence` | 1:NONE, 2:DAILY, 3:BIWEEKLY, 4:MONTHLY, 5:OCCASIONALLY |
| `category` | 1:MORADIA, 2:TRANSPORTE, 3:ALIMENTACAO, 4:SAUDE, 5:EDUCACAO, 6:LAZER, 7:BENS_PESSOAIS, 8:INVESTIMENTO, 9:RENDA_VARIAVEL, 10:BENEFICIOS, 11:SALARIO, 12:CONFORTO, 13:OUTROS |

## 3. Decisões de arquitetura

| # | Decisão | Motivo | Alternativa descartada |
|---|---|---|---|
| A1 | **Capacitor** sobre o React atual | Um só código para web e celular | React Native: telas teriam de ser refeitas |
| A2 | **Portas e adaptadores** no front para tudo que depende do aparelho | Telas não sabem onde estão; testes usam adaptadores falsos | `if (isNative)` espalhado |
| A3 | Manter a arquitetura em camadas da API e reforçar a regra de dependência | Já existe e funciona | Trocar de arquitetura |
| A4 | Migrações SQL numeradas, executadas por DbUp antes da API, no mesmo container; falha impede a API nova de subir | Combina com Dapper; mesmo esquema em testes e produção; sem passo manual a cada deploy | EF Core só para migrar; passo manual |
| A5 | Uma sessão por aparelho, em tabela própria | Web e celular ao mesmo tempo; revogação individual | Token único por conta |
| A6 | API só evolui de forma aditiva; mudança que quebra exige versão mínima do app | App instalado não atualiza na hora | Publicar front e API juntos |
| A7 | E2E contra API e banco reais; só os serviços de terceiros são falsos | Pega erros de esquema, SQL e contrato | Simular a API no navegador |

Registrar cada decisão em `docs/adr/000N-titulo.md` quando for implementada.

**Regras de negócio confirmadas**

- No parcelamento, o valor digitado é o **de cada parcela** (100 em 3 vezes são três lançamentos de 100).
- Quem lança escolhe se a primeira parcela cai na fatura do mês atual ou do próximo (padrão: próximo).

## 4. Arquitetura alvo

### 4.1 API

```
src/
  BudgetTracker.Core            entidades, regras, interfaces (não depende de ninguém)
  BudgetTracker.Application     casos de uso (depende só de Core)
  BudgetTracker.Infrastructure  Dapper, e-mail, cotações, tokens (implementa interfaces de Core)
  BudgetTracker.WebApi          HTTP: controllers, contratos, middleware, composição
  BudgetTracker.Migrations      executor dos scripts de db/migrations
```

- **Regra de dependência:** as setas apontam para `Core`. Um teste NUnit lê as referências dos
  assemblies e falha se `Core` ou `Application` referenciar `Infrastructure` ou `WebApi`.
- **Controllers finos:** validam o contrato, obtêm a conta autenticada e chamam um caso de uso.
- **Funções novas** nascem como uma classe por caso de uso:

| Caso de uso | Depende de |
|---|---|
| `StartSession`, `RotateSession`, `EndSession` | `ISessionRepository`, `ITokenIssuer`, `TimeProvider` |
| `RequestAccountDeletion`, `ConfirmAccountDeletion` | `IAccountEraser`, `IResetPasswordRepository`, `IEmailService` |
| `SignInWithProvider` | `IExternalIdentityValidator` (um por provedor) |

### 4.2 Front

```
src/
  domain/      tipos e regras puras (sem React, sem fetch)
  data/        chamadas à API e mapeamento de respostas
  platform/
    ports/     TokenStore, Preferences, FileExporter, ExternalAuth, Biometrics, Reminders, Connectivity
    web/       implementação para navegador
    native/    implementação com plugins do Capacitor
    index.ts   escolhe a implementação uma única vez
  features/    uma pasta por assunto: telas, componentes e hooks
  ui/          componentes visuais genéricos
e2e/           Playwright
.maestro/      fluxos no aparelho
```

- **Regra de dependência:** `domain` não importa nada do projeto; `features` não importa plugins do
  Capacitor, só `platform/ports`. Garantir com `no-restricted-imports` no ESLint.
- **Estado do servidor** fica no TanStack Query; estado de tela, no componente.
- **Erros:** a camada `data` converte a resposta em erro tipado com o código da API.
- Migração **gradual:** `helper/`, `services/` e `hooks/` mudam quando uma tarefa os toca.

```ts
export interface TokenStore {
  load(): Promise<void>;          // chamado antes de renderizar o app
  get(): Session | null;          // síncrono, lê a cópia em memória
  save(session: Session): Promise<void>;
  clear(): Promise<void>;
}
```

## 5. SOLID e código limpo, na prática

| Princípio | Como se aplica aqui | Como conferir |
|---|---|---|
| **S** | Um caso de uso por classe; hooks sem regra de negócio | Revisão: a classe tem um motivo para mudar |
| **O** | Novo provedor de login é uma classe nova | Adicionar a Apple não edita o validador do Google |
| **L** | Adaptadores web e nativo são intercambiáveis | Mesma suíte de contrato para os dois |
| **I** | Quem só lê não depende de quem grava | Interfaces separadas ao tocar repositórios grandes |
| **D** | Casos de uso e telas dependem de interfaces | Teste de arquitetura e regra do ESLint |

**Convenções**

- Nomes dizem a intenção; código e commits em inglês, textos de tela via i18n.
- Funções curtas, retorno antecipado, sem `try/catch` que só relança.
- Sem duplicação: o mapeamento de transação repetido em várias consultas vira uma função.
- Erros da API com **código estável** (`budget_already_exists`); o front traduz pelo código.
  A mensagem atual é mantida enquanto houver front antigo.
- Comentário explica o porquê, não o quê.
- Sem abstração sem segundo uso real, exceto nas portas de plataforma.

## 6. Estratégia de testes (TDD)

**Ciclo:** vermelho (o teste descreve o comportamento e falha pelo motivo certo) → verde (mínimo) →
refatorar. Correção de bug começa por um teste que o reproduz.

| Camada | Ferramenta | O que cobre | Quando roda |
|---|---|---|---|
| Domínio e casos de uso | NUnit, Vitest | Regras, sem banco nem rede | Todo PR |
| Repositórios | NUnit + PostgreSQL com `db/migrations` | SQL, restrições, isolamento entre contas | Todo PR |
| Contrato HTTP | NUnit + `WebApplicationFactory` | Rotas, autenticação, códigos de erro, formato das respostas | Todo PR |
| Contrato de adaptadores | Vitest | Web e nativo (plugins simulados) | Todo PR |
| Componentes | Testing Library | Comportamento visível | Todo PR |
| E2E web | Playwright, tela de computador e de celular | Cenários da seção 7 | Todo PR |
| E2E no aparelho | Maestro | Cenários marcados "app" | Antes de cada versão e à noite |

- **Cobertura:** 90% em domínio e casos de uso novos. Medir a atual na fase 0 e não deixar cair.
- **Sem teste instável:** nada de espera por tempo fixo; relógio e cotações controlados. Teste que falha
  de vez em quando é corrigido na hora, não repetido até passar.
- **Dados:** cada teste cria a própria conta; nenhum depende da ordem de execução.
- **Seletores:** por papel e rótulo acessível; `data-testid` só quando não houver outro.

### 6.1 Ambiente dos testes e2e

`docker compose` na raiz da API sobe: PostgreSQL com as migrações, a API e um servidor falso que
responde por e-mail (guarda as mensagens para o teste ler o código), cotações e CDI.

- O endereço do serviço de e-mail passa a ser configurável, com o atual como padrão.
- Os limites de requisição passam a ser configuráveis, com os atuais como padrão.
- Login com Google e Apple não passa pelo e2e (depende do provedor); é coberto por testes de
  integração com o validador substituído e por um roteiro manual.
- Nenhum atalho de teste existe em produção: nada de chave que desligue autenticação.

### 6.2 Quando cada bateria roda

| Bateria | O que é | Conteúdo | Quando | Se falhar |
|---|---|---|---|---|
| **Fumaça** | O sistema está de pé? | API responde, banco acessível, login, painel carrega | Após cada deploy, em homologação e produção | Voltar o deploy |
| **Sanidade** | A mudança faz o que prometeu sem quebrar o vizinho? | Cenários da área alterada | Cada PR e cada correção urgente | Não faz merge |
| **Regressão** | Nada que funcionava parou? | Todos os testes e todos os cenários | Todo PR (web); antes de cada versão (app) | Não publica |
| **Aceite** | Atende o que foi pedido? | Roteiro do portão da fase, feito pelo dono | Fim de cada fase | Fase não fecha |

Em produção, a fumaça usa uma conta própria de teste e **só lê dados**.

### 6.3 Testes além do funcional

| Tipo | O que cobre | Como | Tarefa |
|---|---|---|---|
| Migração | Script roda sobre dados reais sem perder nada | Cópia anonimizada ou volume sintético; contagens antes e depois | 0.4 |
| Compatibilidade de API | App antigo continua funcionando com a API nova | Testes de contrato da versão publicada rodam contra a nova | 1.4 |
| Atualização do app | Instalar por cima mantém sessão e preferências | Maestro: versão anterior → nova | 4.9 |
| Aparelhos | Telas e versões de Android e iOS diferentes | Matriz: o menor e o maior suportados, um aparelho físico | 4.9 |
| Interrupções | Ligação, segundo plano, girar a tela, rede lenta ou caindo no meio de um envio | Maestro e roteiro manual; envio repetido não duplica lançamento | 4.7 |
| Desempenho | Metas da seção 9 | Medição no aparelho com uma conta de 5.000 transações | 4.9 |
| Carga | API aguenta o uso esperado | Ferramenta de carga em homologação, nunca em produção | 7.1 |
| Segurança | Seção 8; uma conta não alcança dados de outra | Testes de isolamento, análise de dependências e de segredos no CI | 0.5 e fase 1 |
| Acessibilidade | Leitor de tela, contraste, fonte ampliada | Verificação automática e roteiro no aparelho | 3.6 |
| Idiomas | Nada sem tradução nem cortado | Paridade das chaves e capturas nos três idiomas | 3.6 |
| Exploratório | O que ninguém previu | Sessões livres em aparelho real; cada achado vira teste | Fim das fases 3 a 6 |
| Beta | Uso de verdade | Testadores das lojas por pelo menos 14 dias | 7.4 |

### 6.4 Defeitos

- Todo defeito vira primeiro um teste que o reproduz.
- Não se publica com defeito que perde ou mostra dado errado, impede o login ou trava o app.
- Os demais são registrados, com decisão do dono sobre publicar assim.
- Depois de publicado, falhas são acompanhadas pelo monitoramento (7.6).

**Limite:** testes reduzem defeitos, não provam que não existem. Por isso há publicação gradual,
monitoramento e volta atrás.

## 7. Cenários e2e

"web" roda no Playwright; "app" roda no Maestro. Cada cenário nasce na tarefa indicada.

| Id | Dado → quando → então | Onde | Tarefa |
|---|---|---|---|
| E01 | Visitante se cadastra → digita o código recebido → entra no painel | web, app | 0.9 |
| E02 | Senha errada → mensagem clara; após o limite → conta bloqueada | web | 0.9 |
| E03 | Esqueceu a senha → código → nova senha → entra; a antiga não vale | web | 0.9 |
| E04 | Sai da conta A e entra na B → nenhum dado de A aparece | web, app | 0.9 |
| E05 | Cria contato → edita endereço → reabre e vê os dados → exclui com confirmação | web, app | 0.9 |
| E06 | Cria transação → aparece na lista e no painel → edita → marca paga → exclui | web, app | 0.9 |
| E07 | Valor 100 em 3 parcelas no dia 31, começando neste mês ou no próximo → três lançamentos de 100, um por mês, em datas válidas | web | 0.9 |
| E08 | Aplica cada filtro → lista coerente; sem filtro, soma da lista igual ao total | web | 0.9 |
| E09 | Cria orçamento de outro mês → aparece; duplicado é recusado; gasto acima gera alerta | web | 0.9 |
| E10 | Compra ação duas vezes e aplica duas vezes no mesmo CDB → posições corretas; sem cotação não vira -100% | web | 0.9 |
| E11 | Clica numa categoria do relatório → vê as transações dela | web | 0.9 |
| E12 | Exporta CSV → arquivo com as linhas filtradas | web, app | 0.9 / 4.5 |
| E13 | Troca idioma, tema e esconde valores → mantém após reabrir | web, app | 0.9 |
| E14 | Token de acesso vence → renova sem sair; renovação inválida → volta ao login | web, app | 1.1 |
| E15 | Entra na web e no celular → os dois seguem conectados; sair de um não afeta o outro | web | 1.1 |
| E16 | Exclui a conta com o código → não entra mais; outra conta intacta | web, app | 2.4 |
| E17 | Versão abaixo da mínima → pede atualização | app | 2.5 |
| E18 | Em 360×640 nenhuma tela tem rolagem horizontal | web | 3.1 |
| E19 | Sem internet → aviso; com internet de volta → dados carregam | app | 4.7 |
| E20 | Toca no link do e-mail → abre o app na verificação | app | 4.6 |
| E21 | Fecha e reabre o app → continua conectado | app | 4.2 |
| E22 | Biometria ligada → pede ao reabrir; falha → senha | app | 5.1 |
| E23 | Parcela a vencer → lembrete agendado; paga → lembrete removido | app | 5.2 |

## 8. Segurança

| Requisito | Como verificar |
|---|---|
| Tokens só no Keychain/Keystore, nunca em armazenamento comum | Teste do adaptador e inspeção no aparelho |
| Nenhum segredo dentro do app (o pacote pode ser aberto por qualquer um) | Busca no pacote gerado no CI |
| Só HTTPS; sem tráfego em texto puro | Configuração nativa e teste |
| Links que abrem o app são validados antes de qualquer ação | Testes com links malformados |
| Toda consulta filtrada pela conta | Teste de isolamento em cada rota nova |
| Logs e relatórios de falha sem token, e-mail, documento ou valores | Teste do filtro de log |
| Conteúdo oculto na troca de aplicativos quando valores estão escondidos | E22 e roteiro manual |
| Backup do Android não copia tokens | Configuração do manifesto |
| Dependências sem falha conhecida grave | `npm audit` e `dotnet list package --vulnerable` no CI |
| Chaves de assinatura fora do repositório | Revisão do CI |

## 9. Requisitos não funcionais

Metas iniciais, a confirmar com medição na fase 4.

| Item | Meta |
|---|---|
| Abertura do app até o painel, aparelho intermediário em 4G | até 3 s, sem contar a API iniciando |
| Servidor lento ou parado | indicador em até 0,3 s; mensagem e "tentar de novo" após 20 s |
| Sessões sem travamento | 99,5% ou mais |
| Toque | alvos de pelo menos 44 px |
| Acessibilidade | contraste AA, rótulos para leitor de tela, fonte do sistema ampliada sem cortar |
| Idiomas | pt-BR, en, es em todas as telas |
| Datas e moeda | horário de Brasília para o mês; valores em R$ |

## 10. Ambientes, publicação e volta atrás

| Ambiente | Uso |
|---|---|
| Local | Desenvolvimento |
| E2E | Efêmero, no `docker compose` e no CI |
| Homologação | API e banco separados, sem dados reais; testadores e revisores das lojas |
| Produção | Usuários |

- **Banco:** backup antes de cada migração; migração só aditiva enquanto houver versão antiga em uso.
- **API:** voltar para o deploy anterior precisa continuar funcionando com o banco novo.
- **App:** publicação gradual; como não dá para "desinstalar" uma versão, a correção é uma versão nova
  e, se necessário, a versão mínima sobe.

## 11. Fases

Tamanho: P (um PR), M (alguns PRs), G (muitos PRs).

### Fase 0 — Fundação e rede de segurança (G)

- [x] **0.1** Estrutura do banco versionada (`0001`, `0002`) com testes. *Feito no PR #34.*
- [x] **0.2** `0003_reference_data.sql` com os dados da seção 2, sem duplicar o que já existe.
  *Teste:* rodar duas vezes; ids e nomes iguais aos enums.
- [x] **0.3** Todos os testes de integração usam as migrações; remover o esquema escrito no teste.
  *Aceite:* nenhum `CREATE TABLE` em `Test/`.
- [x] **0.4** Executor de migrações (DbUp), com registro do que já rodou e marcação de `0001` e `0002`
  como aplicadas em produção. *Teste:* banco novo e banco existente chegam à mesma estrutura.
- [x] **0.5** Testes de arquitetura (API) e regra de importação (front).
  *Teste:* uma referência proibida proposital faz falhar.
- [x] **0.6** Cobertura no CI, com a linha de base registrada. API: 68,5% das linhas antes dos testes de contrato,
  82,0% depois; o CI falha abaixo de 81%. Front: medir depois da atualização do Vitest (PR de dependências).
- [x] **0.7** Testes de contrato HTTP das rotas atuais (autenticação e uma rota por controller).
- [x] **0.8** Ambiente e2e (seção 6.1) e Playwright no CI. *Teste:* um cenário de fumaça passa no CI.
- [x] **0.9** Cenários E01 a E13 da web como ela é hoje, antes de qualquer refatoração. Marcar os de
  fumaça e agrupar por área para a sanidade.
- [x] **0.11** Bateria de fumaça pós-deploy e verificação de segredos no CI. *Teste:* um deploy quebrado de
  propósito em homologação (ou no ambiente e2e) é detectado.
- [ ] **0.10** Pendências de segurança já levantadas, antes de abrir o app ao público. Inclui as versões
  principais que corrigem falhas conhecidas no front: `react-router` 7 e `i18next` 26+, uma por PR
  (`zod` 4, `vite` 6 e `vitest` 4 já feitos).

**Portão:** E01–E13 verdes no CI; banco novo igual ao de produção.

### Fase 1 — API pronta para celular (G)

- [x] **1.1 Sessões por aparelho.** Tabela `Session` (conta, hash do token, aparelho, criação, expiração,
  revogação, substituta); o token de acesso leva o id da sessão.
  *Testes primeiro:* duas sessões convivem; sair de uma não derruba a outra; reuso de token antigo
  revoga só aquela cadeia; redefinir senha revoga todas; sessão emitida antes da mudança renova uma vez.
  *Aceite:* contrato de `/Auth/RefreshToken` inalterado; E14 e E15.
- [x] **1.2 Exclusão de conta**, confirmada por código enviado por e-mail (vale para contas Google).
  *Testes:* nada sobra da conta; a outra fica intacta; falha no meio não apaga nada; código errado ou
  vencido é recusado; pedidos repetidos são limitados.
- [x] **1.3** Origens do app no CORS, por configuração. *Teste de contrato:* origem do app aceita,
  desconhecida recusada.
- [x] **1.4** `GET /api/AppConfig` com a versão mínima. *Teste de contrato.*
- [ ] **1.5** Códigos de erro estáveis. *Teste:* cada erro de negócio tem código documentado.
- [x] **1.6** Limites de tamanho dos campos iguais aos do banco (CEP 20, telefone 30, nome 100 etc.).
  *Teste:* excesso devolve 400 com mensagem clara, não 500.
- [x] **1.7** Limites de requisição por conta além de por IP (operadoras compartilham IP).
  *Teste:* duas contas no mesmo IP não se bloqueiam.

**Portão:** web atual funciona sem alteração contra a API nova (E01–E15).

### Fase 2 — Front preparado para plataformas (M)

- [x] **2.1** Porta `TokenStore` com adaptador web; `load()` antes de renderizar.
  *Teste de contrato primeiro.* Atenção a `lib/session.ts`, `scoped-storage.ts` e `ProtectedRoute.tsx`.
- [ ] **2.2** Portas `Preferences` e `FileExporter`. *Teste de contrato; E12 e E13.*
- [x] **2.3** Porta `ExternalAuth`. *Teste:* a tela de login funciona com um adaptador falso.
- [x] **2.4** Tela de excluir conta e página pública de pedido de exclusão. *E16.*
- [x] **2.5** Aviso de atualização a partir de `AppConfig`. *Teste de componente; E17 na fase 4.*

**Portão:** nenhuma mudança visível na web, além da exclusão de conta.

### Fase 3 — Layout para celular (M)

- [x] **3.1** E18 em 360×640 e 390×844, falhando antes das mudanças.
- [x] **3.2** Transações, ativos e orçamentos em cartões nas telas estreitas.
  *Teste:* todas as ações da tabela existem no cartão.
- [x] **3.3** Navegação inferior, áreas seguras e alvos de 44 px. *Teste:* medir os alvos no Playwright.
- [x] **3.4** Teclado numérico, campo visível com teclado aberto, seletor de data. Quando houver parcelas,
  o campo passa a se chamar "Valor da parcela" e mostra o total. *Teste de componente.*
- [x] **3.5** Fontes empacotadas. *E2E:* página carrega as fontes com a rede externa bloqueada.
- [x] **3.6** Verificação de acessibilidade automática nas telas principais.

**Portão:** E01–E18 verdes; usável só com o polegar, nos temas claro e escuro.

### Fase 4 — Android (G)

- [x] **4.0** Experimento curto: Capacitor abrindo o app atual no aparelho e Maestro tocando dentro dele.
  Se o Maestro não for confiável com a tela web, escolher outra ferramenta antes de seguir.
- [x] **4.1** Projeto Capacitor na versão estável, requisitos conferidos. *Aceite:* build no CI.
- [x] **4.2** `TokenStore` no Keystore. *Mesma suíte de contrato; E21.*
- [x] **4.3** Botão voltar, barra de status, abertura e ícone. *Maestro:* voltar nunca fecha um formulário
  sem avisar.
- [x] **4.4** Login nativo com Google e client IDs na API. *Teste de integração do validador e roteiro manual.*
- [x] **4.5** CSV pelo compartilhamento do sistema. *Contrato do `FileExporter`; E12.*
- [x] **4.6** App Links. *Teste de links válidos e inválidos; E20.*
- [x] **4.7** Sem conexão e servidor lento. *E19.*
- [x] **4.8** Pacote assinado gerado no CI.
- [x] **4.9** Cenários "app" no emulador do CI e em um aparelho real.

**Portão:** cenários "app" verdes e alguns dias de uso em aparelho real sem erro bloqueante.

### Fase 5 — Recursos nativos (M)

- [x] **5.1** Biometria opcional, com saída por senha. *Contrato de `Biometrics`; E22.*
- [x] **5.2** Lembretes locais, permissão pedida no momento do uso. *Testes de domínio para as datas; E23.*
- [x] **5.3** Ocultar conteúdo na troca de aplicativos. *Roteiro manual no aparelho.*

**Portão:** negar qualquer permissão não impede o uso do app.

### Fase 6 — iOS (M)

- [ ] **6.1** Definir onde compilar (Mac próprio ou nuvem). *Aceite:* build iOS no CI.
- [ ] **6.2** Opção de login exigida pela diretriz 4.8 ("Entrar com a Apple" é o caminho mais seguro).
  *Testes:* validador, e-mail oculto, conta já existente com o mesmo e-mail.
- [ ] **6.3** Keychain, áreas seguras, gestos, permissões e textos de privacidade. *Mesmos contratos.*
- [ ] **6.4** Cenários "app" no simulador e TestFlight.

**Portão:** cenários "app" verdes no iOS.

### Fase 7 — Publicação (M)

- [ ] **7.1** Ambiente de homologação e conta de demonstração sem dados reais.
- [ ] **7.2** Política de privacidade e página de exclusão publicadas.
- [ ] **7.3** Formulários de privacidade das lojas, conferidos contra o que o app realmente coleta.
- [ ] **7.4** Teste fechado no Google Play, se a conta for pessoal.
- [ ] **7.5** Ficha das lojas nos três idiomas.
- [ ] **7.6** Monitoramento de falhas sem dados pessoais ou financeiros.
- [x] **7.7** Lista de verificação de versão: todos os testes, roteiro manual, backup, volta atrás.

**Portão:** aprovado nas duas lojas, com publicação gradual.

## 11.1 Situação em 29/11/2026

**MVP Android: pronto no código.** O CI do front roda o APK num emulador Android 15 com 15 cenários:
entrar, barra de status, sessão após reabrir, botão voltar, CSV, lembretes, sem conexão, transações,
listas com teclado aberto, contatos, preferências e tela protegida, troca de conta, exclusão de conta,
link do e-mail e pedido de atualização. O workflow `Android release` gera o pacote assinado quando a
chave for cadastrada (`docs/android-release.md` no front).

O emulador achou falhas que os testes simulados não pegavam: listas que fechavam no primeiro toque
com o teclado aberto, barra de status ilegível no tema escuro, lembretes abrindo as configurações do
sistema e falso aviso de falta de conexão. Todas corrigidas.

**Pronto no código, esperando o dono**
- 4.4: login nativo com Google; falta o client ID Android e a variável `MOBILE_GOOGLE_CLIENT_ID`.
- 4.6: o app abre o link do e-mail; para o Android abrir direto, publicar `assetlinks.json`.
- 4.8: pacote assinado; falta a chave. Antes, definir nome e identificador (são permanentes).
- 7.2: rascunho de política de privacidade com o dono, não publicado.
- 7.3 e 7.5: rascunhos em `docs/store-listing.md` no front.

**Não verificado:** aparelho físico. Biometria, notificação aparecendo na hora, login com Google e
desempenho só com um aparelho (`docs/release-checklist.md`).

**Limitações conhecidas**
- Uma configuração mudada nos últimos segundos antes de o sistema encerrar o app pode se perder (a
  WebView grava no disco com atraso): tema, valores escondidos, bloqueio. A sessão não: fica no
  Keystore. Resolve com a porta `Preferences` (2.2).
- Uma vez no CI, salvar uma transação levou 12 a 14 s (o normal são milissegundos). Não reproduzido
  em 24 repetições; causa desconhecida.

**Fora do MVP**
- 1.5 códigos de erro estáveis (o front traduz pela mensagem).
- 2.2 `Preferences`; 7.1 homologação; 7.4 testadores; 7.6 monitoramento de falhas.
- Fase 6 (iOS): precisa de Mac ou build na nuvem e conta da Apple.

**Atenção:** em 29/11 a produção não tinha o que foi mesclado desde a exclusão de conta, e o workflow
`Smoke production` está vermelho. Conferir o deploy no Render.

## 12. Riscos

| Risco | Efeito | Como reduzir |
|---|---|---|
| Produção diferente do repositório | Telas quebram após o deploy | Fase 0 antes de tudo |
| Mudança de sessão derrubar usuários | Todos precisam entrar de novo | Teste de compatibilidade em 1.1 |
| App antigo contra API nova | Erros em aparelhos desatualizados | A6 e versão mínima |
| Maestro limitado com tela web | E2E no aparelho frágil | Experimento 4.0 |
| 10 GB de RAM para Docker e emulador | Desenvolvimento travando | Testar em aparelho físico; emulador no CI |
| Rejeição por "site embrulhado" | Atraso no iOS | Fases 3 e 5 bem feitas |
| Plugin abandonado | Retrabalho | Portas isolam a troca |
| Exclusão de conta apagar demais | Perda de dados | Testes de isolamento e backup |

## 13. O que só o dono do projeto pode fazer

- Aplicar as migrações em produção e fazer os backups.
- Criar o ambiente de homologação (há custo de hospedagem).
- Criar e pagar as contas da Apple e do Google Play.
- Criar os client IDs de Android e iOS e configurar o login da Apple.
- Guardar as chaves de assinatura.
- Escrever ou aprovar a política de privacidade.
- Recrutar testadores e providenciar aparelhos reais.

## 14. Decisões em aberto

| Pergunta | Necessária antes de |
|---|---|
| Nome do app e identificador (ex.: `com.seudominio.budgettracker`) | 4.1 |
| Versões mínimas de Android e iOS | 4.1 |
| A recorrência "Mensal" deve gerar os lançamentos seguintes? | 5.2 |
| Mac próprio ou build na nuvem? | 6.1 |
| Conta de desenvolvedor pessoal ou de empresa? | 7.4 |

## 15. Requisitos externos consultados em 27/11/2026

Conferir novamente na fase correspondente.

- Capacitor: a versão 8 exige Node 22 ou mais novo; a 9 aparecia em pré-lançamento.
  [Política de suporte](https://capacitorjs.com/docs/main/reference/support-policy)
- Google Play: novos apps e atualizações precisam mirar o Android 16 (API 36) desde 31/08/2026.
  [Target API](https://developer.android.com/google/play/requirements/target-sdk)
- Google Play: exclusão de conta dentro do app **e** por um link na web.
  [Requisito](https://support.google.com/googleplay/android-developer/answer/13327111)
- Google Play: contas pessoais novas precisam de teste fechado (fontes de terceiros indicam 12
  testadores por 14 dias; confirmar no Play Console).
- Apple: envios compilados com Xcode 26 ou mais novo.
  [Requisitos](https://developer.apple.com/news/upcoming-requirements/)
- Apple: exclusão de conta dentro do app (5.1.1) e opção de login equivalente (4.8). O texto atual da
  4.8 e da 4.2 não foi lido; conferir nas
  [diretrizes](https://developer.apple.com/app-store/review/guidelines/).
