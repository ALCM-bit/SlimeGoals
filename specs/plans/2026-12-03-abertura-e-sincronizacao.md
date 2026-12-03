# Abertura e sincronização: plano de implementação

> **Para agentes:** SUB-SKILL OBRIGATÓRIO: use superpowers:subagent-driven-development (recomendado) ou superpowers:executing-plans para executar este plano tarefa por tarefa. Os passos usam caixas (`- [ ]`) para o acompanhamento.

**Objetivo:** na primeira exibição do Hoje, mostrar um esqueleto por até 1,5 s esperando a sincronização da abertura. Depois disso, mostrar os dados do aparelho com a faixa "Sincronizando…", que também aparece ao voltar ao app, e avisar quando a sincronização falha.

**Arquitetura:**
- O `SyncScheduler` (Core) avisa quando uma sequência de ciclos começa e termina.
- O `SyncCoordinator` (Sync) traduz isso na atividade da conta (`Starting`, `Idle`, `Running`), exposta pela `ISyncAccount`.
- O `TodayPageViewModel` decide entre esqueleto, dados e faixa, com o `TimeProvider` injetado. A View só liga os estados.
- Os heads avisam a volta ao app: o Android pelo `MainActivity`, o Linux por um serviço novo que observa a janela.

**Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, xUnit v3, AwesomeAssertions, `FakeTimeProvider`, Avalonia.Headless.

**Spec:** `specs/Abertura_e_sincronizacao_v1.md`. Leia antes de cada tarefa.

## Restrições globais

- `TreatWarningsAsErrors` ligado: um aviso quebra o build. Rode `dotnet format whitespace SlimeGoals.slnx` antes de cada commit.
- TDD: cada comportamento novo começa por um teste que falha.
- O Core não referencia UI, banco nem plataforma (há um teste de arquitetura).
- Tempos da spec:
  - limite da abertura: **1,5 s**, contado da primeira exibição do Hoje;
  - limiar da volta: **0,5 s**, contado do começo do ciclo;
  - aviso de falha: **~4 s**;
  - esmaecimento do esqueleto: **~200 ms**.
- Textos exatos: `Sincronizando…` (com reticências de um caractere), `Não deu para sincronizar agora`, `Carregando` (nome do esqueleto para leitores de tela).
- Commits em português, Conventional Commits, com escopo por camada (`core`, `sync`, `app`, `android`, `desktop`, `specs`, `plans`).
- A versão **não** muda aqui. A 0.18.0 vem num PR `build/versao-0.18.0` próprio.

## Foco da revisão

1. **Conta presa iniciando** (cofre esperando o diálogo do chaveiro): o esqueleto sai aos 1,5 s mesmo sem nenhum `ActivityChanged`. Teste na Tarefa 4.
2. **Evento de ciclo chegando de outra thread durante a carga:** o estado só muda na thread da interface, e uma carga antiga não substitui a nova. Teste na Tarefa 4 (ciclo termina com uma carga em andamento).
3. **Volta ao app com o Hoje ainda no esqueleto** (Linux aberto pela bandeja logo depois do autostart): `AppReturned` não liga a faixa por cima do esqueleto. Teste na Tarefa 5.
4. **Falha seguida de sucesso:** um ciclo bom durante o aviso de falha apaga o aviso. O temporizador antigo não pode esconder uma faixa "Sincronizando…" nova. Teste na Tarefa 5.
5. **Página sem conta entrando transparente:** o esmaecimento só roda se o esqueleto chegou à tela. Teste na Tarefa 6.
6. **Sair da conta com um ciclo rodando:** o agendador para e a sequência termina com `Result = null`. A faixa some sem mostrar o aviso de falha. Testes nas Tarefas 1 e 5.

---

### Tarefa 1: o agendador avisa o começo e o fim de uma sequência de ciclos

**Arquivos:**
- Modificar: `src/SlimeGoals.Core/Sync/SyncScheduler.cs`
- Teste: `tests/SlimeGoals.Core.Tests/Sync/SyncSchedulerTests.cs`

