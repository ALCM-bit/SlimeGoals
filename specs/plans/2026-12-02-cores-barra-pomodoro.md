# Cores personalizadas, barra animada e Pomodoro na tela alta — plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** a barra do Hoje anima ao marcar, o Pomodoro centraliza e cresce na tela alta, e metas e tags ganham 12 cores e uma personalizada com roda de cores.

**Architecture:** três entregas em sequência, cada uma num PR com merge commit na `main`: barra (só App/estilo), Pomodoro (só App/estilo e Render), cores (Core, Infrastructure, App, Render; migração 011 e formato 4 da sincronização). Duas trocas de versão em PRs `build/versao-…` próprios.

**Tech Stack:** .NET 10, Avalonia 12.2.0 (+ `Avalonia.Controls.ColorPicker` na mesma versão), CommunityToolkit.Mvvm, SQLite + Dapper, xUnit v3 + AwesomeAssertions + Avalonia.Headless.

**Spec:** `specs/Cores_barra_e_Pomodoro_v1.md`

## Global Constraints

- `TreatWarningsAsErrors`: build sem warning. Antes de cada push: `dotnet format whitespace SlimeGoals.slnx`, `dotnet build SlimeGoals.slnx -c Release`, `dotnet test --solution SlimeGoals.slnx`.
- Conventional Commits em português, escopo por camada (`app`, `core`, `infra`, `sync`, `specs`, `plans`, `build`). Rodapé `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Uma branch por PR, a partir da `main` atualizada. Push com `git -c credential.helper='!gh auth git-credential' push`. Não empilhar PRs: o próximo só começa depois do merge do anterior.
- TDD: comportamento novo começa por teste que falha.
- Sem controle que só aparece no hover ou no foco.
- Tudo cabe a 320 px. Conferir telas com `dotnet run --project tools/SlimeGoals.Render -- <pasta> <modo>` e ler os PNGs.
- Nunca tocar em `~/.local/share/SlimeGoals/`. Rodar o app só com `XDG_DATA_HOME`/`XDG_CONFIG_HOME` em `/tmp/slimegoals-dev`.
- Versões: **0.15.5** depois da barra e do Pomodoro; **0.16.0** depois das cores (`Directory.Build.props`).

## Review Focus

1. **Contêiner reaproveitado ou cartão reexibido pelo filtro de tags** não pode animar a barra: só uma mudança de valor com a mesma meta anima (Task 1, testes de chave e valor).
2. **Janela baixa com a sessão rodando** (1100 × 720 e 320 × 640): nada cortado no topo, a página rola (Task 2, Render).
3. **Registro da sincronização no formato 3 com cor `Purple`**, inclusive guardado como pendente ou ilegível antes da atualização, é lido depois da migração (Task 4, testes de codec com versão 3).
4. **Cor personalizada escura digitada no campo hexadecimal** (`#101010`) sobe até valor HSV 0,70 antes de gravar (Task 6, teste do `ColorChoiceViewModel`).
5. **Meta com cor personalizada aberta para edição**: o seletor abre com a 13ª bolinha marcada e a cor igual, e salvar sem mexer não muda a cor (Task 6, teste do `GoalEditViewModel`).

---

## PR 1 — `feat/barra-animada`

### Task 1: Barra do Hoje com transição só na mudança

**Files:**
- Create: `src/SlimeGoals.App/Views/ProgressAnimation.cs`
- Modify: `src/SlimeGoals.App/Views/TodayView.axaml` (as duas `ProgressBar Classes="goal"`, linhas ~51 e ~179, e a `ProgressBar Classes="hero"`, linha ~669)
- Test: `tests/SlimeGoals.App.Tests/Views/ProgressAnimationTests.cs`
- Também: `specs/Cores_barra_e_Pomodoro_v1.md` e este plano entram no primeiro commit da branch (`docs(specs): …`)

> **Mudou na execução:** o Hoje recria os cartões a cada marcação (`Goals.Clear()` em `TodayPageViewModel`), então suspender a transição na troca de `DataContext` deixaria a barra sem animação. A barra passou a receber o valor e uma chave pela classe anexada e a lembrar o último valor de cada chave.

