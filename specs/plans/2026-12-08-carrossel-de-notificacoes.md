# Carrossel de notificações Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** O cartão "Próxima notificação" do Hoje vira um carrossel: uma posição por meta com lembrete, em ordem de horário, a mais próxima na frente, com setas ‹ › e "1 de N".

**Architecture:** Só App. `TodayPageViewModel` já recebe `_upcoming` (`ReminderService.UpcomingAsync`: o próximo disparo de cada meta, até 14 dias, por horário) e já atualiza o cartão em `UpdateNextNotification` a cada 30 s. A posição mostrada passa a ser guardada pelo id da meta (nulo = a primeira). A View ganha as setas, o contador, o deslizar e as teclas, e mede a largura pelo item mais largo.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, xUnit v3 + AwesomeAssertions, Avalonia.Headless.

**Spec:** `specs/Carrossel_de_notificacoes_v1.md`

## Global Constraints

- Uma posição por meta: o próximo disparo dela, em ordem de horário. Nada muda no Core, no banco ou na sincronização.
- Contador `{posição} de {total}`, só com mais de uma meta e sem pausa.
- Sem dar a volta: na primeira posição a ‹ fica desligada, e na última a ›.
- Nomes acessíveis: `Ver notificação anterior` e `Ver notificação seguinte`.
- O rótulo continua `Próxima notificação` em todas as posições. Horário e "em X min" seguem `WhenText` e `RelativeIn`, este só para disparo de hoje.
- A bolinha do sino (`HasReminderToday`) continua olhando a mais próxima, não a mostrada.
- Pausa: o cartão mostra "Lembretes pausados" e "Retomar", sem setas nem contador.
- Controles sempre à vista: nada que só apareça no hover ou no foco.
- `TreatWarningsAsErrors`. Conventional Commits em português, escopo `app`.

## Review Focus

1. **A meta mostrada some da lista.** Ela dispara, é arquivada ou é excluída enquanto está à vista, fora da primeira posição. O cartão volta para a primeira, sem ficar vazio e sem mostrar uma posição inválida. Teste na Task 1.
2. **A lista muda de ordem numa recarga.** Quem está numa posição do meio continua vendo a mesma meta, e o contador acompanha a posição nova dela. Teste na Task 1.
3. **Pausar e retomar fora da primeira posição.** Ao retomar, o cartão abre na mais próxima. *Decisão do plano:* a pausa zera a posição. Teste na Task 1.
4. **Celular a 320 px.** ‹, o título, "em X min" e › cabem sem cortar nem sobrepor. Conferência na Render da Task 2.
5. **Largura no desktop.** Passar da meta de título curto para a de título longo não move as setas. Teste na Task 2.

---

### Task 1: Posição do carrossel (ViewModel)

**Files:**
- Modify: `src/SlimeGoals.App/ViewModels/TodayPageViewModel.cs`:
  - `UpdateNextNotification` (~1217);
  - `Activate` (~476);
  - as propriedades do cartão (~123-148);
  - onde `IsPaused` muda.
- Test: `tests/SlimeGoals.App.Tests/ViewModels/TodayPageViewModelTests.cs`, perto de `Next_notification_*` (~1206).

**Interfaces:**
- Consumes: `_upcoming` (`IReadOnlyList<UpcomingReminder>`, `UpcomingReminder(Goal Goal, DateTimeOffset At)`), `WhenText`, `RelativeIn`, `Local`, `Today`.
- Produces (usados pela Task 2):
  - `NextNotificationTitle`, `NextNotificationWhen` e `NextNotificationIn` continuam com o mesmo nome. Passam a descrever a posição mostrada.
  - `string? NotificationPositionText`: `"2 de 4"`. Nulo com uma meta só ou com a pausa.
  - `bool HasManyNotifications`: mais de uma meta e sem pausa.
  - `bool CanShowPreviousNotification` e `bool CanShowNextNotification`.
  - `[RelayCommand(CanExecute = nameof(CanShowPreviousNotification))] void ShowPreviousNotification()`.
  - `[RelayCommand(CanExecute = nameof(CanShowNextNotification))] void ShowNextNotification()`.
  - `IReadOnlyList<NotificationItem> Notifications`, para a View medir a largura. Fica em `src/SlimeGoals.App/ViewModels/NotificationItem.cs`: `public sealed record NotificationItem(string Title, string When)`.

