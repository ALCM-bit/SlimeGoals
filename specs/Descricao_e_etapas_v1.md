# Descrição e etapas nas metas (v1)

> Desenho para aprovação do autor, 08/12/2026. O modelo visual (desktop, celular, cadastro e o estado "todas as etapas feitas") ficou num quadro do Claude, fora do repositório. Caminho escolhido: 1, as etapas viajam dentro da meta e cada marca é um registro próprio (§3).
>
> Decisões do autor nesta conversa: etapas que se marcam (variante B do modelo, em vez de só texto livre); as marcas voltam a zero quando o período da meta vira; as etapas não mexem no progresso, e o "Concluir" ganha destaque quando todas estão feitas. O resto está marcado como *Decisão minha*.

## 1. Para que serve

O autor quer poder escrever, em cada meta, "etapas ou uma descrição para a execução da meta". Exemplo: a meta semanal "Aula de inglês" tem a descrição "Aula às 19h pelo Meet." e três etapas para fazer antes de entrar: revisar o vocabulário, fazer os exercícios, anotar as dúvidas.

Hoje o cartão da meta só mostra título, tags e progresso, e não há lugar para esse texto. Por isso, **tocar no cartão da meta em Hoje abre uma janela de detalhes**, com a descrição, as etapas para marcar e as informações da meta.

## 2. Objetivos, o que fica de fora e o que seria um fracasso

**Objetivos**
- Cada meta pode ter uma **descrição** (texto livre) e uma **lista de etapas**, as duas opcionais, preenchidas na página da meta.
- Tocar num cartão de Hoje abre os **detalhes da meta**: no desktop, uma janela sobre a tela; no celular, uma folha que sobe de baixo.
- Nos detalhes, a pessoa **marca e desmarca as etapas**. As marcas valem para o período atual da meta (o dia nas diárias, a semana nas semanais) e **voltam a zero** quando o período vira.
- O cartão mostra que a meta tem etapas ("1 de 3 etapas") ou só descrição.
- Descrição, etapas e marcas **sincronizam** entre os aparelhos.

**Fica de fora nesta versão**
- Abrir os detalhes a partir da página Metas (só de Hoje).
- Etapas nos Relatórios, nas notificações, na janelinha do cronômetro do Linux e na tela de bloqueio. As marcas de cada período ficam guardadas, então os Relatórios podem usá-las depois sem perder histórico.
- Etapas que contam para o progresso, concluem a meta sozinhas ou viram uma medida própria (decisão do autor: as etapas são independentes).
- Etapas que ficam marcadas entre períodos (decisão do autor: voltam a zero).
- Formatação na descrição (negrito, links, listas automáticas): é texto puro, com quebras de linha.
- Arrastar as etapas para reordenar, e arrastar a folha do celular para fechar.

**Seria um fracasso se**
- marcar uma etapa num aparelho apagasse uma edição da meta feita em outro, ou o contrário;
- um aparelho com versão antiga, ou uma edição feita antes de atualizar, apagasse a descrição ou as etapas de uma meta;
- a mesma etapa aparecesse marcada num aparelho e desmarcada no outro depois de sincronizar;
- uma marca de ontem (ou da semana passada) aparecesse no período novo;
- tocar num botão do cartão (+, ▶, ✓, "⋯", "+5" das tags) abrisse os detalhes em vez de fazer o que já faz;
- a janela ou a folha ficassem cortadas ou apertadas a 320 px, ou com muitas etapas e uma descrição longa.

## 3. Caminhos considerados

- **1 (escolhido): etapas dentro da meta, marcas em registro próprio.** A descrição e a lista de etapas, cada etapa com um id, fazem parte do conteúdo da meta. Cada marca é um registro pequeno, ligado à meta, à etapa e ao período.
  - Marcar uma etapa não altera a meta, então não disputa com uma edição da meta feita em outro aparelho.
  - As marcas de cada período ficam guardadas: há histórico.
  - Custo: formato 5 da sincronização, uma tabela nova, um tipo novo de registro e o id derivado da marca (§4.3).
  - Consequência aceita: duas edições da lista de etapas, feitas em dois aparelhos antes de sincronizar, seguem a regra da meta inteira, e a perdedora some. É o que já acontece com qualquer campo da meta.