**Interfaces:**
- Produces: `public static class ProgressAnimation` com as propriedades anexadas `Value` (`double`, no lugar do `Value` da barra) e `Key` (`string?`, ex.: `card-{id da meta}`, `row-{id}`, `week`), e `public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(300)` (`DoubleTransition` com `CubicEaseOut`).

- [x] **Testes** (`HeadlessFluent.Session`, sessão única compartilhada com `NumericFieldWheelTests`): primeira exibição direto no valor; mudança com a barra na tela anima; barra nova da mesma chave anima a partir do último valor (encher e esvaziar); mesmo valor ou outra chave não animam. O relógio de animação do headless não avança de forma confiável: o teste confere a transição em curso (valor de base já no novo, valor visível ainda no caminho).
- [x] **`TodayView.axaml`:** as três barras do Hoje usam `views:ProgressAnimation.Value` e `Key`. A barra dos Relatórios fica como está.
- [ ] **Conferir no app:** marcar e desmarcar anima; abrir a aba e trocar o filtro não anima.
- [ ] **Step 7: Commit** `feat(app): barra de progresso do Hoje enche com animação ao marcar`. Push, PR para `main`.

## PR 2 — `feat/pomodoro-tela-alta`

### Task 2: Sessão centralizada e relógio que cresce

**Files:**
- Create: `src/SlimeGoals.App/Views/FocusClockSize.cs`
- Modify: `src/SlimeGoals.App/Views/PomodoroView.axaml` (`DockPanel.focus-page` e os dois `TextBlock.focus-digits` grandes), `src/SlimeGoals.App/Styles/Controls.axaml:786-796`, `tools/SlimeGoals.Render/Program.cs:91-97`, `tools/SlimeGoals.Render/README.md` (lista dos arquivos do modo `time`)
- Test: `tests/SlimeGoals.App.Tests/Views/FocusClockSizeTests.cs`

**Interfaces:**
- Produces: `public static class FocusClockSize` com `public const double Min = 96, Max = 192, FromHeight = 640, ToHeight = 1200;`, `public static double For(double availableHeight)` e `public static IValueConverter Converter` (`double` → `For(double)`; o resto → `BindingOperations.DoNothing`).

- [ ] **Step 1: Teste que falha** `Grows_linearly_with_the_height_between_the_limits` (`[Theory]`): `(320, 96)`, `(640, 96)`, `(920, 144)`, `(1200, 192)`, `(1900, 192)`, `(double.NaN, 96)`, `(0, 96)`.
- [ ] **Step 2:** roda e falha (tipo não existe).
- [ ] **Step 3:** implementar `For`: `Min` até `FromHeight`, linear até `ToHeight`, `Max` depois; `NaN`/infinito → `Min`. Arredondar para inteiro.
- [ ] **Step 4:** passa.
- [ ] **Step 5: Ligar na tela.**
  - Nos dois `TextBlock.focus-digits` grandes (não nos `small`): `FontSize` e `LineHeight` = `{Binding $parent[views:PomodoroView].Bounds.Height, Converter={x:Static views:FocusClockSize.Converter}}`. O `PomodoroView` ocupa a altura que sobra do `DockPanel.page` do `TimeView`, e não a do conteúdo, por isso não há laço.
  - `DockPanel.focus-page` ganha `Classes.session="{Binding !IsPreparing}"`.
  - Em `Controls.axaml`, um estilo `DockPanel.focus-page.session` com `VerticalAlignment=Center`, declarado **antes** de `.compact DockPanel.focus-page` (o estilo de baixo vence; o celular continua `Stretch`).
- [ ] **Step 6: Render.** No modo `time`, acrescentar `RenderTime(1080, 1920)`. Rodar `dotnet run --project tools/SlimeGoals.Render -- /tmp/render time` e ler os PNGs de `time-running`, `time-waiting`, `time-confirm-end` e `time-end-linked` nos cinco tamanhos. Esperado: em 1080 × 1920, o bloco fica no meio da altura com o relógio a 192 px; em 1100 × 720 e 320 × 640, nada cortado no topo; no celular, igual a antes. Se 192 px apertar a subatividade ou os controles em algum tamanho, ajustar `FromHeight`/`ToHeight` (e o teste) e anotar na spec §4.2.
- [ ] **Step 7: Commit** `feat(app): Pomodoro centraliza e aumenta o relógio na tela alta`. Push, PR.

