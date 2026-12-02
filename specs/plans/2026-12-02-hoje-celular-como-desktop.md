# Hoje do celular com os padrões do desktop: plano de implementação

> **Para agentes:** SUB-SKILL OBRIGATÓRIA: use superpowers:subagent-driven-development (recomendado) ou superpowers:executing-plans para executar este plano tarefa por tarefa. Os passos usam caixas de seleção (`- [ ]`).

**Objetivo:** levar ao Hoje do celular três padrões que já existem no desktop:
- os blocos só com o ícone;
- a primeira tag e o "+N" no cartão;
- o sino ao lado do título, com o cartão "Próxima notificação" logo abaixo, na largura toda.

**Arquitetura:** só a camada App (Views e um texto no ViewModel). Cada controle do desktop passa a valer também no celular:
- O sino e o cartão saem do `wide-only`. A posição de cada um passa a vir dos estilos da forma (`phone`, `top`, `side`), como já acontece com o destaque e os blocos.
- As tags com "+N" viram um controle só, usado no cartão do celular e na linha do desktop.
- Saem do celular o botão "Pausar lembretes" e a faixa "Lembretes pausados".

**Tecnologias:** .NET 10, Avalonia 12.2.0, CommunityToolkit.Mvvm, xUnit v3 (MTP), AwesomeAssertions e Avalonia.Headless.

**Spec:** `specs/Planejamento_v3.md`, decisão 25 da interface. Decisões citadas: 18, 19, 21 e 24.

## Restrições gerais

- `TreatWarningsAsErrors`: nenhum warning.
- TDD: cada comportamento novo começa por um teste que falha.
- Fora do celular (formas `top` e `side`) nada muda. A Render a 900, 1100 e 1440 px precisa sair igual à da `main`.
- A largura mais estreita do celular é 320 px (a Render captura 320, 360 e 412). Nada pode ser cortado nem passar por baixo de outro elemento.
- Controles sempre à vista: nada que só apareça no hover ou no foco.
- Nome para leitores de tela:
  - blocos: "Em andamento", "Concluída" ou "Concluídas", e "Sequência: N dias, <meta>";
  - sino: "Pausar lembretes" ou "Retomar lembretes";
  - "+N": `TagsText`.
- Commits em português, com escopo:
  - `app` para o código;
  - `docs(specs)` para a decisão 25;
  - `docs(plans)` para este plano.
- Branch `feat/hoje-celular-como-desktop`, tirada da `main`. Não depende dos PRs #120 a #122.

## Pontos de atenção na revisão

1. **Cabeçalho na pausa:** com a pausa e sem lembrete futuro, o cartão continua ("Lembretes pausados", "Retomar"). Sem lembretes no app (`ShowReminders` falso), o sino e o cartão somem.
2. **Cartão a 320 px:**
   - o título da meta é cortado com reticências, sem empurrar a pílula "em 2 h" para fora;
   - o `MaxWidth="200"` do desktop não vale no celular.
3. **Balão do "+N" no Android:**
   - abre com um toque;
   - fecha ao tocar fora;
   - o toque não chega ao cartão por baixo.
4. **Teclado aberto no celular:** o estilo que esconde o destaque e os blocos continua escondendo. O cartão da notificação também some, ou a lista fica sem altura.
5. **Sequência no celular:** o bloco tem só a chama e o número; a meta e a unidade vão para a dica. Os três blocos precisam ter a mesma altura.

---

### Task 1: dica da Sequência e o apoio dos testes de tela do Hoje

**Arquivos:**
- Modificar: `src/SlimeGoals.App/ViewModels/TodayPageViewModel.cs` (propriedade nova, perto de `StreakGoal`, linha ~137; atribuição em ~362)
- Criar: `tests/SlimeGoals.App.Tests/Support/HeadlessFluent.cs`, idêntico ao do PR #120 (`feat/barra-animada`), para não haver conflito na integração
- Criar: `tests/SlimeGoals.App.Tests/Support/TodayViewHarness.cs`
- Testar: `tests/SlimeGoals.App.Tests/ViewModels/TodayPageViewModelTests.cs`