- **2: etapas e marcas, cada uma em registro próprio**, como as tags e as ligações. Edições concorrentes de etapas diferentes não se perderiam. Recusado: mais tabelas e regras (ordem, etapa órfã, exclusão contra edição) para um caso raro.
- **3: tudo dentro da meta, marcas incluídas.** Recusado: cada marca mudaria a meta inteira, então marcar no celular podia apagar uma edição feita no desktop, e não sobraria histórico.

## 4. Como funciona

### 4.1 Dados no Core

**Meta** (`Domain/Goal.cs`) ganha:
- `Description` (`string?`): nulo quando não há descrição;
- `Steps` (`IReadOnlyList<GoalStep>`), vazia por padrão, na ordem em que a pessoa deixou.

**Etapa** (`Domain/GoalStep.cs`): `record GoalStep(Guid Id, string Text)`. O id é criado quando a etapa é adicionada e não muda ao editar o texto nem ao mudar a posição.

`GoalDraft` ganha `Description` e `Steps`, com padrão no fim da lista de parâmetros, como `Measure`, `Unit` e `Tags`. *Decisão minha:* `Steps` nulo no rascunho mantém as etapas atuais, como `Tags` nulo já faz.

**Marca** (`Domain/StepCheck.cs`): `Id`, `GoalId`, `StepId`, `PeriodStart` (`DateOnly`), `Checked` (`bool`), `UpdatedAt`.
- `PeriodStart` é o início do período de avaliação da meta na data em que a pessoa marcou: `GoalPeriod.EvaluationPeriod(goal, hoje).Start`. Nas diárias, é o próprio dia; nas semanais, a segunda-feira, ou a `StartDate` da meta se ela começou no meio da semana.
- **Nada é apagado de verdade.** Desmarcar grava `Checked = false` no mesmo registro, como `RemovedAt` nas ligações das tags. Assim, "marcar e desmarcar" em dois aparelhos se resolve pela regra de conflito (§4.3), sem exclusão no servidor.

### 4.2 Validação (`GoalValidator`)

- **Descrição:** até **2000** caracteres. Quebras de linha `\r\n` viram `\n`. Só espaços e quebras conta como vazia e grava nulo. *Decisão minha.* Erro: "A descrição deve ter até 2000 caracteres."
- **Etapas:** até **20** por meta, cada uma com **1 a 120** caracteres depois de `Trim()`, numa linha só. *Decisão minha.* Erros, no campo da etapa: "A etapa não pode ficar vazia." e "A etapa deve ter até 120 caracteres."; no quadro: "Até 20 etapas por meta."
- Etapas repetidas são permitidas: são ids diferentes.

### 4.3 Sincronização

1. **Formato 5.** `SyncCodec.FormatVersion` passa a 5, e `SyncRecordKind` ganha `StepCheck`.
   - O conteúdo da meta ganha `description` (texto ou nulo) e `steps` (lista de `{ "id", "text" }`, na ordem).
   - Conteúdo da marca: `goalId`, `stepId`, `periodStart` (`yyyy-MM-dd`), `checked`, `updatedAt`.
   - O app lê os formatos 1 a 5. O conteúdo do registro, da tag e da ligação não muda.