### Task 3: Versão 0.15.5 (`build/versao-0.15.5`, depois dos PRs 1 e 2)

- [ ] `Directory.Build.props`: versão 0.15.5 (ver como o `88a64f4 build: versão 0.15.4` fez, inclusive o `versionCode` do Android se estiver lá). Build, testes, commit `build: versão 0.15.5`, PR.

## PR 3 — `feat/cores-personalizadas`

### Task 4: `GoalColor` como RGB no Core e formato 4

**Files:**
- Modify: `src/SlimeGoals.Core/Domain/GoalColor.cs`, `src/SlimeGoals.Core/Sync/SyncCodec.cs`, `src/SlimeGoals.Core/Services/TagService.cs:14,158-165`, `src/SlimeGoals.Core/Services/RunningTimerWatcher.cs:49`, `src/SlimeGoals.Infrastructure/Data/SyncApply.cs` (chamada de `DecodeTag`)
- Test: `tests/SlimeGoals.Core.Tests/Domain/GoalColorTests.cs` (novo), `tests/SlimeGoals.Core.Tests/Sync/SyncCodecTests.cs`, `tests/SlimeGoals.Core.Tests/Services/TagServiceTests.cs`

**Interfaces:**
- Produces:
  - `public readonly record struct GoalColor(byte R, byte G, byte B)`, com `override string ToString()` → `#RRGGBB` maiúsculo.
  - Estáticas, nesta ordem em `Palette`: `Purple #B9A3F0`, `Pink #F0A3C4`, `Amber #E8B86D`, `Green #7FD1AE`, `Blue #8FB4F0`, `Cyan #7FC9D6`, `Coral #F2A391`, `Yellow #E6D47A`, `Lime #B5D67F`, `Magenta #D9A3F0`, `Sand #D6C2A3`, `Gray #B4B0C2`. `public static IReadOnlyList<GoalColor> Palette { get; }`.
  - `public static GoalColor Parse(string text)` (`FormatException`), `public static bool TryParse(string? text, out GoalColor color)`.
  - `public static GoalColor FromLegacyName(string name)`: `purple`/`pink`/`amber`/`green`, sem diferença de maiúsculas (`Purple` do codec, `purple` do banco) → a estática; o resto → `FormatException`.
  - `SyncCodec.FormatVersion = 4`; `public static Tag DecodeTag(string json, int version)`.
  - `RunningTimerWatcher.SessionColor` vira `public static readonly GoalColor`.

- [ ] **Step 1: Testes que falham.**
  - `GoalColorTests`: `Parse("#b9a3f0") == GoalColor.Purple`; `Purple.ToString() == "#B9A3F0"`; `Parse` recusa `"B9A3F0"`, `"#B9A3F"`, `"#B9A3F0FF"`, `"#GGGGGG"`, `""`; `FromLegacyName("Purple") == FromLegacyName("purple") == Purple` (e as outras três); `FromLegacyName("blue")` lança; `Palette.Count == 12`, sem repetidos, primeiras quatro = Purple, Pink, Amber, Green.
  - `SyncCodecTests`: meta e tag com `Parse("#123ABC")` fazem ida e volta no formato 4 com `"color":"#123ABC"` no JSON; JSON de meta com `"color":"Pink"` e versão 1, 2 e 3 → `Pink`; tag com `"Amber"` e versão 3 → `Amber`; `"Pink"` na versão 4 e `"#123ABC"` na versão 3 → `FormatException`; versão 5 → `FormatException`.
  - `TagServiceTests` (`PickColor`): com as 12 em uso e 13 visíveis → `Palette[13 % 12]`; com uma personalizada em uso e nenhuma da paleta → `Purple`.