**Interfaces:**
- Produz, em `SlimeGoals.Core.Sync` (no mesmo arquivo do agendador):
  - `public sealed record SyncRunning(bool IsRunning, SyncCycleResult? Result);`
  - `SyncScheduler.IsRunning` (`bool`);
  - `event EventHandler<SyncRunning>? SyncScheduler.RunningChanged`.
- `IsRunning = true` sai quando o laço do `RunAsync` começa a primeira rodada. `IsRunning = false` sai quando o laço termina sem rodada imediata, com o resultado da última rodada (`null` se ela foi cancelada ou se o agendador parou).
- Rodadas encadeadas (`_rerunDelay == TimeSpan.Zero`) não geram avisos no meio. O evento é disparado fora do `_lock`.

- [ ] **Passo 1: testes que falham**, em `SyncSchedulerTests`. Guarde os eventos numa lista `List<SyncRunning>`.
  - `Start_reports_running_then_idle_with_the_result`: com `_results` = `[Failed]`, `Start()` gera `[(true, null), (false, Failed)]`, e `IsRunning` fica falso.
  - `RequestNow_during_a_cycle_reports_one_sequence`: `_override` segura o primeiro ciclo numa `TaskCompletionSource`. Com ele rodando, `RequestNow()` e depois solta. O resultado: `_runs == 2`, e os eventos são exatamente `[(true, null), (false, Done)]`.
  - `Stop_during_a_cycle_reports_idle_without_result`: segura o ciclo, chama `Stop()`, e o `_override` devolve cancelado. O último evento é `(false, null)`.
  - `Background_cycles_also_report`: depois do primeiro ciclo, `_time.Advance(SyncScheduler.Period)` gera mais um par `(true, null)`, `(false, Done)`. É o ViewModel que filtra os ciclos de fundo, não o agendador.
- [ ] **Passo 2:** `dotnet test --project tests/SlimeGoals.Core.Tests --filter-class '*SyncSchedulerTests'`. Esperado: FALHA de compilação (`RunningChanged` não existe).
- [ ] **Passo 3:** implemente no `RunAsync`. Ligue um `IsRunning` (campo protegido pelo `_lock`) ao entrar na primeira rodada. Em todo caminho de saída do laço, inclusive `if (!_started) return;`, desligue e dispare `(false, result)` depois de soltar o lock.
- [ ] **Passo 4:** rode de novo. Esperado: PASSA, e os testes antigos do agendador também.
- [ ] **Passo 5:** `git commit -m "feat(core): agendador avisa o começo e o fim de cada sequência de ciclos"`

### Tarefa 2: a conta expõe a atividade da sincronização

**Arquivos:**
- Modificar: `src/SlimeGoals.Sync/ISyncAccount.cs`, `src/SlimeGoals.Sync/SyncCoordinator.cs`
- Modificar os falsos: `tests/SlimeGoals.App.Tests/Account/FakeSyncAccount.cs`, `tools/SlimeGoals.Render/Sample.cs` (`SampleAccount`)
- Teste: `tests/SlimeGoals.Server.Tests/Account/SyncCoordinatorTests.cs` (sobe PostgreSQL: o Docker precisa estar rodando)

**Interfaces:**
- Consome: `SyncRunning` e `SyncScheduler.RunningChanged` (Tarefa 1).
- Produz, em `SlimeGoals.Sync`:
  - `public enum SyncActivity { Starting, Idle, Running }`
  - `public sealed record SyncActivityChange(SyncActivity Activity, SyncCycleResult? Result);`
  - Na `ISyncAccount`: `SyncActivity Activity { get; }` e `event EventHandler<SyncActivityChange>? ActivityChanged;`. O doc diz: "em qualquer thread; `Result` só no fim de uma sequência".
- No `FakeSyncAccount`:
  - `Activity` com set público, começando em `Idle`;
  - `void RaiseActivity(SyncActivity activity, SyncCycleResult? result = null)`, que atualiza `Activity` e dispara o evento;
  - `int SyncNowCalls`, incrementado por `SyncNow()`.