2. **Id derivado da marca**, como nas tags (`Tags_v1.md` §4.1.5): UUID versão 5 com SHA-256 sobre `"slimegoals:step-check:" + goalId + ":" + stepId + ":" + periodStart`, com os ids no formato "D", minúsculos, e a data em `yyyy-MM-dd`. Assim, dois aparelhos que marcam a mesma etapa no mesmo período chegam ao mesmo registro, e não a duas marcas. Ao aplicar, uma marca cujo id não bate com o calculado a partir do conteúdo é recusada como inválida.
3. **Conflito na marca:** vence o `updated_at` mais novo; no empate, o maior id de aparelho do envelope, como nas metas e nas tags. `updated_at` de uma marca nova é a hora atual; de uma marca que já existe, o maior entre a hora atual e o `updated_at` dela + 1 ms.
4. **Conflito na meta:** não muda, a meta inteira, agora com descrição e etapas.
5. **Aparelho antigo** (≤ 0.18.x) que recebe um registro do formato 5 pausa a sincronização com o aviso "atualize o app", sem perder nada. Nada a fazer nele.
6. **Meta de formato 1 a 4 que chega a um aparelho atualizado não apaga a descrição nem as etapas.** Um aparelho antigo pode ter enviado uma edição antes de ver o formato 5 (o motor recebe antes de enviar, mas o envio dele pode ter chegado ao servidor primeiro). Se essa meta vencer o conflito, o aparelho atualizado aplica os campos dela e **mantém a descrição e as etapas que já tinha**. *Decisão minha.* Na leitura, o formato ≤ 4 devolve "descrição e etapas desconhecidas", e não "vazias". Uma meta que o aparelho ainda não tinha chega sem descrição e sem etapas.
   - Para o servidor não ficar com a cópia sem etapas, o aparelho que manteve a descrição ou as etapas põe a meta juntada na fila, com `updated_at` = o da meta recebida + 1 ms. *Decisão minha.* É uma segunda exceção à regra de que `SyncApply` não grava na fila (a primeira é a das metas com marca de exclusão). Se dois aparelhos atualizados fizerem isso ao mesmo tempo, o empate se resolve pelo maior id de aparelho, e os dois já têm as mesmas etapas, salvo edição concorrente.
7. **Marca de meta que ainda não chegou**, ou de etapa que não existe mais na meta: é gravada assim mesmo, sem chave estrangeira, como as ligações das tags. Só aparece quando a meta chega com aquela etapa. Uma marca de etapa removida fica guardada e não aparece.
8. **Meta excluída** apaga as marcas dela junto com os registros e as ligações, pelo mesmo caminho de `GoalDeletion` e de `EnqueueGoalDeletionAsync`. Marca que chega para uma meta com marca de exclusão é descartada.
9. **Fila:** toda gravação de marca entra na `sync_outbox` (`kind = 'step_check'`, `op = 'upsert'`) na mesma transação. **Ao ligar a sincronização,** `SyncStateRepository.EnableAsync` também põe na fila todas as marcas.

### 4.4 SQLite (migração `012_steps.sql`)

- `goals` ganha `description TEXT` (nulo) e `steps TEXT NOT NULL DEFAULT '[]'`, a lista de etapas em JSON (`[{"id":"…","text":"…"}]`, na ordem). *Decisão minha, revista no plano:* uma coluna da própria meta, e não uma tabela à parte, porque as etapas são lidas, gravadas e enviadas sempre junto com a meta. A meta continua sendo gravada e lida por `GoalRow`, e a fila monta o conteúdo dela sem consulta extra.
- `step_checks (id TEXT PK, goal_id TEXT NOT NULL, step_id TEXT NOT NULL, period_start TEXT NOT NULL, checked INTEGER NOT NULL, updated_at TEXT NOT NULL, UNIQUE (goal_id, step_id, period_start))`, sem chave estrangeira (§4.3.7). Índice por `(goal_id, period_start)`, para a leitura do período atual.
- `sync_outbox.kind` e `sync_records.kind` passam a aceitar `'step_check'`. Como na migração 010, as duas tabelas são recriadas, copiando os dados.

### 4.5 Operações (Core)

- **Salvar a meta** (`GoalService`): valida e grava descrição e etapas com a meta. A meta vai para a fila como sempre. As marcas não mudam: uma etapa que continua mantém a marca, uma nova começa desmarcada e a marca de uma removida fica guardada sem aparecer.
- **Marcar ou desmarcar** (`StepCheckService`, novo): recebe a meta, a etapa e o estado desejado. Calcula `PeriodStart` para hoje, grava a marca e a põe na fila, numa transação só. Recusa uma meta arquivada, excluída ou fora do período, e uma etapa que a meta não tem.
- **Marcas do período:** para uma meta e uma data, a lista das etapas da meta com o estado de cada uma no período daquela data. Sem registro, a etapa está desmarcada.
- **O período virou:** nada é apagado. O período novo não tem marcas, então todas as etapas aparecem desmarcadas.
- **Mudar a recorrência ou a data de início** muda o início do período, e as marcas do período atual deixam de aparecer. *Decisão minha:* aceito, como acontece com o progresso nessa mesma situação.

