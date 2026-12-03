# Concluídas no Hoje — plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A lista do Hoje mostra "Em andamento" ou "Concluídas", trocadas pelos quadros ▷ e ✓, e a meta que muda de estado passa de uma vista para a outra com animação.

**Architecture:** O estado mora no `TodayPageViewModel`: a vista aberta, a vista a que cada cartão pertence e uma "partida" com tempo (via `TimeProvider`), que sobrevive às recargas do `LoadAsync` porque fica guardada pelo id da meta, como a barra do #120. O filtro de tags passa a aplicar a vista junto com as tags. A View só reage: quadros viram `RadioButton`, um `CollapseDecorator` fecha a altura do cartão que sai, e classes com `Transitions` fazem o esmaecer, o deslocar e o pulso.

**Tech Stack:** .NET 10, Avalonia 12.2, CommunityToolkit.Mvvm, xUnit v3 (MTP), AwesomeAssertions, Avalonia.Headless, `FakeTimeProvider`.

**Spec:** `specs/Concluidas_no_Hoje_v1.md` (decisão 26 em `specs/Planejamento_v3.md`). Leia também as decisões 24 e 25 (quadros só com ícone) e a spec `specs/Cores_barra_e_Pomodoro_v1.md` §3 (barra animada).

## Global Constraints