- [ ] **Step 2:** roda e falha.
- [ ] **Step 3: Implementar.** `GoalColor` como acima. No codec, um `ParseColor(string? value, int version)` privado: versão ≤ 3 → `FromLegacyName`, versão 4 → `Parse`; `Encode` usa `ToString()`. `DecodeTag` chama `EnsureReadable(version)`. Atualizar o comentário de formato no topo do `SyncCodec` ("Formato 4: cor como #RRGGBB, spec Cores_barra_e_Pomodoro_v1 §5.2"). `TagService.Palette` some e usa `GoalColor.Palette`; o comentário vira `mod 12`. Em `SyncApply`, `json => SyncCodec.DecodeTag(json, envelope.Version)`.
- [ ] **Step 4:** `dotnet test --project tests/SlimeGoals.Core.Tests` passa. Os testes que usavam `GoalColor color = GoalColor.Pink` como valor padrão de parâmetro (`TagRepositoryTests.cs:17`, `SyncApplyTests.cs:59`) passam a `GoalColor? color = null` com `color ?? GoalColor.Pink`.
- [ ] **Step 5: Commit** `feat(core): cor das metas e tags como RGB e formato 4 da sincronização`.

### Task 5: Migração 011 e leitura do banco

**Files:**
- Create: `src/SlimeGoals.Infrastructure/Data/Migrations/011_colors.sql`
- Modify: `src/SlimeGoals.Infrastructure/Data/GoalRow.cs:56,89-96`, `src/SlimeGoals.Infrastructure/Data/TagRows.cs:69,78-85`
- Test: `tests/SlimeGoals.Infrastructure.Tests/Data/Migration011Tests.cs` (novo); atualizar `MigrationRunnerTests.Latest`, `Migration006Tests.cs:26`, `GoalRepositoryTests.cs:315-316` (10 → 11) e `Migration010Tests` (`MigrationRunner.Migrate(c, upTo: 10)` onde ele confere `purple`).

**Interfaces:**
- Consumes: `GoalColor.Parse`, `GoalColor.ToString()` (Task 4).

- [ ] **Step 1: Teste que falha** `Migration011Tests.Converts_the_four_keys_of_goals_and_tags`: banco em `upTo: 10`, uma meta de cada chave (`purple`, `pink`, `amber`, `green`) inserida por SQL e as três tags padrão; `Migrate(c).Should().Be(11)`; as cores viram `#B9A3F0`, `#F0A3C4`, `#E8B86D`, `#7FD1AE`, e as tags `medicamentos`/`estudos`/`tarefas` viram `#7FD1AE`/`#B9A3F0`/`#E8B86D`. Mais um: `Does_not_queue_anything` (`sync_outbox` vazia com `sync_state.enabled = 1`).
- [ ] **Step 2:** falha.
- [ ] **Step 3:** `011_colors.sql`: comentário de cabeçalho no padrão das outras e um `UPDATE … SET color = CASE color WHEN 'purple' THEN '#B9A3F0' … ELSE color END` para `goals` e outro para `tags`. `GoalRow`/`TagRows`: gravar `Color.ToString()`, ler `GoalColor.Parse(Color)` (a `FormatException` já é a de "valor inválido no banco").
- [ ] **Step 4:** `dotnet test --project tests/SlimeGoals.Infrastructure.Tests` passa (inclui `SyncApplyTests`, `ConvergenceTests` e as Tags).
- [ ] **Step 5: Commit** `feat(infra): migração das cores para RGB`.

### Task 6: Tons na tela e o seletor com a cor personalizada