- [ ] **Step 1: Write the failing tests.** Use as metas e o `_time` dos testes `Next_notification_*`. "Água" (08:00), "Leitura" (09:00) e uma terceira meta dão três posições. Testes:
  - `Notifications_carousel_starts_at_the_earliest`:
    - `NotificationPositionText == "1 de 3"`;
    - `NextNotificationTitle == "Água"`;
    - `CanShowPreviousNotification == false`;
    - `CanShowNextNotification == true`;
    - `Notifications` na ordem de horário.
  - `Show_next_and_previous_move_one_position_without_wrapping`:
    - depois de `ShowNextNotification`, a posição é `"2 de 3"` e o título é `"Leitura"`, com o `NextNotificationWhen` e o `NextNotificationIn` dela;
    - depois de mais um `ShowNextNotification`, `CanShowNextNotification == false`;
    - depois de dois `ShowPreviousNotification`, a posição volta a `"1 de 3"`.
  - `Single_goal_has_no_position_and_no_arrows`: `NotificationPositionText` é nulo e `HasManyNotifications == false`.
  - `Front_position_follows_the_new_earliest_when_it_fires`. Na primeira posição, avance o relógio até depois do disparo de "Água", sem recarga: só o tique de 30 s. O cartão continua na posição 1, e `NextNotificationTitle` é igual a `Notifications[0].Title`, a meta de menor horário que resta.
  - `Shown_goal_stays_when_the_order_changes`. Na posição de "Leitura", uma recarga põe "Leitura" em primeiro, por exemplo depois de editar o horário de "Água". O título continua `"Leitura"` e a posição passa a `"1 de 3"`. *(Review Focus 2)*
  - `Shown_goal_leaving_the_list_returns_to_the_front`. Na posição de "Leitura", arquive "Leitura" e recarregue. O cartão volta para `"1 de 2"`, com a mais próxima. *(Review Focus 1)*
  - `Activate_returns_to_the_front`. Saia da primeira posição e chame `Deactivate()` e `Activate()`. A posição volta a `"1 de 3"`.
  - `Pause_hides_the_position_and_resume_opens_at_the_front`. Com a pausa, `HasManyNotifications == false` e `NotificationPositionText` é nulo. Depois de retomar, a posição é `"1 de 3"`. *(Review Focus 3)*
  - `Bell_dot_follows_the_earliest_not_the_shown`. Mostrando uma meta de amanhã, `HasReminderToday` continua verdadeiro enquanto houver lembrete hoje.
- [ ] **Step 2: Run and see it fail.** `dotnet test --project tests/SlimeGoals.App.Tests -- --filter-method "*Notification*"`. Expected: erros de compilação, porque os membros não existem.
- [ ] **Step 3: Implement.**
  - Guarde `Guid? _shownNotificationGoal`.
  - Em `UpdateNextNotification`:
    - monte `list = _upcoming.Where(u => u.At > now).OrderBy(u => u.At)`;
    - `index = _shownNotificationGoal is null ? 0 : list.FindIndex(meta)`;
    - se `-1`, use `0` e zere o id;
    - preencha título, horário e "em X min" a partir de `list[index]`;
    - preencha `Notifications`, o contador e os dois `Can…`;
    - calcule `HasReminderToday` sempre a partir de `list[0]`.
  - As setas guardam o id da meta da posição nova, ou `null` se a posição nova for a primeira, e chamam `UpdateNextNotification`.
  - `Activate` e a entrada na pausa zeram o id.
  - Avise `NotifyCanExecuteChanged` dos dois comandos quando os `Can…` mudarem.
- [ ] **Step 4: Run** o filtro do Step 2 e depois `dotnet test --project tests/SlimeGoals.App.Tests`. Expected: PASS, inclusive os `Next_notification_*` antigos.
- [ ] **Step 5: Commit.** `feat(app): posição do carrossel de notificações no Hoje`

---

### Task 2: Setas, deslizar e largura (View)

**Files:**
- Modify:
  - `src/SlimeGoals.App/Views/TodayView.axaml`: o `Border x:Name="NotificationCard"` (~795-830);
  - `src/SlimeGoals.App/Views/TodayView.axaml.cs`: deslizar e teclas;
  - `src/SlimeGoals.App/Styles/Controls.axaml`: estilos `next-notification-*`;
  - `tools/SlimeGoals.Render/Program.cs`: modo `today-notifications`, também no `all`.