**Interfaces:**
- Produz: `public string StreakTip` em `TodayPageViewModel`, notificada junto com `StreakValue`, `StreakUnit` e `StreakGoal`.
- Produz: `TodayViewHarness.Show(double width, Func<TodayPageViewModel, Task>? arrange = null) → Task<(Window Window, TodayView View, TodayPageViewModel Page)>`.
  - Monta a página com os repositórios em memória de `SlimeGoals.Testing`, como o teste da linha ~698 de `TodayPageViewModelTests`.
  - Roda o `arrange` e o `LoadCommand`.
  - Abre uma `Window` com a largura pedida e altura de 900. Ela leva os recursos do `App.axaml` (`Theme.axaml`, `IconGeometry`, `GoalColorBrush`) e os estilos `Controls.axaml` e `ColorPicker/Fluent.xaml`.
  - Roda `Dispatcher.UIThread.RunJobs()` até o layout assentar.

- [ ] **Passo 1: escrever o teste que falha.** Estender os dois testes da Sequência:

```csharp
// em Streak_tile_shows_top_current_streak_and_updates_when_today_is_met, depois da linha 382:
page.StreakTip.Should().Be("Sequência: 3 dias, Água");
// em Streak_tile_without_streak_shows_zero_days:
page.StreakTip.Should().Be("Sequência: 0 dias");
```

- [ ] **Passo 2:** `dotnet test --project tests/SlimeGoals.App.Tests -- --filter-method "*Streak_tile*"`. Esperado: FALHA de compilação (`StreakTip` não existe).
- [ ] **Passo 3: implementar `StreakTip`.**
  - Formato: `"Sequência: {StreakValue} {StreakUnit}"`, mais `", {StreakGoal}"` quando houver meta.
  - Implementação: propriedade calculada com `[NotifyPropertyChangedFor]` nas três de origem.
- [ ] **Passo 4:** rodar o mesmo filtro. Esperado: PASSA.
- [ ] **Passo 5: escrever `TodayViewHarness` e um teste de fumaça.** O teste fica em `tests/SlimeGoals.App.Tests/Views/TodayPhoneTests.cs`:

```csharp
[Fact]
public Task The_harness_shows_the_phone_shape_at_360() => HeadlessFluent.Session.Dispatch(async () =>
{
    var (_, view, _) = await TodayViewHarness.Show(360);
    view.FindControl<DockPanel>("PageRoot")!.Classes.Should().Contain("phone");
}, TestContext.Current.CancellationToken);
```

- [ ] **Passo 6:** `dotnet test --project tests/SlimeGoals.App.Tests -- --filter-class "*TodayPhoneTests"`. Esperado: PASSA.
- [ ] **Passo 7: commit.** Mensagem: `feat(app): dica da sequência e apoio para os testes de tela do Hoje`.

### Task 2: blocos do celular só com o ícone

**Arquivos:**
- Modificar: `src/SlimeGoals.App/Views/TodayView.axaml`
  - blocos: linhas ~686–754;
  - estilos `stat-wide` e `Fora do celular, só dois blocos`: ~277 e ~411.
- Modificar: `src/SlimeGoals.App/Styles/Theme.axaml`. Adicionar `IconFlame` (Lucide `flame`, grade 24, só traço, como os outros ícones).
- Testar: `tests/SlimeGoals.App.Tests/Views/TodayPhoneTests.cs`

**Interfaces:**
- Consome: `StreakTip` (Tarefa 1) e `CompletedLabel` (já existe).

- [ ] **Passo 1: escrever o teste que falha.**

```csharp
[Theory]
[InlineData(320)]
[InlineData(360)]
public Task Phone_tiles_show_icon_and_number_without_labels(double width) => HeadlessFluent.Session.Dispatch(async () =>
{
    var (_, view, _) = await TodayViewHarness.Show(width);
    var tiles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("stat") && b.IsEffectivelyVisible).ToList();
    tiles.Should().HaveCount(3);
    view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Classes.Contains("stat-label"))
        .Should().BeEmpty();
    tiles.Select(t => t.GetVisualDescendants().OfType<Control>().Select(AutomationProperties.GetName).FirstOrDefault(n => !string.IsNullOrEmpty(n)))
        .Should().Equal("Em andamento", "Concluída", "Sequência: 0 dias");
    tiles.Select(t => t.Bounds.Height).Distinct().Should().ContainSingle();
}, TestContext.Current.CancellationToken);
```

Na amostra vazia, `Completed` é 0 e `CompletedLabel` dá "Concluída". Se o harness semear metas, ajuste o valor esperado ao que ele semeia.