### 4.6 O cartão em Hoje

- **Tocar no cartão abre os detalhes.** Vale no cartão do celular e na linha do desktop, inclusive nas metas da seção "Concluídas". *Decisão minha:* toda meta abre os detalhes, com ou sem descrição e etapas. Assim o gesto é sempre o mesmo.
- **Não abrem os detalhes:** os botões do cartão (+, −, ▶, ■, ✓, ✕, "⋯"), o "+N" das tags, os painéis que já se abrem dentro do cartão (trechos, lançar tempo) e os campos de texto deles.
- **Indicador:**
  - meta com etapas: ícone de lista e "1 de 3 etapas", com o número do período atual;
  - meta só com descrição: ícone de nota e "Descrição";
  - sem nenhum dos dois: nada.

  Fica na linha das tags, depois dos chips. Meta sem tags e com etapas ganha essa linha só com o indicador.
- No desktop, o cursor vira a mãozinha sobre a área do cartão que abre os detalhes. O indicador é o sinal visível de que há o que abrir: nada depende de passar o mouse (`controles sempre à vista`).

### 4.7 Os detalhes da meta

```
┌──────────────────────────────────────────────────┐
│ [ícone] Aula de inglês com a professora…     [✕] │
│         Semanal · Pendente · lembrete às 15:14   │
│ (● Idiomas) (● Estudos)                          │
│ Aula às 19h pelo Meet.                           │
│ Etapas                                    1 de 3 │
│ ▬▬▬▬▬▬▬▬▬▬────────────────────                   │
│ [✓] Revisar o vocabulário da lição 7             │
│ [ ] Fazer os exercícios do workbook…             │
│ [ ] Anotar as dúvidas para levar à professora    │
│ ──────────────────────────────────────────────── │
│ Lembretes  A cada 3 h, 08:00 às 22:00            │
│ Dias       Todos os dias                         │
│                         [Editar meta] [Concluir] │
└──────────────────────────────────────────────────┘
```

- **Desktop (layout largo):** janela sobre a tela inteira, com fundo escurecido, centralizada, até 600 px de largura. Fecha com ✕, com Esc e com um toque no fundo escurecido.
- **Celular (layout estreito):** folha presa à borda de baixo, com cantos arredondados em cima, de altura até 85% da tela, e o conteúdo rolando dentro dela. Os botões do rodapé ficam fixos. Fecha com ✕, com o "voltar" do Android e com um toque no fundo. *Decisão minha:* sem alça de arrastar, porque arrastar fica de fora (o modelo mostrava a alça).
- **Conteúdo, de cima para baixo:**
  1. ícone, título inteiro (quebra linha, sem reticências) e ✕;
  2. linha de resumo: recorrência, situação de hoje (o mesmo texto de progresso do cartão) e o próximo lembrete, quando houver;
  3. chips das tags, se houver;
  4. descrição, se houver, com as quebras de linha como foram digitadas, e texto selecionável para copiar;
  5. etapas, se houver: título "Etapas", contador "x de N", barra fina e uma linha por etapa. Cada linha é um botão de alternar de pelo menos 48 px de altura, com a caixa de marcar e o texto (o texto quebra linha). A etapa marcada fica com a caixa preenchida e o texto esmaecido e riscado;
  6. informações: Lembretes e Dias, e Período quando a meta tem início ou fim;
  7. rodapé: "Editar meta" e o botão principal do cartão.