- No `SampleAccount`: `Activity` com set público (padrão `Idle`) e `void RaiseActivity(SyncActivity, SyncCycleResult?)`.

Regras do `SyncCoordinator`:
- `_activity` (volátil) começa em `Starting`.
- `StartRun` assina o `RunningChanged` do agendador novo **antes** do `scheduler.Start()`: `true` vira `Running`, e `false` vira `Idle` com o resultado.
- No fim do `StartAsync`, se `_activity` ainda for `Starting`, passa a `Idle` e dispara `(Idle, null)`. É o caso de abrir sem ciclo: sem conta, cofre fechado, sessão ilegível, app não confiável.
- O `ActivityChanged` é disparado fora do portão `_ops`, isolando cada assinante como o `RaiseStatusChanged`.

- [ ] **Passo 1: testes que falham** em `SyncCoordinatorTests`. Use o padrão `WaitUntilAsync` do arquivo para esperar eventos.
  - `Activity_starts_as_Starting_and_goes_Idle_without_session`: um `NewDevice()` recém-criado tem `Activity == Starting`. Depois do `StartAsync()`, fica em `Idle`, e houve um único evento `(Idle, null)`.
  - `Activity_reports_the_opening_cycle`: depois de `SignUpAsync` e `StopAsync`, `ReplaceAccountAsync` e `StartAsync`. Os eventos são `Running` e depois `(Idle, Done)`.
  - `Locked_vault_goes_Idle_without_a_cycle`: com o cofre travado (como em `Start_with_locked_vault_is_VaultLocked_and_retry_recovers`), `Activity` termina em `Idle` sem nenhum `Running`.
- [ ] **Passo 2:** `dotnet test --project tests/SlimeGoals.Server.Tests --filter-class '*SyncCoordinatorTests'`. Esperado: FALHA de compilação.
- [ ] **Passo 3:** implemente na interface, no coordenador e nos dois falsos.
- [ ] **Passo 4:** rode de novo e depois `dotnet build SlimeGoals.slnx`. Esperado: PASSA e 0 avisos.
- [ ] **Passo 5:** `git commit -m "feat(sync): conta expõe se a sincronização está iniciando, parada ou rodando"`

### Tarefa 3: as páginas só mostram "vazio" depois da primeira leitura

**Arquivos:**
- Modificar: `src/SlimeGoals.App/ViewModels/TodayPageViewModel.cs`, `GoalsPageViewModel.cs`, `ReportsPageViewModel.cs`
- Teste: `tests/SlimeGoals.App.Tests/ViewModels/TodayPageViewModelTests.cs`, `GoalsPageViewModelTests.cs`, `ReportsPageViewModelTests.cs`

**Interfaces:**
- Produz: `public bool HasLoaded { get; }` nas três páginas, com notificação. Fica verdadeiro no fim da primeira `LoadAsync`, com ou sem erro, e não volta a falso.
- `IsEmpty => HasLoaded && <coleção>.Count == 0`.
- No Hoje, `ViewEmptyMessage` devolve `null` enquanto `!HasLoaded`.

- [ ] **Passo 1: testes que falham**, um por página: `Empty_message_waits_for_the_first_load`.
  - Crie a página sem chamar `LoadCommand`. Então `IsEmpty.Should().BeFalse()` e, no Hoje, `HasViewEmptyMessage.Should().BeFalse()`.
  - Depois de `await page.LoadCommand.ExecuteAsync(null)` com repositório vazio: `IsEmpty.Should().BeTrue()`.
- [ ] **Passo 2:** `dotnet test --project tests/SlimeGoals.App.Tests --filter-method '*Empty_message_waits_for_the_first_load'`. Esperado: FALHA.
- [ ] **Passo 3:** implemente. Notifique `IsEmpty` (e, no Hoje, `ViewEmptyMessage`/`HasViewEmptyMessage`) quando `HasLoaded` mudar.
- [ ] **Passo 4:** rode a classe de cada página. Esperado: PASSA.
- [ ] **Passo 5:** `git commit -m "fix(app): mensagem de vazio só depois da primeira leitura da página"`