- [ ] **Passo 2:** rodar o filtro de `TodayPhoneTests`. Esperado: FALHA. Os rótulos estão visíveis e a Sequência não tem nome.
- [ ] **Passo 3: implementar.**
  - Apagar as grades `phone-only` com rótulo dos dois primeiros blocos e tirar `wide-only` das grades `stat-wide`.
  - Trocar o conteúdo do bloco `streak` por uma grade `stat-wide`: `IconFlame` num círculo de classe `stat-icon streak` (tom âmbar de `Theme.axaml`, no padrão de `progress` e `done`) e `StreakValue`.
  - Colocar `ToolTip.Tip` e `AutomationProperties.Name` iguais a `StreakTip`.
  - Remover os estilos `stat-label`, `stat-unit` e `stat-caption` que ficarem sem uso.
  - A altura dos blocos no celular segue a medida compacta que o desktop já usa (estilo da linha ~255).
- [ ] **Passo 4:** rodar o filtro de `TodayPhoneTests`. Esperado: PASSA.
- [ ] **Passo 5: conferir na Render.**
  - Rodar `dotnet run --project tools/SlimeGoals.Render -- <scratchpad>/render phone` e ler `today-*-320/360/412.png`. Os blocos devem ter o ícone centrado e o número, sem corte.
  - Rodar também o modo `desktop` e comparar com a `main`: deve sair igual.
- [ ] **Passo 6: commit.** Mensagem: `feat(app): blocos do Hoje do celular só com ícone e a chama na sequência`.

### Task 3: primeira tag e "+N" no cartão do celular

**Arquivos:**
- Criar: `src/SlimeGoals.App/Views/TodayGoalTags.axaml` e o `.axaml.cs`. É um `UserControl` com `x:DataType="vm:TodayGoalViewModel"`, com o `StackPanel` de `PrimaryTag` e o `Button.more-tags` com o balão, movidos da linha do desktop (TodayView ~133–165).
- Modificar: `src/SlimeGoals.App/Views/TodayView.axaml`
  - linha do desktop: trocar o `StackPanel` por `<views:TodayGoalTags IsVisible="{Binding HasTags}" />`;
  - cartão do celular: trocar o `ItemsControl` de todas as tags (~53–65) pelo mesmo controle.
- Testar: `tests/SlimeGoals.App.Tests/Views/TodayPhoneTests.cs`

**Interfaces:**
- Consome: `PrimaryTag`, `HasMoreTags`, `MoreTagsText`, `TagsText` e `Tags` de `TodayGoalViewModel` (já existem).

- [ ] **Passo 1: escrever o teste que falha.**

```csharp
[Fact]
public Task Phone_card_shows_the_first_tag_and_a_more_button() => HeadlessFluent.Session.Dispatch(async () =>
{
    var (_, view, _) = await TodayViewHarness.Show(360, page => /* meta "Beber água" com as tags Casa, Hidratação, Hábitos, Manhã, Rotina, Saúde */);
    var card = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("card") && b.Classes.Contains("today"));
    card.GetVisualDescendants().OfType<TagChip>().Where(c => c.IsEffectivelyVisible).Should().ContainSingle();
    var more = card.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("more-tags"));
    (more.IsEffectivelyVisible, ((TextBlock)more.Content!).Text).Should().Be((true, "+5"));
}, TestContext.Current.CancellationToken);
```

- [ ] **Passo 2:** rodar o teste. Esperado: FALHA, porque o cartão mostra 6 chips e nenhum botão "+N".
- [ ] **Passo 3: implementar `TodayGoalTags` e usar o controle nos dois modelos.** O estilo `Button.more-tags` vale nos dois. O `SharedSizeGroup="RowTags"` continua na grade da linha do desktop, fora do controle.
- [ ] **Passo 4:** rodar o filtro de `TodayPhoneTests`. Esperado: PASSA.
- [ ] **Passo 5: abrir o balão no teste e conferir que as 6 tags aparecem.**
  - Chamar `more.Flyout.ShowAt(more)` (ou um clique headless) e depois `RunJobs`.
  - Achar o `FlyoutPresenter` em `TopLevel.GetTopLevel(more)!.GetVisualDescendants()` ou na `OverlayLayer`.
  - Esperado: 6 nomes de tag.
- [ ] **Passo 6: conferir na Render.** Rodar o modo `today-filter` e ler os PNGs de 320, 360 e 1100. O desktop deve sair igual ao da `main`.
- [ ] **Passo 7: commit.** Mensagem: `feat(app): cartão do Hoje do celular com a primeira tag e o +N`.

### Task 4: sino ao lado do título e cartão da próxima notificação abaixo dele, no celular