- **Botão principal:** o mesmo do cartão, com o mesmo comando e o mesmo estado: ✓ "Concluir" nas metas de conclusão, "+1" nas de quantidade, "Iniciar" ou "Parar" nas de tempo. Quando a meta já foi concluída no período, mostra o que o cartão mostra nesse estado.
- **Todas as etapas feitas:** aparece "Todas as etapas feitas", na cor de sucesso, à esquerda do rodapé, e o botão principal ganha o destaque (preenchido). Com etapas por fazer, o botão principal fica no estilo neutro. Meta sem etapas: o botão principal fica sempre preenchido, como no cartão.
- **Marcar** grava na hora. Se a gravação falhar, a marca volta ao que era e aparece um aviso no topo dos detalhes, no estilo `warning-band`: "Não foi possível salvar a etapa."
- **"Editar meta"** fecha os detalhes e abre a página da meta. Salvar ou cancelar volta para Hoje.
- **Atualização:** se a meta mudar enquanto os detalhes estão abertos (sincronização, cronômetro, outro aparelho), os detalhes acompanham. Se a meta sumir de Hoje (excluída ou arquivada), os detalhes fecham.
- **Virada do período com os detalhes abertos:** acompanha a virada que Hoje já faz, e as etapas aparecem desmarcadas.

### 4.8 A página da meta

Logo depois de "Título", nesta ordem (modelo "Cadastro: descrição e etapas"):

- **Descrição (opcional):** caixa de texto de várias linhas, com duas linhas visíveis que crescem até seis e depois rolam. Texto de ajuda: "O que é bom lembrar antes de começar". Contador "x / 2000" só a partir de 1800 caracteres. *Decisão minha.*
- **Etapas (opcional):** uma linha por etapa, com o texto editável e três botões de 44 px sempre visíveis: subir, descer e remover. Subir fica desligado na primeira linha, e descer, na última. Abaixo, o campo "Nova etapa…" com "Adicionar" (ou Enter) acrescenta no fim e limpa o campo. Com 20 etapas, o campo e o botão ficam desligados e aparece "Até 20 etapas por meta.". Abaixo de tudo: "Você marca as etapas ao tocar no cartão da meta. As marcas voltam a zero a cada dia." (ou "a cada semana", conforme o tipo escolhido).
- Remover uma etapa não pede confirmação. As mudanças só valem ao salvar, e "Cancelar" desfaz tudo.
- No layout estreito, os três botões continuam na mesma linha do campo.

## 5. O que fica para quem constrói

- **Telas:** a disposição exata da janela, da folha, do indicador do cartão e do quadro de etapas. Os ícones novos (lista e nota) seguem o traço dos que já existem. Conferir com `tools/SlimeGoals.Render` a 320, 360, 412 e 1100 px, com simetria visual, e com uma meta de 20 etapas e descrição de 2000 caracteres.
- **Sobreposição:** como montar a janela e a folha no Avalonia, no desktop e no Android, e como ligar o "voltar" do Android ao fechamento da folha.
- **Toque no cartão:** como separar o toque que abre os detalhes dos toques nos botões e nos painéis, ao lado do tratamento de toque que `TodayView` já faz.
- **Migração 012:** a forma de recriar `sync_outbox` e `sync_records`, preservando a fila e os registros, como na 010.
- **Amostra da Render:** dar descrição e etapas a "Aula de inglês" na amostra, e gravar os detalhes abertos (desktop e celular, com uma etapa marcada e com todas marcadas) e a página da meta com etapas.
- **Versão:** banco, sincronização e funcionalidade nova levam a 0.19.0, num PR `build/versao-0.19.0` próprio.
- **Testes:**
  - validação da descrição (limite, `\r\n`, só espaços) e das etapas (vazia, 120 caracteres, 20 etapas);
  - `SyncCodec` no formato 5 (meta com descrição e etapas, marca), e a meta dos formatos 1 a 4 lida como "desconhecidas" (§4.3.6);
  - id derivado da marca com valores fixos;
  - conflito por `updated_at` na marca, e marcar e desmarcar em dois aparelhos chegando ao mesmo estado em qualquer ordem;
  - meta antiga que vence o conflito, mantém a descrição e as etapas e vai para a fila com `updated_at` + 1 ms;
  - marca que espera a meta, marca de etapa removida que não aparece, e meta excluída que leva as marcas;
  - `EnableAsync` que enfileira as marcas;
  - marcas do período: diária, semanal começando na segunda, semanal com `StartDate` no meio da semana, virada do período;
  - `StepCheckService` recusando meta arquivada, fora do período e etapa inexistente;
  - salvar a meta mantendo as marcas das etapas que continuam;
  - migração 012 sobre um banco com fila e registros;
  - ViewModels: os detalhes (abrir, marcar, falha ao gravar, "todas feitas" e o destaque, meta que muda ou some) e o quadro de etapas da página da meta (adicionar, subir, descer, remover, limite de 20).