### Tarefa 4: o Hoje espera a sincronização da abertura com o esqueleto

**Arquivos:**
- Criar: `src/SlimeGoals.App/ViewModels/TodaySyncTiming.cs`
- Modificar: `src/SlimeGoals.App/ViewModels/TodayPageViewModel.cs`
- Teste: `tests/SlimeGoals.App.Tests/ViewModels/TodayOpeningTests.cs` (novo; arme o Hoje como em `TodayPageViewModelTests`, com `FakeSyncAccount` e `FakeTimeProvider`)

**Interfaces:**
- Consome: `SyncActivity`, `SyncActivityChange`, `ISyncAccount.Activity`/`ActivityChanged` e `FakeSyncAccount.RaiseActivity` (Tarefa 2); `HasLoaded` (Tarefa 3).
- Produz:
  - `public static class TodaySyncTiming` com `OpeningLimit = 1,5 s`, `ReturnThreshold = 0,5 s`, `FailureNotice = 4 s`, `ReturnWindow = 2 s` e `SkeletonFade = 200 ms`.
  - No `TodayPageViewModel`:
    - `public bool IsSkeleton { get; }` (observável), verdadeiro desde a criação;
    - `public void Shown()`, chamado pela View a cada `Loaded`, mas só a primeira chamada conta;
    - `public enum TodaySyncBanner { Hidden, Syncing, Failed }` e a propriedade observável `SyncBanner`;
    - as propriedades derivadas `HasSyncBanner`, `IsSyncFailed` e `SyncBannerText` (`"Sincronizando…"` ou `"Não deu para sincronizar agora"`).

Regras (spec §4, "A primeira exibição do Hoje"):
- No primeiro `Shown()`, o Hoje espera se `account is not null && account.Activity != Idle`, e arma o limite (`OpeningLimit`) pelo `time`.
- O esqueleto sai quando `Shown && HasLoaded && !esperando`.
- Fim da sequência dentro do limite: deixa de esperar, cancela o limite, roda `await LoadCommand.ExecuteAsync(null)` e só então tira o esqueleto. Se o resultado for `Failed`, liga o aviso de falha (a regra do aviso está na Tarefa 5).
- No limite, com a conta ainda em `Starting` ou `Running`: deixa de esperar e liga `SyncBanner = Syncing`. O esqueleto sai assim que houver dados.
- O `ActivityChanged` volta à thread da interface por `OnUi`, como o `StatusChanged`. Assine junto com as outras assinaturas do primeiro `LoadAsync`.

- [ ] **Passo 1: testes que falham.**
  - `Without_account_skeleton_leaves_after_the_first_load`: sem conta, depois de `LoadCommand` e `Shown()`, `IsSkeleton` é falso.
  - `Skeleton_waits_until_shown`: com a carga feita e sem `Shown()`, `IsSkeleton` continua verdadeiro. É o `--background` do Linux.
  - `Idle_account_does_not_wait`: com `Activity = Idle`, o esqueleto sai depois de carga e `Shown()`.
  - `Fast_cycle_shows_fresh_data_without_banner`:
    - `Activity = Running`, carga feita, `Shown()`.
    - Depois de `Time.Advance(1 s)`, `IsSkeleton` continua verdadeiro.
    - Uma meta ganha um registro no repositório e então `RaiseActivity(Idle, Done)`.
    - Esperado: `IsSkeleton` falso, o cartão já mostra o registro novo e `SyncBanner == Hidden`.
  - `Slow_cycle_shows_device_data_with_banner_at_the_limit`: com `Running`, depois de `Advance(OpeningLimit)`, `IsSkeleton` é falso e `SyncBanner == Syncing`. Depois de `RaiseActivity(Idle, Done)`, `SyncBanner == Hidden`.
  - `Stuck_starting_account_leaves_skeleton_at_the_limit`: com `Activity = Starting` e nenhum evento, `Advance(OpeningLimit)` deixa `IsSkeleton` falso e `SyncBanner == Syncing`. Depois de `RaiseActivity(Idle, null)`, `Hidden`.
  - `Cycle_ending_during_a_load_keeps_the_newest_data`: com uma carga em andamento (repositório segurado por `TaskCompletionSource`, se o falso deixar; senão, `RaiseActivity` no meio de `LoadCommand.ExecuteAsync` não aguardado), o cartão final mostra o dado gravado antes do `Idle`.
  - `Second_Shown_does_nothing`: depois de `Ready`, `Shown()` de novo com `Activity = Running` não volta ao esqueleto.
  - `Reload_and_view_switch_never_show_the_skeleton`: depois de `Ready`, `LoadCommand` e a troca de vista (`ShowCompleted = true`) deixam `IsSkeleton` falso.