- Nada muda no Core, no banco nem na sincronização: "concluída" é o `IsMet` de hoje (`GoalProgress.IsMet`).
- Nenhum controle novo: a troca é só pelos quadros ▷ (em andamento) e ✓ (concluídas), no desktop e no celular. O quadro da Sequência continua só informativo.
- Vista padrão "Em andamento" ao abrir o app e sempre que a página Hoje volta a ficar ativa (`Activate`).
- Vista de um cartão: sem cronômetro, "Concluídas" quando `IsMet`; senão, "Em andamento". Com o cronômetro ligado ou parado à espera de decisão, o cartão fica na vista em que estava até o cronômetro acabar (sem vista anterior, "Em andamento"), para o controle não sumir da mão. Cartão do cronômetro fora de vista (outra vista ou filtro de tags): a faixa do cronômetro aparece.
- Os números dos quadros contam os cartões de cada vista (o que a pessoa vê na lista), não mais `snapshot.Week.InProgress/Completed`.
- Títulos da lista: "Metas de hoje" (celular) e "Suas metas de hoje" (desktop) em "Em andamento"; "Concluídas hoje" nas duas telas em "Concluídas".
- Avisos: "Tudo feito por hoje." ("Em andamento" vazia, com metas no dia); "Nenhuma meta concluída hoje ainda." ("Concluídas" vazia). `EmptyMessage` (dia sem metas) e "Nenhuma meta de hoje com essas tags." continuam, este último só dentro da vista aberta.
- Tempos da animação (constantes num só lugar, `TodayListMotion`): barra 300 ms (a do #120), pausa 300 ms, saída 350 ms, pulso 400 ms.
- Controles sempre à vista: o quadro selecionado tem borda e fundo de seleção fixos, nunca só no hover.
- Celular a partir de 320 px; desktop (top/side) sem mudança fora dos quadros e da lista. Conferir na Render.
- TDD; `TreatWarningsAsErrors`; testes headless com `HeadlessFluent.Session.Dispatch(async () => { …; return true; }, ct)` (sem o `return`, o lambda cai no `Dispatch(Action)` e as asserções nunca falham).
- Commits em português com escopo (`app`, `specs`, `plans`), terminando com `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. Recarga no meio da partida (sincronização, outro registro, `changes.Changed`): o cartão que está saindo não pode pular, sumir antes da hora nem ficar preso visível.
2. Desfazer rápido (marcar e desmarcar antes de a saída terminar): a partida é cancelada e o cartão fica onde está, sem piscar.
3. Duas metas mudando de vista na mesma recarga, e uma meta mudando enquanto a outra ainda sai.
4. Trocar de vista ou de página durante uma partida: nada fica com `IsLeaving` preso; ao voltar, a vista é "Em andamento" e as listas estão certas.
5. Filtro de tags com seleção e troca de vista: a seleção continua; o "N de M metas" e o aviso de filtro vazio contam só a vista aberta.

---

### Task 1: Vista aberta, vista de cada cartão e contagens

**Files:**
- Modify: `src/SlimeGoals.App/ViewModels/TodayGoalViewModel.cs`
- Modify: `src/SlimeGoals.App/ViewModels/TodayTagFilterViewModel.cs`
- Modify: `src/SlimeGoals.App/ViewModels/TodayPageViewModel.cs`
- Test: `tests/SlimeGoals.App.Tests/ViewModels/TodayPageViewModelTests.cs`, `tests/SlimeGoals.App.Tests/ViewModels/TodayTagFilterViewModelTests.cs`

**Interfaces:**
- Produces:
  - `TodayGoalViewModel.InCompleted` (`bool`): `IsMet && !IsTimerRunning && !IsTimerStopped`.
  - `TodayTagFilterViewModel.ShowCompleted` (`bool`, settable; ao mudar, reaplica): `goal.IsShown = (goal.InCompleted == ShowCompleted) && tags`. `SummaryText` ("N de M metas") e `IsFilteredEmpty` contam só a vista aberta. Os chips e as contagens deles continuam sobre o dia inteiro (decisão do plano: a seleção não se perde ao trocar de vista).
  - `TodayPageViewModel.ShowCompleted` (`bool`, observável) e `IsInProgressView` (`bool`, get/set, inverso de `ShowCompleted`), para dois `RadioButton`s com binding nos dois sentidos. Mudar um repassa para `Filter.ShowCompleted`.
  - `TodayPageViewModel.ListTitle` ("Metas de hoje" | "Concluídas hoje") e `ListTitleWide` ("Suas metas de hoje" | "Concluídas hoje").
  - `TodayPageViewModel.ViewEmptyMessage` (`string?`): "Tudo feito por hoje." | "Nenhuma meta concluída hoje ainda." | `null` (vista com cartões, ou dia sem metas) e `HasViewEmptyMessage`. Não aparece junto com o aviso de filtro vazio: com tags selecionadas e a vista vazia, vale o aviso do filtro.
  - `InProgress` e `Completed` passam a ser `Goals.Count(g => !g.InCompleted)` e `Goals.Count(g => g.InCompleted)`.

- [ ] **Step 1: Testes que falham** (em `TodayPageViewModelTests`, no estilo dos existentes com `NewPage()`/`Create`):
  - `Opens_on_the_in_progress_view_and_lists_only_unmet_goals`: duas metas, uma cumprida; `ShowCompleted` falso, só a não cumprida com `IsShown`.
  - `Completed_tile_switches_to_the_met_goals`: `ShowCompleted = true` → só a cumprida com `IsShown`; `ListTitle == "Concluídas hoje"`, `ListTitleWide == "Concluídas hoje"`.
  - `Activate_returns_to_the_in_progress_view`: com `ShowCompleted = true`, `Activate()` e a carga → `ShowCompleted` falso.
  - `Running_timer_keeps_a_met_goal_in_progress`: meta de tempo cumprida com cronômetro ligado → `InCompleted` falso, contada em `InProgress`; parado à espera de decisão, idem.
  - `Quantity_above_target_stays_completed`: "+" numa meta já cumprida → continua `InCompleted`, contagens iguais.
  - `Counts_follow_the_views`: `InProgress`/`Completed` iguais às contagens de cartões de cada vista (incluindo o caso do cronômetro ligado, em que diferem do `snapshot.Week`).
  - `Empty_view_messages`: tudo cumprido → "Tudo feito por hoje." em "Em andamento"; nada cumprido → "Nenhuma meta concluída hoje ainda." em "Concluídas"; dia sem metas → `ViewEmptyMessage` nulo e `IsEmpty` verdadeiro.
  - Em `TodayTagFilterViewModelTests`: `Selection_survives_switching_views_and_counts_only_the_open_view` (tag em uma meta de cada vista; "1 de 1 metas" nas duas; `IsFilteredEmpty` quando a vista não tem a tag).
- [ ] **Step 2:** Rodar `dotnet test --project tests/SlimeGoals.App.Tests` e ver os novos falharem pelo motivo certo.
- [ ] **Step 3:** Implementar. `Activate` volta `ShowCompleted` para falso antes de carregar. O `Mascot` continua usando `IsMet`.
- [ ] **Step 4:** Rodar o projeto de testes do App inteiro: tudo verde, 0 warnings.
- [ ] **Step 5:** Commit `feat(app): vista das concluídas no Hoje e contagens pelos cartões de cada vista`.

### Task 2: Quadros como troca, títulos e avisos na tela

**Files:**
- Modify: `src/SlimeGoals.App/Views/TodayView.axaml`
- Modify: `tools/SlimeGoals.Render/Program.cs` (captura das concluídas)
- Test: `tests/SlimeGoals.App.Tests/Views/TodayPhoneTests.cs` (ou um `TodayCompletedViewTests.cs` novo na mesma pasta, com o mesmo `TodayViewHarness`)

**Interfaces:**
- Consumes: `IsInProgressView`, `ShowCompleted`, `ListTitle`, `ListTitleWide`, `ViewEmptyMessage`, `HasViewEmptyMessage` da Task 1.
- Produces: os quadros ▷ e ✓ são `RadioButton.stat-toggle` (mesmo `GroupName`), cada um com o `Border.stat` atual como conteúdo, sem mudar o tamanho nem o alinhamento dos quadros; o nome para leitores ("Em andamento", `CompletedLabel`) e a dica passam para o `RadioButton`. Selecionado: classe/pseudoclasse `:checked` com borda e fundo de seleção (tokens existentes de seleção em `Theme.axaml`), sempre visível; foco do teclado visível. O quadro da Sequência continua `Border`.

- [ ] **Step 1: Testes headless que falham** (harness a 360 e a 1100):
  - `Tiles_switch_the_list`: clicar (ou `IsChecked = true` via o controle) no ✓ mostra só cartões cumpridos e o título "Concluídas hoje"; clicar no ▷ volta.
  - `Selected_tile_is_marked_without_hover`: o quadro selecionado tem `BorderBrush`/`Background` diferentes do outro, sem ponteiro em cima.
  - `Tiles_keep_their_geometry`: os três quadros com a mesma largura e altura de antes (comparar com os valores medidos na `main`, ±1) e o ícone e o número centralizados como hoje (reaproveitar as medições de `TodayPhoneTests`).
  - `Streak_tile_is_not_a_toggle`: o quadro da Sequência não é `RadioButton` nem focável.
  - `Empty_view_message_shows_in_place_of_the_list`.
- [ ] **Step 2:** Ver falhar.
- [ ] **Step 3:** Implementar. Antes de mexer no XAML, gravar a Render base: `dotnet run --project tools/SlimeGoals.Render -- <scratchpad>/c2/before all`. Acrescentar à Render (modo `today-filter` e `all`) capturas `today-completed-<largura>` em 320, 360, 412 e 1100, com a vista "Concluídas" aberta.
- [ ] **Step 4:** Testes do App verdes, 0 warnings; Render depois (`…/c2/after all`). Ler os PNGs do Hoje a 320/360/412/1100 e as `today-completed-*`: quadros iguais em tamanho e alinhamento, seleção visível, título e avisos certos. Diferenças fora dos quadros e da lista precisam de explicação (ruído conhecido: relógio "Hoje às HH:MM", brilho do slime, área do sino a 1100).
- [ ] **Step 5:** Commit `feat(app): quadros do Hoje trocam entre em andamento e concluídas`.

### Task 3: A partida no ViewModel (tempo e estados)

**Files:**
- Create: `src/SlimeGoals.App/ViewModels/TodayListMotion.cs`
- Modify: `src/SlimeGoals.App/ViewModels/TodayGoalViewModel.cs`, `src/SlimeGoals.App/ViewModels/TodayPageViewModel.cs`, `src/SlimeGoals.App/ViewModels/TodayTagFilterViewModel.cs`
- Test: `tests/SlimeGoals.App.Tests/ViewModels/TodayPageViewModelTests.cs`

**Interfaces:**
- Produces:
  - `static class TodayListMotion` com `BarFill = 300 ms`, `Hold = 300 ms`, `Collapse = 350 ms`, `Pulse = 400 ms`.
  - Em `TodayGoalViewModel`: `IsLeaving` (`bool`, observável: cartão ainda visível na vista de onde está saindo) e `IsCollapsing` (`bool`, observável: a View fecha o cartão), `IsEntering` (`bool`: o cartão chegou à vista aberta vindo da outra e entra crescendo).
  - Em `TodayPageViewModel`: `IsInProgressTilePulsing` e `IsCompletedTilePulsing` (`bool`, observáveis).
  - Regra: em cada carga, a página compara a vista de cada meta com a da carga anterior (`Dictionary<string id, bool inCompleted>`). Se a vista mudou e o cartão estava visível na vista aberta, começa uma partida guardada pelo id na página (não no cartão, que é recriado):
    - de 0 a `BarFill + Hold`: `IsLeaving` (o cartão continua visível e é contado na vista antiga);
    - de `BarFill + Hold` a `+ Collapse`: `IsLeaving` e `IsCollapsing`;
    - no fim: a partida sai, o filtro reaplica (o cartão passa para a outra vista), as contagens mudam e o quadro de destino pulsa por `Pulse`.
  - Recarga durante a partida reaplica a fase atual ao cartão novo. Se a vista da meta voltar à original antes do fim, a partida é cancelada (sem pulso). Trocar de vista ou `Deactivate` termina todas as partidas na hora (sem animação).
  - Se a meta muda para a vista aberta (o cartão não estava visível e passa a estar), o cartão novo nasce com `IsEntering` e o quadro dela pulsa.
  - Os temporizadores usam o `TimeProvider` da página e voltam à thread da interface como o `_ticker` existente.

- [ ] **Step 1: Testes que falham** (com `FakeTimeProvider.Advance`):
  - `Met_goal_stays_in_progress_until_the_departure_ends`: marcar a meta → logo depois `IsShown` e `IsLeaving`, `InProgress` ainda conta a meta; após `BarFill + Hold` → `IsCollapsing`; após `+ Collapse` → não mostrada em "Em andamento", contada em `Completed`, `IsCompletedTilePulsing` verdadeiro, e falso depois de `Pulse`.
  - `Undo_in_completed_leaves_to_in_progress`: com "Concluídas" aberta, desmarcar → o mesmo ciclo no sentido contrário, pulso no ▷.
  - `Reload_during_departure_keeps_the_phase`: disparar `changes.Changed` no meio → o cartão novo continua `IsLeaving`/`IsCollapsing` conforme o tempo.
  - `Quick_undo_cancels_the_departure`: marcar e desmarcar antes do fim → cartão visível em "Em andamento", sem `IsLeaving`, sem pulso.
  - `Two_goals_depart_independently`.
  - `Switching_views_or_leaving_the_page_ends_departures`.
  - `Stopping_the_timer_of_a_met_goal_departs_it`: o cronômetro segura a meta; ao salvar o trecho, começa a partida.
- [ ] **Step 2:** Ver falhar.
- [ ] **Step 3:** Implementar.
- [ ] **Step 4:** Testes do App verdes, 0 warnings.
- [ ] **Step 5:** Commit `feat(app): partida da meta entre as vistas do Hoje com tempo do ViewModel`.

### Task 4: A animação na tela

**Files:**
- Create: `src/SlimeGoals.App/Views/CollapseDecorator.cs`
- Modify: `src/SlimeGoals.App/Views/TodayView.axaml` (templates `TodayGoalCard` e `TodayGoalRow`, estilos dos quadros)
- Test: `tests/SlimeGoals.App.Tests/Views/CollapseDecoratorTests.cs`, e os testes de tela do Hoje

**Interfaces:**
- Consumes: `IsLeaving`, `IsCollapsing`, `IsEntering`, `Is…TilePulsing`, `TodayListMotion` da Task 3.
- Produces: `CollapseDecorator : Decorator` com `Openness` (`double` 0..1, `StyledProperty`, com `DoubleTransition` de `TodayListMotion.Collapse`, `CubicEaseInOut`): mede o filho e devolve a altura × `Openness`, recortando (`ClipToBounds`); a largura não muda. Com `AnimateIn` verdadeiro, entra em 0 e vai a 1 ao carregar. Cada cartão (celular e desktop) fica dentro de um `CollapseDecorator`, com a margem de baixo do cartão dentro dele, para não sobrar vão.
  - `IsCollapsing` → `Openness` 0; classe `collapsing` no cartão: `Opacity` 0, `TranslateTransform` Y −8 e `ScaleTransform` 0,96, com `Transitions` de `Collapse`.
  - Pulso: classe `pulsing` no `RadioButton` do quadro de destino, escala 1 → 1,06 → 1 em `Pulse` (animação de estilo ou transição de ida e volta).

- [ ] **Step 1: Testes que falham:**
  - `CollapseDecoratorTests`: com `Openness` 1 a altura é a do filho; com 0, zero; com 0,5, metade; a largura não muda; o filho é recortado.
  - Tela: `Collapsed_card_leaves_no_gap`: com um cartão `IsCollapsing` concluído, o cartão de baixo fica na posição em que estaria sem ele (±1) depois da transição (avançar o relógio do Avalonia no headless ou usar `Openness` sem transição no teste).
  - `Leaving_card_stays_visible_until_collapse`.
  - Desktop e celular: o cartão tem a mesma posição e tamanho de antes quando não está saindo (sem deslocamento de 1 px pelo decorator).
- [ ] **Step 2:** Ver falhar.
- [ ] **Step 3:** Implementar. Render antes e depois: a lista e os quadros iguais à Task 2 quando nada está saindo.
- [ ] **Step 4:** Testes do App verdes, 0 warnings; a suíte inteira (`dotnet test --solution SlimeGoals.slnx`, com o Docker ligado) uma vez.
- [ ] **Step 5:** Commit `feat(app): cartão sai da vista do Hoje esmaecendo e fechando a altura, e o quadro de destino pulsa`.

### Task 5: Conferência, PR e versão (controlador)

- [ ] `dotnet format whitespace SlimeGoals.slnx --verify-no-changes` e `dotnet build SlimeGoals.slnx -c Release`.
- [ ] Abrir o app de desenvolvimento com a amostra (`XDG_DATA_HOME=/tmp/slimegoals-dev/data XDG_CONFIG_HOME=/tmp/slimegoals-dev/config`, depois do `seed`) e o emulador (`adb -s`), marcar e desmarcar metas e ver a animação nas duas direções; ajustar os tempos se ficarem lentos ou bruscos.
- [ ] Push e PR `feat(app): concluídas no Hoje`; depois do merge, PR `build/versao-0.17.0`.