- **Documentos:** atualizar `specs/Sincronizacao_v1.md` §3 e §4 com a marca e o formato 5, e `docs/arquitetura.md` se surgirem arquivos novos.

## 6. Verificação

### Feito automaticamente (08/12/2026)

- **Build e testes:** `dotnet format whitespace SlimeGoals.slnx` sem mudanças; `dotnet build SlimeGoals.slnx -c Release` sem avisos nem erros; `dotnet test --solution SlimeGoals.slnx`: 2739 testes, 0 falhas, 0 ignorados (com o Docker ligado para os testes do servidor).
- **Android:** `dotnet build SlimeGoals.Android.slnx` (comando de `docs/android.md`) sem avisos nem erros. Só compilado: o APK não foi instalado nem empacotado.
- **Telas:** `tools/SlimeGoals.Render` (`all`) a 320, 360, 412 e 1100 px:
  - `today-details-<w>`, `today-details-done-<w>` e `today-details-card-<w>`: os detalhes abertos (uma etapa marcada, todas marcadas) e o cartão com o indicador de etapas;
  - `goal-edit-steps-<w>` e `goal-edit-steps-error-<w>`: o quadro de descrição e etapas na página da meta, sem e com erro;
  - `today-<w>`: o Hoje sem outras mudanças.
- **Partida do desktop em pasta temporária** (`XDG_DATA_HOME` e `XDG_CONFIG_HOME` em `/tmp`, banco populado com a amostra): o app abriu e ficou de pé por 25 s, sem nada na saída de erro. O banco ficou na versão 12 (`PRAGMA user_version`), com as colunas `description` e `steps` em `goals` e a tabela `step_checks` (`goal_id`, `step_id`, `period_start`, `checked`, `updated_at`).
- **Documentos:** `specs/Sincronizacao_v1.md` §3 (linhas da meta e de `step_checks`) e a frase dos formatos (grava o 5, lê de 1 a 5); `docs/arquitetura.md` com os arquivos novos.

### Falta conferir à mão (pendente)

Desktop, com `XDG_DATA_HOME=/tmp/slimegoals-dev/data XDG_CONFIG_HOME=/tmp/slimegoals-dev/config dotnet run --project src/SlimeGoals.Desktop`:

- [ ] Abrir os detalhes pelo título e pelo espaço vazio do cartão.
- [ ] Os botões do cartão (iniciar, mais, concluir) não abrem os detalhes.
- [ ] Esc fecha os detalhes, de qualquer ponto da tela.
- [ ] "Editar meta" abre a página da meta e, ao sair, volta para o Hoje.
- [ ] Editor aberto pelo Hoje → "Gerenciar tags" → renomear ou recolorir uma tag e excluir outra → voltar: o Hoje reabre com o editor ainda aberto e os chips atualizados (a tag excluída some da seleção).
- [ ] Editor aberto pelo Pomodoro → "Gerenciar tags" → voltar: a aba Tempo mostra o editor ainda visível.

Emulador (`adb -s emulator-5554`, sempre com o alvo):

- [x] A folha abre pelo cartão; o "voltar" do Android a fecha (11/12/2026, API 36). Com a tecla Voltar, a 0.19.0 fechava a folha e saía do app, porque o Avalonia a entrega também como Esc; corrigido depois. O gesto já funcionava.
- [x] Uma meta com 20 etapas rola dentro da folha (crie a meta e adicione as 20 etapas na página da meta, no próprio emulador) (11/12/2026).
- [ ] Marcar uma etapa no emulador e ver a marca chegar ao desktop pela sincronização (os dois precisam entrar na conta do servidor de desenvolvimento; ver `docs/servidor.md`).