- [ ] **Passo 2:** `dotnet test --project tests/SlimeGoals.App.Tests --filter-class '*TodayOpeningTests'`. Esperado: FALHA de compilação.
- [ ] **Passo 3:** implemente `TodaySyncTiming` e a lógica acima. Use `time.CreateTimer` para o limite e descarte o temporizador ao sair da espera.
- [ ] **Passo 4:** rode a classe nova e `TodayPageViewModelTests`. Esperado: PASSA.
- [ ] **Passo 5:** `git commit -m "feat(app): Hoje espera a sincronização da abertura por até 1,5 s"`

### Tarefa 5: a faixa na volta ao app e o aviso de falha

**Arquivos:**
- Modificar: `src/SlimeGoals.App/ViewModels/PageViewModel.cs`, `ShellViewModel.cs`, `TodayPageViewModel.cs`
- Teste: `tests/SlimeGoals.App.Tests/ViewModels/TodayOpeningTests.cs` e `tests/SlimeGoals.App.Tests/ShellViewModelTests.cs`

**Interfaces:**
- Consome: a Tarefa 4 inteira.
- Produz:
  - `public virtual void AppReturned() { }` em `PageViewModel`, documentado como "o app voltou de verdade: Android, retomada que dura; desktop, janela que passou de escondida a visível";
  - `public void AppReturned() => CurrentPage.AppReturned();` em `ShellViewModel`;
  - o override no Hoje.

Regras (spec §4, "A faixa" e "Voltar ao app"). O Hoje guarda o começo da sequência atual (`time.GetUtcNow()` no `Running`) e o fim da última (instante e resultado).
- **`AppReturned()` com `IsSkeleton`:** não faz nada.
- **`AppReturned()` com `Activity == Running`:**
  - se a sequência começou há `ReturnThreshold` ou mais: `Syncing` agora;
  - senão, arma um temporizador para o tempo que falta e, se ela ainda estiver rodando quando ele vencer, `Syncing`.
- **`AppReturned()` sem ciclo rodando:**
  - se a última sequência terminou com `Failed` há menos de `ReturnWindow`: aviso de falha. É o caso do Android, que avisa a volta ~1 s depois do `SyncNow`;
  - senão, observa por `ReturnWindow`: uma sequência que comece nesse prazo é a da volta e segue a regra de cima.
- **Fim da sequência que a faixa ou a volta acompanham:**
  - `Failed`: aviso de falha, mesmo que a faixa ainda não estivesse na tela;
  - qualquer outro resultado: `Hidden`.
- **Aviso de falha:** `SyncBanner = Failed` e, depois de `FailureNotice`, `Hidden`. Um `Running` novo durante o aviso cancela esse temporizador.
- **Ciclos de fundo** (nem da abertura nem da volta) nunca mexem na faixa.