**Files:**
- Create: `src/SlimeGoals.App/Converters/GoalColorTones.cs`, `src/SlimeGoals.App/ViewModels/ColorChoiceViewModel.cs`, `src/SlimeGoals.App/Views/ColorChoice.axaml` (+ `.axaml.cs`)
- Modify: `Directory.Packages.props` (`Avalonia.Controls.ColorPicker` com `$(AvaloniaVersion)`), `src/SlimeGoals.App/SlimeGoals.App.csproj`, `src/SlimeGoals.App/App.axaml` e `tools/SlimeGoals.Render/RenderApp.cs` (incluir `avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml` depois do `FluentTheme`), `src/SlimeGoals.App/About/LicenseCatalog.cs` (o pacote novo com `MIT-Avalonia.txt`, se o catálogo lista pacote a pacote), `src/SlimeGoals.App/Converters/GoalColorToBrushConverter.cs`, `src/SlimeGoals.App/Converters/TagChipBrushConverter.cs`, `src/SlimeGoals.App/Styles/Theme.axaml` (sai `GoalPurpleBg`…`GoalGreenFg`; entra `FocusBreak` = `#7FD1AE`), `src/SlimeGoals.App/Styles/Controls.axaml` (`focus-digits.break` usa `FocusBreak`; o estilo `color-picker` dá lugar ao do `ColorChoice`), `src/SlimeGoals.App/ViewModels/OptionViewModels.cs:24`, `GoalEditViewModel.cs:56-59,85,108,189,309,339`, `TagsSettingsViewModel.cs:81-83,206-262`, `GoalEditView.axaml:144-158`, `TagsSettingsView.axaml:52-90`, e o Android se ele tiver lista própria de pacotes (`SlimeGoals.Android.slnx` precisa compilar)
- Test: `tests/SlimeGoals.App.Tests/Converters/GoalColorTonesTests.cs`, `tests/SlimeGoals.App.Tests/ViewModels/ColorChoiceViewModelTests.cs`, `GoalEditViewModelTests.cs`, `TagsSettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `GoalColor`, `GoalColor.Palette`, as estáticas (Task 4).
- Produces:
  - `public static class GoalColorTones`: `GoalColor Background(GoalColor color)` (HSL: matiz igual, saturação `min(0.33, s)`, luminosidade `0.18`, com `Avalonia.Media.HslColor`), `GoalColor Legible(GoalColor color)` (HSV: valor no mínimo `0.70`, matiz e saturação iguais), `string NameOf(GoalColor color)` (Roxo, Rosa, Âmbar, Verde, Azul, Ciano, Coral, Amarelo, Lima, Magenta, Areia, Cinza; fora da paleta, "Personalizada"), `IBrush Brush(GoalColor color)` (cache por cor).
  - `GoalColorToBrushConverter`: `"Fg"` → `Brush(color)`, `"Bg"` → `Brush(Background(color))`. Mesmo contrato de hoje.
  - `public sealed record ColorOption(GoalColor Color, string Name)` fica; ganha `public static IReadOnlyList<ColorOption> Palette` a partir de `GoalColor.Palette` e `NameOf`.
  - `public sealed partial class ColorChoiceViewModel(GoalColor initial, Action<GoalColor>? onChosen = null)`: `IReadOnlyList<ColorOption> Options`; `[ObservableProperty] GoalColor Selected`; `bool IsCustom` (Selected fora da paleta); `[ObservableProperty] bool IsCustomOpen`; `[ObservableProperty] GoalColor Draft`; `PickCommand(ColorOption)` (seleciona, fecha o painel, chama `onChosen`); `OpenCustomCommand` (`Draft = Selected`, abre); `ConfirmCustomCommand` (`Selected = Legible(Draft)`, fecha, chama `onChosen`); `CancelCustomCommand` (fecha).
  - `GoalEditViewModel.ColorChoice` (`ColorChoiceViewModel`) substitui `Colors` e `SelectedColor`; o salvar usa `ColorChoice.Selected`; `nameof(SelectedColor)` sai de `Inputs`.
  - `TagRowViewModel.ColorChoice` (criado com a cor da tag e `onChosen` = gravar), shown when `IsPickingColor`; `PickColorAsync(GoalColor)` continua sendo quem grava e fecha.

- [ ] **Step 1: Testes que falham.**
  - `GoalColorTonesTests`: `Background` das quatro antigas fica a no máximo 12 por canal de `#2A2145`, `#3A2133`, `#382E1A`, `#1E3B33`; `Background(Parse("#B4B4B4"))` tem `R == G == B`; `Legible(Parse("#101010"))` tem valor HSV ≥ 0,70 (±0,01); `Legible(Purple) == Purple`; `NameOf(Sand) == "Areia"`, `NameOf(Parse("#123456")) == "Personalizada"`.
  - `ColorChoiceViewModelTests`: inicial `Pink` → `IsCustom == false`; inicial `#123ABC` → `IsCustom == true`; `OpenCustom` + `Draft = #101010` + `ConfirmCustom` → `Selected == Legible(#101010)`, `IsCustomOpen == false`, `onChosen` chamado uma vez com essa cor; `CancelCustom` não muda `Selected` nem chama `onChosen`; `Pick(Palette[5])` chama `onChosen` com `Cyan`; `Draft` igual a `Blue` confirmado → `IsCustom == false`.
  - `GoalEditViewModelTests`: meta existente com `#123ABC` abre com `ColorChoice.IsCustom` e `Selected == #123ABC`; salvar sem mexer grava `#123ABC`; escolher `Lime` e salvar grava `Lime`. Ajustar os testes que usavam `Colors`/`SelectedColor`.
  - `TagsSettingsViewModelTests`: `ConfirmCustom` no `ColorChoice` de uma linha chama `ChangeColorAsync` com a cor e fecha `IsPickingColor`.