- Test: `tests/SlimeGoals.App.Tests/Views/TodayNotificationCarouselTests.cs`. Monte a página como em `TodayPhoneTests` e `TodayCardTapTests`.

**Interfaces:**
- Consumes: tudo o que a Task 1 produz.
- Produces: nada para outras tarefas.

**Layout do cartão** (spec §4):
- A grade ganha uma coluna para ‹ antes do sino e uma para › depois do "em X min".
- As setas são `Button Classes="ghost icon"`, com `IconChevronLeft` e `IconChevronRight` e com o alvo de toque de 44 px dos outros botões `ghost icon`. `AutomationProperties.Name` e `ToolTip.Tip` levam `Ver notificação anterior` e `Ver notificação seguinte`.
- Elas aparecem só com `HasManyNotifications` e ficam desligadas pelo `CanExecute`, com o estilo `Button.ghost:disabled` que já existe.
- `NotificationPositionText` vai na linha do rótulo "Próxima notificação", à direita, com a mesma fonte do rótulo.

**Largura no desktop:**
- Na mesma célula do texto, um `ItemsControl` com `Notifications`, `Opacity="0"`, `IsHitTestVisible="False"` e `Focusable="False"`. Ele fica empilhado com o texto à vista, para a célula ter a largura do item mais largo. O limite de largura de hoje continua valendo.
- No celular o cartão já ocupa a largura da página, então nada muda.

**Teclas:**
- O cartão ganha `Focusable="True"` e o mesmo estilo `:focus-visible` dos outros cartões.
- ← e → chamam os comandos.

**Deslizar:**
- Arrastar com o dedo no cartão chama o comando: para a esquerda, `ShowNextNotification`; para a direita, `ShowPreviousNotification`.
- Use o reconhecedor de gesto de deslizar do Avalonia 12 (`SwipeGestureRecognizer` em `GestureRecognizers`). Se ele não existir nessa versão, use `PointerPressed`/`PointerReleased` só com ponteiro de toque e um limiar de 40 px na horizontal.

- [ ] **Step 1: Write the failing tests** em `TodayNotificationCarouselTests`, a 360 e a 1100, com três metas com lembrete:
  - `Arrows_show_and_disable_at_the_ends`:
    - as duas setas estão visíveis e a ‹ está desligada na primeira posição;
    - um clique real na › mostra `"2 de 3"`;
    - na última posição, a › está desligada.
  - `Single_goal_shows_no_arrows_or_position`.
  - `Arrow_keys_move_when_the_card_has_focus`: → e depois ← no cartão focado.
  - `Swipe_left_shows_the_next`: um deslize de toque sintético ou o evento do reconhecedor.
  - `Card_width_does_not_change_between_positions`: a 1100, a largura do `NotificationCard` é igual nas posições 1, 2 e 3, com títulos de tamanhos bem diferentes. *(Review Focus 5)*
  - `Paused_card_has_no_arrows`.
- [ ] **Step 2: Run and see it fail.** `dotnet test --project tests/SlimeGoals.App.Tests -- --filter-class "*TodayNotificationCarouselTests"`.
- [ ] **Step 3: Implement** o layout, as teclas, o deslizar e a largura, como descrito acima.
- [ ] **Step 4: Run** `dotnet test --project tests/SlimeGoals.App.Tests`. Expected: PASS.
  - Em seguida rode `dotnet run --project tools/SlimeGoals.Render -- /tmp/render-carrossel today-notifications`. Ele grava `today-notifications-{w}` (primeira posição) e `today-notifications-middle-{w}` (segunda) a 320, 360, 412 e 1100.
  - Leia os PNGs e confira:
    - nada cortado a 320 *(Review Focus 4)*;
    - setas simétricas nas bordas do cartão;
    - o contador alinhado ao rótulo;
    - no desktop, o cartão do mesmo tamanho nas duas capturas.
- [ ] **Step 5: Verificação geral.**
  - `dotnet format whitespace SlimeGoals.slnx`.
  - `dotnet build SlimeGoals.slnx -c Release`: 0 avisos.
  - `dotnet test --solution SlimeGoals.slnx`, com o Docker ligado: 0 falhas.
  - O build de `SlimeGoals.Android.slnx` (`docs/android.md`): sem avisos.
- [ ] **Step 6: Commit.** `feat(app): carrossel de notificações com setas e deslizar`