- [ ] **Passo 1: testes que falham** (a partir de `Ready`, com `Activity = Idle`).
  - `Background_cycle_shows_no_banner`: `RaiseActivity(Running)`, `Advance(10 s)` e `RaiseActivity(Idle, Done)`. `SyncBanner` fica `Hidden` o tempo todo.
  - `Background_failure_shows_no_banner`: o mesmo, mas terminando em `Failed`.
  - `Return_with_short_cycle_shows_no_banner`: `AppReturned()`, `RaiseActivity(Running)`, `Advance(0,4 s)` e `RaiseActivity(Idle, Done)`. Fica `Hidden`.
  - `Return_with_long_cycle_shows_banner_after_half_a_second`: `AppReturned()` e `Running`. Aos 0,4 s está `Hidden`; aos 0,5 s, `Syncing`. Depois de `Idle, Done`, `Hidden`.
  - `Return_during_a_long_running_cycle_shows_banner_at_once`: `Running`, `Advance(1 s)` e `AppReturned()`. Fica `Syncing` imediatamente.
  - `Fast_failure_after_return_shows_notice`: `AppReturned()`, `Running`, `Advance(0,2 s)` e `Idle, Failed`. Fica `Failed`; depois de `Advance(FailureNotice)`, `Hidden`.
  - `Failure_just_before_return_shows_notice`: `Running`, `Idle, Failed`, `Advance(1 s)` e `AppReturned()`. Fica `Failed`.
  - `Opening_fast_failure_shows_notice`: na abertura com `Running`, `Idle, Failed` antes do limite. O esqueleto sai e o aviso aparece.
  - `New_cycle_during_notice_cancels_its_timer`: com o aviso na tela, `AppReturned()`, `Running` e `Advance(ReturnThreshold)`. Fica `Syncing`; depois de `Advance(FailureNotice)`, continua `Syncing`.
  - `Stop_during_banner_hides_without_notice`: com `Syncing`, `RaiseActivity(Idle, null)`. Fica `Hidden`.
  - `Unauthorized_hides_banner`: com `Syncing`, `Idle, Unauthorized`. Fica `Hidden`.
  - `Return_while_skeleton_does_nothing`: no esqueleto (sem `Shown`), `AppReturned()` e `Running`. Fica `Hidden`.
  - Em `ShellViewModelTests`: `AppReturned_reaches_only_the_current_page`, com uma página falsa que conta as chamadas.
- [ ] **Passo 2:** `dotnet test --project tests/SlimeGoals.App.Tests --filter-class '*TodayOpeningTests'`. Esperado: FALHA.
- [ ] **Passo 3:** implemente. Use um "dono" por temporizador (limiar, aviso e janela da volta) e descarte o anterior ao armar outro.
- [ ] **Passo 4:** rode as classes `*TodayOpeningTests`, `*TodayPageViewModelTests` e `*ShellViewModelTests`. Esperado: PASSA.
- [ ] **Passo 5:** `git commit -m "feat(app): faixa de sincronização na volta ao app e aviso de falha"`

### Tarefa 6: o esqueleto e a faixa na tela

**Arquivos:**
- Criar: `src/SlimeGoals.App/Views/TodaySkeleton.axaml` e `.axaml.cs`
- Modificar: `src/SlimeGoals.App/Views/TodayView.axaml` e `.axaml.cs`, `src/SlimeGoals.App/Styles/Controls.axaml` (estilos `sk` e `sync-band`, se não ficarem no próprio controle)
- Modificar: `tools/SlimeGoals.Render/Program.cs` (modo novo `loading`), `tools/SlimeGoals.Render/README.md`, `docs/desenvolvimento.md` (lista de modos da Render)
- Teste: `tests/SlimeGoals.App.Tests/Views/TodaySkeletonViewTests.cs` (novo; use o `TodayViewHarness`)

**Interfaces:**
- Consome: `IsSkeleton`, `Shown()`, `SyncBanner`, `HasSyncBanner`, `IsSyncFailed` e `SyncBannerText` (Tarefas 4 e 5).