- [ ] **Step 2:** roda e falha.
- [ ] **Step 3: Implementar** `GoalColorTones`, os conversores, `ColorChoiceViewModel` e a troca nos dois ViewModels.
- [ ] **Step 4:** `dotnet test --project tests/SlimeGoals.App.Tests` passa.
- [ ] **Step 5: View `ColorChoice`** (UserControl, `x:DataType="vm:ColorChoiceViewModel"`):
  - `ItemsControl` das 12 com `WrapPanel` (`ItemSpacing`/`LineSpacing` 8), cada uma um `Button.ghost.icon` com `Ellipse` 28 px, anel de selecionada como o estilo `color-picker` de hoje (anel `PrimarySoft`), `ToolTip.Tip` e `AutomationProperties.Name` = nome.
  - 13ª: `Button` "Personalizada" com o anel do espectro (`ConicGradientBrush` de matizes); com `IsCustom`, a `Ellipse` mostra `Selected` e ganha o anel de selecionada.
  - Painel (`Border.inline-panel`, visível com `IsCustomOpen`): `ColorView` com `ColorSpectrumShape="Ring"`, `IsAlphaEnabled/IsAlphaVisible="False"`, `IsColorPaletteVisible="False"`, `IsColorModelVisible="False"`, `IsColorComponentsVisible="False"`, `IsHexInputVisible="True"`, `MinValue="70"`, `Color` ligado em `Draft` por um conversor `GoalColor ↔ Color` (o `ConvertBack` descarta o alfa). Os botões "Cancelar" e "Pronto" (`UniformGrid` como nos outros painéis).
  - `GoalEditView.axaml` troca o `ListBox.color-picker` por `<views:ColorChoice DataContext="{Binding ColorChoice}" />`; `TagsSettingsView.axaml` troca o `ItemsControl` das quatro cores por `<views:ColorChoice DataContext="{Binding ColorChoice}" IsVisible="{Binding IsPickingColor}" />`.
- [ ] **Step 6: Render e Sample.** `Sample.cs`: "Treino" fica com `GoalColor.Parse("#5FB0E8")` (personalizada) e uma tag com `Coral`. Na cena que mostra a edição da meta (`Program.cs` ~761) e na de Configurações › Tags, uma captura extra com `OpenCustomCommand` executado. Rodar `all` e ler os PNGs: as quatro cores antigas iguais a antes (comparar com a `main`), 13 bolinhas quebrando a linha a 320 px, painel da roda inteiro a 320 px. Se algum tom novo destoar, ajustar o valor nas Tasks 4 e 6 e na tabela da spec §5.1.
- [ ] **Step 7: Android.** `dotnet build SlimeGoals.Android.slnx` (comando em `docs/android.md`) compila com o pacote novo. Instalar no emulador **com alvo** (`-s emulator-…`), abrir a edição de uma meta e a roda: o toque gira o anel e o "Pronto" grava.
- [ ] **Step 8: Documentos.** `specs/Planejamento_v3.md` §11: abaixo da tabela, "Paleta ampliada e cor personalizada: ver `Cores_barra_e_Pomodoro_v1.md` §5". `docs/` e `README.md`: atualizar onde falarem de "quatro cores", se houver (`grep -rn "cores" README.md docs`).
- [ ] **Step 9: Commit** `feat(app): doze cores e cor personalizada com roda de cores nas metas e tags`. Push, PR com aviso no corpo: "formato 4 da sincronização: atualizar o Linux e o Galaxy juntos".

### Task 7: Versão 0.16.0 (`build/versao-0.16.0`, depois do PR 3)

- [ ] `Directory.Build.props`: 0.16.0, como na Task 3. Build, testes, commit `build: versão 0.16.0`, PR. Lembrar o autor de instalar nos dois aparelhos em seguida.