**Arquivos:**
- Modificar: `src/SlimeGoals.App/Views/TodayView.axaml`
  - cabeçalho: ~594–646;
  - faixa da pausa: ~825–835;
  - cabeçalho da lista: ~837–846;
  - estilos das formas: ~206–320.
- Testar: `tests/SlimeGoals.App.Tests/Views/TodayPhoneTests.cs`

**Interfaces:**
- Consome: `ShowReminders`, `IsPaused`, `TogglePauseCommand`, `PauseButtonText`, `HasReminderToday`, `ShowNotificationCard`, `NextNotificationTitle`, `NextNotificationWhen`, `HasNextNotificationIn` e `NextNotificationIn` (já existem).

- [ ] **Passo 1: escrever os testes que falham.** Todos a 360 px:

```csharp
[Fact]  // com um lembrete hoje
public Task Phone_header_has_the_bell_beside_the_title_and_the_card_below_full_width() => ...
    // sino (Button.today-bell) visível, na mesma faixa vertical do título (page-title);
    // Border.next-notification visível, Bounds.Top abaixo do Bottom do título e largura igual à da página menos o padding (±1)

[Fact]
public Task Phone_has_no_pause_button_nor_pause_strip() => ...
    // nenhum Button visível com Content "Pausar lembretes"; com IsPaused, nenhum TextBlock visível "Lembretes pausados"
    // fora do Border.next-notification, e o cartão visível com o Button "Retomar"

[Fact]
public Task Phone_bell_pauses_and_resumes_with_one_tap() => ...
    // executar o Command do sino: IsPaused vira true; de novo: false
```

- [ ] **Passo 2:** rodar o filtro de `TodayPhoneTests`. Esperado: os três FALHAM, porque o sino e o cartão são `wide-only` e o botão e a faixa estão visíveis.
- [ ] **Passo 3: implementar.**
  - **Cabeçalho:** uma cópia só do sino e do cartão. Por exemplo, a grade com colunas `*,Auto,Auto,Auto` (título, sino, separador, cartão) e `RowDefinitions="Auto,Auto"`.
    - Na forma `phone`, um estilo põe o cartão em `Grid.Row=1`, `Grid.Column=0` e `Grid.ColumnSpan=4`, com `MaxWidth` infinito no título da meta, e esconde o separador.
    - Fora do celular, o cabeçalho fica como hoje.
  - **Sair:** a faixa `phone-only` "Lembretes pausados" e o `Panel` `phone-only` com "Pausar lembretes" no cabeçalho da lista.
  - **Comentários:** atualizar os comentários que citam a decisão 21 ("no celular, a faixa continua") para a decisão 25.
- [ ] **Passo 4:** rodar o filtro de `TodayPhoneTests`. Esperado: PASSA.
- [ ] **Passo 5:** rodar toda a suíte com `dotnet test --solution SlimeGoals.slnx`. Esperado: tudo verde, com os testes de chaveiro e do servidor como de costume (Docker ligado).
- [ ] **Passo 6: conferir na Render.**
  - Modo `all`: ler os PNGs do Hoje a 320, 360 e 412, inclusive `today-bell-paused` e o do teclado aberto (ponto 4 da revisão). O teclado aberto esconde o cartão da notificação junto com o destaque e os blocos; se não esconder, acrescente o cartão ao seletor dessa regra.
  - Desktop igual ao da `main`.
- [ ] **Passo 7: commit.** Mensagem: `feat(app): sino e próxima notificação no Hoje do celular, sem o botão e a faixa da pausa`.

### Task 5: registro e conferência final

- [ ] **Passo 1: commits da spec e do plano.**
  - `docs(specs): Hoje do celular com os padrões do desktop (decisão 25)`
  - `docs(plans): plano do Hoje do celular com os padrões do desktop`
- [ ] **Passo 2:** rodar `dotnet format whitespace SlimeGoals.slnx --verify-no-changes` e `dotnet build SlimeGoals.slnx -c Release`. Esperado: sem mudanças e sem warnings.
- [ ] **Passo 3: Android.** Compilar com `SlimeGoals.Android.slnx` (comandos em `docs/android.md`) e instalar no emulador, sempre com `adb -s`. Conferir:
  - o balão do "+N" com o toque;
  - o sino;
  - o cartão a 412 dp.
- [ ] **Passo 4: push e PR.** O PR vai para a `main`, com as capturas a 360 px, antes e depois. A versão (patch) vai num PR `build/versao-…` próprio, depois do merge.