Decisões:
- **Chamada de `Shown()`:** o `TodayView` chama `page.Shown()` no `OnLoaded`.
- **Onde fica o esqueleto:** o `TodaySkeleton` ocupa o lugar do `PageGrid`, que fica escondido enquanto `IsSkeleton`. Cabeçalho ("Hoje" e sino) e navegação ficam de verdade.
- **Blocos por forma**, lida das classes `phone`/`top`/`side` do `PageRoot`, com as mesmas colunas que o `ApplyLayout` põe:
  - phone: cartão da notificação, destaque, três quadros, linha do título, três cartões;
  - top: destaque e quadros lado a lado (`2*,3*`), título, três linhas;
  - side: lista de três linhas à esquerda e, na coluna de 320, destaque, quadros e "Esta semana".
- **Acessibilidade:** `AutomationProperties.Name="Carregando"` no `TodaySkeleton` e `AutomationProperties.AccessibilityView="Raw"` nos blocos.
- **Troca do esqueleto pelos dados:** opacidade com `DoubleTransition` de `TodaySyncTiming.SkeletonFade`, mas só se o esqueleto chegou a ser desenhado. Sem conta, ele sai no mesmo quadro em que entraria, e a página aparece direto com opacidade 1. Senão, a Render e os testes capturariam a página no meio do esmaecimento.
- **A faixa:**
  - um `Border` com classe `sync-band` no alto do `StackPanel.today-main`, antes do `warning-band`, com spinner (arco girando) e `SyncBannerText`;
  - `Classes.failed="{Binding IsSyncFailed}"` dá a cor de aviso e esconde o spinner;
  - a altura entra e sai com o `CollapseDecorator` do #125 (`Openness` ligado a `HasSyncBanner`) ou com uma transição equivalente;
  - `AutomationProperties.LiveSetting="Polite"` no texto.
- **Brilho do esqueleto:** a forma fica com quem constrói (spec §6). Confira na Render que ele se mexe e que os blocos aparecem no fundo escuro.

- [ ] **Passo 1: testes que falham.**
  - `Skeleton_covers_the_page_until_ready(width)` em 360, 900 e 1440: com `Activity = Running` numa conta falsa, o `TodaySkeleton` está visível e o `PageGrid` não. Depois de `RaiseActivity(Idle, Done)` e da carga, o contrário.
  - `Skeleton_follows_the_layout(width)`: em 1440, o esqueleto tem duas colunas e a da direita mede 320.
  - `Sync_band_shows_text_and_failed_state`: com `SyncBanner = Syncing`, o texto da faixa é `Sincronizando…`; com `Failed`, a faixa tem a classe `failed` e o texto `Não deu para sincronizar agora`.
  - `Skeleton_is_named_for_screen_readers`.
  - `Without_account_page_shows_at_full_opacity(width)` em 360 e 1440: logo depois do `TodayViewHarness.Show`, sem conta, o `PageGrid` tem `Opacity == 1` e nenhuma transição em curso.

  O `TodayViewHarness.Show` hoje cria o Hoje sem conta: dê a ele um parâmetro opcional `FakeSyncAccount? account`, repassado ao `NewPage`.
- [ ] **Passo 2:** `dotnet test --project tests/SlimeGoals.App.Tests --filter-class '*TodaySkeletonViewTests'`. Esperado: FALHA.
- [ ] **Passo 3:** implemente as Views e o modo `loading` da Render. O modo grava:
  - `today-skeleton-{360,900,1440}.png`: `SampleAccount.Activity = Running`, captura logo depois do `Pump`;
  - `today-sync-{360,1440}.png`: o mesmo, esperando 1,6 s de relógio real e dando `Pump`;
  - `today-sync-failed-{360,1440}.png`: depois de `RaiseActivity(Idle, Failed)`.
- [ ] **Passo 4:** rode os testes e, em seguida, a Render:
  - `dotnet run --project tools/SlimeGoals.Render -- <scratchpad>/render loading`;
  - leia os PNGs e confira: blocos no lugar dos elementos em cada forma, faixa sem cortar o texto a 360, cor de aviso na falha;
  - rode também `phone` e `wide` e confira que as telas de sempre não mudaram (sem esqueleto preso).
- [ ] **Passo 5:** `git commit -m "feat(app): esqueleto e faixa de sincronização no Hoje"`

### Tarefa 7: os heads avisam a volta ao app

**Arquivos:**
- Criar: `src/SlimeGoals.App/Hosting/WindowReturnSync.cs`
- Modificar: `src/SlimeGoals.Desktop/CompositionRoot.cs` (registrar como `IAppHostedService`), `src/SlimeGoals.Android/MainActivity.cs`
- Teste: `tests/SlimeGoals.App.Tests/Hosting/WindowReturnSyncTests.cs` (novo, com um `IMainWindowPresence` falso)

**Interfaces:**
- Consome: `ISyncAccount.Activity`/`SyncNow()` e `ShellViewModel.AppReturned()`.
- Produz: `public sealed class WindowReturnSync(IMainWindowPresence presence, ISyncAccount account, ShellViewModel shell) : IAppHostedService`. Ela assina `presence.Changed` no `StartAsync` e desassina no `StopAsync`.

Regras:
- **Linux, janela de escondida para visível** (`IsOnScreen` de falso para verdadeiro):
  - se `account.Activity == Idle`, chama `account.SyncNow()`;
  - em seguida, sempre, chama `shell.AppReturned()` na thread da interface (`Dispatcher.UIThread.Post`).
  - Com um ciclo rodando ou a conta iniciando, não pede outro: evita a rodada encadeada da abertura.
- **Android:** no `MainActivity.OnResume`, dentro do bloco que já chama `ShellViewModel.Resume()` depois do `ResumeSettle`, chama também `AppReturned()`, mas só se não for a primeira retomada. Use o `_resumedBefore` lido **antes** de ele virar verdadeiro e guarde-o numa variável local capturada pelo `ContinueWith`.

- [ ] **Passo 1: testes que falham.**
  - `Shown_window_requests_a_cycle_when_idle`: presença falsa → `true`, com `Activity = Idle`. `SyncNowCalls == 1`, e uma página falsa no shell recebeu `AppReturned`.
  - `Shown_window_does_not_request_while_running`: com `Activity = Running`, `SyncNowCalls == 0`, mas `AppReturned` chegou.
  - `Hidden_window_does_nothing`: `true` → `false` não chama nada.
- [ ] **Passo 2:** `dotnet test --project tests/SlimeGoals.App.Tests --filter-class '*WindowReturnSyncTests'`. Esperado: FALHA.
- [ ] **Passo 3:** implemente e registre no Desktop. Altere o `MainActivity`.
- [ ] **Passo 4:**
  - `dotnet build SlimeGoals.slnx` e `dotnet test --solution SlimeGoals.slnx`. Esperado: 0 avisos e tudo passando.
  - `dotnet build SlimeGoals.Android.slnx`. Esperado: 0 avisos.
- [ ] **Passo 5:** `git commit -m "feat(desktop): janela aberta pela bandeja sincroniza e avisa a volta ao Hoje"` e `git commit -m "feat(android): volta ao app avisa o Hoje para a faixa de sincronização"`. Dois commits, um por escopo.

### Tarefa 8: conferência no app de verdade

- [ ] **Linux:** com a pasta de dev, rode `dotnet run --project tools/SlimeGoals.Render -- /tmp/slimegoals-dev/data seed` e abra o app como no `CLAUDE.md`. Com o servidor de dev no ar (`docker compose -f compose.yaml -f compose.dev.yaml up -d --build --wait`) e a conta ligada, confira:
  - a abertura com o esqueleto;
  - a abertura com o servidor parado (`docker compose … stop server`): aviso de falha;
  - abrir pela bandeja depois de fechar a janela.
- [ ] **Android:** no emulador, com o APK de dev (`docs/sincronizacao.md`, "No Android"), confira a abertura a frio e a volta ao app. Use `adb` sempre com alvo (`-s` ou `-e`).
- [ ] Atualize a spec, se algum tempo precisar de ajuste, e anote o ajuste como *Decisão minha* com o motivo.
