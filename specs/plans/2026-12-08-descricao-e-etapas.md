# Descrição e etapas nas metas — plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** cada meta ganha uma descrição e uma lista de etapas, as duas opcionais. Tocar num cartão de Hoje abre os detalhes da meta, e lá as etapas se marcam. As marcas valem para o período atual e voltam a zero na virada. Tudo sincroniza.

**Architecture:**
- **Etapas dentro da meta.** `Goal.Description` e `Goal.Steps` (`GoalStep(Id, Text)`) ficam em duas colunas novas de `goals`. As etapas vão numa coluna JSON. Elas viajam no conteúdo da meta, no formato 5.
- **Marca como registro próprio.** `StepCheck` fica na tabela `step_checks` e sincroniza como `SyncRecordKind.StepCheck`. O id é derivado de meta + etapa + início do período, então dois aparelhos chegam ao mesmo registro. Desmarcar grava `Checked = false`.
- **Core:** `StepCheckService` grava as marcas e responde "quais etapas estão marcadas hoje".
- **No App:**
  - `GoalDetailsViewModel` é a janela ou folha aberta pelo `TodayPageViewModel`, que também passa a hospedar o `GoalEditViewModel` para o "Editar meta";
  - a página da meta ganha a descrição e o editor de etapas (`StepEditItemViewModel`).

**Tech Stack:** .NET 10, Avalonia 12 + CommunityToolkit.Mvvm, SQLite (Microsoft.Data.Sqlite + Dapper), System.Text.Json com geração de código, xUnit v3 (MTP), AwesomeAssertions.

**Spec:** `specs/Descricao_e_etapas_v1.md`

## Global Constraints

- `TreatWarningsAsErrors`. `Trace` nunca leva a mensagem de uma exceção: use `TraceText.Types(e)`. Testes nunca tocam o banco real.
- **Limites** (`GoalValidator`):
  - `MaxDescriptionLength = 2000`;
  - `MaxSteps = 20`;
  - `MaxStepLength = 120`.
- **Normalização** (`GoalService.Normalize`):
  - descrição com `\r\n` e `\r` trocados por `\n`, depois `Trim()`; o que sobra vazio vira `""`, que limpa;
  - texto de cada etapa com `Trim()`;
  - no rascunho, `Description` nulo e `Steps` nulo **mantêm** o valor atual da meta.
- **Id derivado da marca:** UUID v5 com SHA-256 sobre UTF-8 de `"slimegoals:step-check:" + goalId.ToString("D") + ":" + stepId.ToString("D") + ":" + periodStart.ToString("yyyy-MM-dd", InvariantCulture)`. É o mesmo algoritmo de `TagIds`.
- **Início do período:** `GoalPeriod.EvaluationPeriod(goal, hoje)!.Value.Start`. Hoje é `DateOnly.FromDateTime(time.GetLocalNow().DateTime)`.
- **Datas de edição da marca:** nova, `agora`; existente, `max(agora, updated_at local + 1 ms)`.
- `SyncCodec.FormatVersion = 5`. O app lê os formatos de 1 a 5. Só o formato 5 traz descrição e etapas (`SyncCodec.CarriesGoalDetails(version) => version >= 5`).
- **Textos, exatamente assim:**
  - **erros:**
    - `A descrição deve ter até 2000 caracteres.`
    - `A etapa não pode ficar vazia.`
    - `A etapa deve ter até 120 caracteres.`
    - `Até 20 etapas por meta.`
  - **página da meta:**
    - rótulos `Descrição` e `Etapas`, cada um seguido de ` (opcional)` em cor `Muted`;
    - texto de ajuda da descrição: `O que é bom lembrar antes de começar`;
    - contador `{n} / 2000`, só com 1800 caracteres ou mais;
    - campo `Nova etapa…` e botão `Adicionar`;
    - ajuda: `Você marca as etapas ao tocar no cartão da meta. As marcas voltam a zero a cada dia.` (semanal: `a cada semana.`);
    - nomes de acessibilidade `Subir etapa {i}`, `Descer etapa {i}` e `Remover etapa {i}`.
  - **cartão:**
    - `{x} de {n} etapas` (com n = 1: `{x} de 1 etapa`);
    - só descrição: `Descrição`.
  - **detalhes:**
    - título da seção `Etapas`, contador `{x} de {n}`;
    - `Todas as etapas feitas`;
    - `Editar meta`;
    - nome de acessibilidade do ✕: `Fechar`;
    - rótulos `Lembretes`, `Dias` e `Período`;
    - resumo `{Diária|Semanal} · {texto de progresso do cartão}`, mais ` · lembrete às {HH:mm}` quando o cartão tem próximo lembrete;
    - lembretes `A cada {GoalFormatting.Interval}, {GoalFormatting.Window}`;
    - aviso `Não foi possível salvar a etapa.`
- **Visual:**
  - detalhes com no máximo 600 px de largura no layout largo; no estreito, folha presa embaixo, até 85% da altura, sem alça;
  - alvos de toque de pelo menos 44 px (linha de etapa: 48 px);
  - nada só no hover;
  - conferir com `tools/SlimeGoals.Render` a 320, 360, 412 e 1100 px.

## Review Focus

1. **Marcar no celular e desmarcar no desktop a mesma etapa, os dois sem rede.** Depois de sincronizar, os dois mostram o estado da ação mais recente. Teste de convergência na Task 4.
2. **Galaxy ainda na 0.18 edita o título** de uma meta que já tem etapas no Linux, e a edição dele vence. O Linux mantém as etapas e reenvia a meta completa. Testes na Task 4.
3. **Detalhes abertos na virada do dia** (meta diária com uma etapa marcada). Depois da recarga da virada, as etapas aparecem desmarcadas. Teste na Task 6.
4. **Tocar no "+", no "✓", no "⋯" ou no "+N" das tags** não abre os detalhes; tocar no título abre. Teste na Task 7.
5. **Editar o texto de uma etapa marcada** mantém a marca. Remover a etapa e adicionar outra com o mesmo texto começa desmarcada (id novo). Testes nas Tasks 5 e 8.

---

### Task 1: Etapas, descrição e id da marca (Core)

**Files:**
- Create:
  - `src/SlimeGoals.Core/Domain/GoalStep.cs`;
  - `src/SlimeGoals.Core/Domain/StepCheck.cs`;
  - `src/SlimeGoals.Core/Domain/DerivedIds.cs`;
  - `src/SlimeGoals.Core/Domain/StepCheckIds.cs`.
- Modify:
  - `src/SlimeGoals.Core/Domain/Goal.cs`;
  - `src/SlimeGoals.Core/Domain/GoalDraft.cs`;
  - `src/SlimeGoals.Core/Domain/TagIds.cs`: passa a usar `DerivedIds.FromText`;
  - `src/SlimeGoals.Core/Validation/GoalValidator.cs`;
  - `src/SlimeGoals.Core/Services/GoalService.cs` (`Normalize` e `Apply`).
- Test:
  - `tests/SlimeGoals.Core.Tests/Domain/StepCheckIdsTests.cs`;
  - `tests/SlimeGoals.Core.Tests/Validation/GoalValidatorTests.cs`;
  - `tests/SlimeGoals.Core.Tests/Services/GoalServiceTests.cs`.

**Interfaces:**
- Produces:
  - `sealed record GoalStep(Guid Id, string Text)`;
  - `Goal`:
    - `string? Description { get; init; }`;
    - `IReadOnlyList<GoalStep> Steps { get; init; } = []`;
  - `GoalDraft`: dois parâmetros finais, `string? Description = null` e `IReadOnlyList<GoalStep>? Steps = null`. Nulo mantém o valor atual; `""` limpa a descrição;
  - `sealed record StepCheck`: `required Guid Id`, `required Guid GoalId`, `required Guid StepId`, `required DateOnly PeriodStart`, `required bool Checked`, `required DateTimeOffset UpdatedAt`;
  - `internal static class DerivedIds { static Guid FromText(string text) }`, o algoritmo atual de `TagIds`;
  - `static class StepCheckIds { static Guid For(Guid goalId, Guid stepId, DateOnly periodStart) }`;
  - `GoalValidator`:
    - constantes `MaxDescriptionLength`, `MaxSteps` e `MaxStepLength`;
    - erros com campo `nameof(GoalDraft.Description)`, `nameof(GoalDraft.Steps)` (quantidade) e `$"Steps[{i}]"` (etapa i, base 0).

- [ ] **Step 1: Write the failing tests.**
  - `StepCheckIdsTests`:
    - `Id_is_fixed_value`: `StepCheckIds.For(Guid.Parse("0193a000-0000-7000-8000-000000000001"), Guid.Parse("0193a000-0000-7000-8000-000000000002"), new DateOnly(2026, 12, 7))` igual ao valor colado no Step 3, e `.Version == 5`;
    - `Other_period_gives_other_id`;
    - `TagIds_values_did_not_change`: os valores fixos que já existem em `TagIdsTests` continuam passando.
  - `GoalValidatorTests`:
    - `Description_over_2000_is_error` (2001 dá a mensagem; 2000 passa);
    - `Empty_step_is_error_on_its_index` (campo `Steps[1]`, `A etapa não pode ficar vazia.`);
    - `Step_over_120_is_error`;
    - `More_than_20_steps_is_error` (campo `Steps`, `Até 20 etapas por meta.`).
  - `GoalServiceTests`:
    - `Create_keeps_description_and_step_order`;
    - `Description_crlf_becomes_lf_and_is_trimmed`;
    - `Whitespace_description_clears_it`;
    - `Update_with_null_description_and_steps_keeps_them`;
    - `Update_replaces_steps_keeping_ids`.
- [ ] **Step 2: Run and see it fail.** `dotnet test --project tests/SlimeGoals.Core.Tests -- --filter-class "*StepCheckIds*" --filter-class "*GoalValidator*" --filter-class "*GoalService*"`. Expected: build error.
- [ ] **Step 3: Implement.** Mova o corpo de `TagIds.FromText` para `DerivedIds`. Rode uma vez, cole o valor fixo no teste e confira que passa.
- [ ] **Step 4: Run** `dotnet test --project tests/SlimeGoals.Core.Tests`. Expected: PASS.
- [ ] **Step 5: Commit.** `feat(core): descrição, etapas e id derivado da marca`

---

### Task 2: Migração 012, meta com etapas no banco e repositório de marcas

**Files:**
- Create:
  - `src/SlimeGoals.Infrastructure/Data/Migrations/012_steps.sql`;
  - `src/SlimeGoals.Infrastructure/Data/StepsJson.cs`;
  - `src/SlimeGoals.Infrastructure/Data/StepCheckRows.cs`;
  - `src/SlimeGoals.Infrastructure/Data/StepCheckRepository.cs`;
  - `src/SlimeGoals.Core/Abstractions/IStepCheckRepository.cs`;
  - `tests/SlimeGoals.Testing/InMemoryStepCheckRepository.cs`.
- Modify:
  - `src/SlimeGoals.Core/Sync/SyncModels.cs`: `SyncRecordKind` ganha `StepCheck`;
  - `src/SlimeGoals.Infrastructure/Data/GoalRow.cs`: `Description` e `Steps` (texto JSON);
  - `src/SlimeGoals.Infrastructure/Data/GoalRepository.cs`: `SelectColumns`, `INSERT` e `UPDATE` com `description` e `steps`;
  - `src/SlimeGoals.Infrastructure/Data/SyncOutbox.cs`:
    - `const string StepCheck = "step_check"` em `KindOf` e `NameOf`;
    - `EnqueueGoalDeletionAsync` inclui `SELECT id, 'step_check' FROM step_checks WHERE goal_id = @Id` na união e na limpeza;
  - `src/SlimeGoals.Infrastructure/Data/GoalDeletion.cs`: `DELETE FROM step_checks WHERE goal_id = @Id`;
  - `src/SlimeGoals.Infrastructure/InfrastructureServiceCollectionExtensions.cs`: `AddSingleton<IStepCheckRepository, StepCheckRepository>()`.
- Test:
  - `tests/SlimeGoals.Infrastructure.Tests/Data/Migration012Tests.cs`;
  - `GoalRepositoryTests.cs`;
  - `StepCheckRepositoryTests.cs`;
  - `GoalDeletionSqliteTests.cs`.

**Interfaces:**
- Consumes: `GoalStep`, `StepCheck` (Task 1).
- Produces:
  - `interface IStepCheckRepository`:
    - `Task<StepCheck?> GetAsync(Guid id, CancellationToken ct = default)`;
    - `Task SaveAsync(StepCheck check, CancellationToken ct = default)`: upsert por `id` e `SyncOutbox.EnqueueAsync(..., SyncOutbox.StepCheck)` na mesma transação;
    - `Task<IReadOnlyList<StepCheck>> ListAsync(IReadOnlyCollection<(Guid GoalId, DateOnly PeriodStart)> periods, CancellationToken ct = default)`: as marcas exatamente desses pares;
  - `internal static class StepCheckRows`: `Columns` (o `SELECT`), `Upsert` (o SQL) e `sealed class StepCheckRow` com `FromDomain` e `ToDomain`, para a Task 4 reusar;
  - `internal static class StepsJson`:
    - `string Write(IReadOnlyList<GoalStep> steps)`;
    - `IReadOnlyList<GoalStep> Read(string json)`.

    Usam um `JsonSerializerContext` gerado, por causa do trimming do Android. O formato é `[{"id":"…","text":"…"}]`;
  - `InMemoryStepCheckRepository`, com a mesma semântica do `ListAsync`.

- [ ] **Step 1: Write the failing tests.**
  - `Migration012Tests`:
    - `Existing_goals_get_null_description_and_empty_steps`: migrar até 11 com uma meta, migrar até 12, ler `description IS NULL` e `steps = '[]'`;
    - `Outbox_and_records_survive_and_accept_step_check`: o mesmo modelo de `Migration010Tests`, com `kind = 'step_check'` aceito e `'x'` recusado;
    - `Step_checks_unique_per_goal_step_period`.
  - `GoalRepositoryTests`:
    - `Add_and_get_roundtrip_description_and_steps_in_order`;
    - `Update_replaces_steps`.
  - `StepCheckRepositoryTests`:
    - `Save_twice_keeps_one_row`;
    - `Save_queues_when_sync_on`;
    - `List_returns_only_requested_periods`.
  - `GoalDeletionSqliteTests`: `Deleting_goal_removes_step_checks_and_queues_deletion_of_known_ones`.
- [ ] **Step 2: Run and see it fail.** `dotnet test --project tests/SlimeGoals.Infrastructure.Tests -- --filter-class "*Migration012*" --filter-class "*GoalRepository*" --filter-class "*StepCheckRepository*" --filter-class "*GoalDeletion*"`.
- [ ] **Step 3: Implement `012_steps.sql`.**
  - `ALTER TABLE goals ADD COLUMN description TEXT;`
  - `ALTER TABLE goals ADD COLUMN steps TEXT NOT NULL DEFAULT '[]';`
  - `step_checks` como na spec §4.4, mais `CREATE INDEX idx_step_checks_period ON step_checks(goal_id, period_start)`.
  - Recrie `sync_outbox` e `sync_records` copiando o bloco de `010_tags.sql`, agora com `CHECK (kind IN ('goal','checkin','tag','goal_tag','step_check'))`. Mantenha o `sqlite_sequence`, como lá.
- [ ] **Step 4: Implement** os repositórios, `GoalRow` e `StepsJson`. `Checked` vira `checked INTEGER` 0/1. A data vai em `yyyy-MM-dd`, e o instante como o `SqlText.Instant`.
- [ ] **Step 5: Run** `dotnet test --solution SlimeGoals.slnx`. Expected: PASS. `MigrationRunnerTests` também passa.
- [ ] **Step 6: Commit.** `feat(infra): migração 012, etapas na meta e tabela de marcas`

---

### Task 3: Formato 5 da sincronização (Core)

**Files:**
- Modify:
  - `src/SlimeGoals.Core/Sync/SyncCodec.cs`:
    - `FormatVersion = 5`;
    - `GoalDto` ganha `Description` e `List<StepDto>? Steps`;
    - novos `StepDto { Guid? Id; string? Text }` e `StepCheckDto`, no `SyncJsonContext`;
  - `tests/SlimeGoals.Infrastructure.Tests/Sync/SyncEngineTests.cs`: o envelope esperado passa a ter versão 5.
- Test: `tests/SlimeGoals.Core.Tests/Sync/SyncCodecTests.cs`.

**Interfaces:**
- Consumes: `StepCheckIds.For` (Task 1), `SyncRecordKind.StepCheck` (Task 2).
- Produces:
  - `static bool CarriesGoalDetails(int version) => version >= 5`;
  - `DecodeGoal(json, version)`:
    - na versão ≥ 5, lê `description` e `steps`, e `steps` ausente vira `[]`;
    - nas versões 1 a 4, devolve `Description = null` e `Steps = []`. Quem aplica decide pelo `CarriesGoalDetails`;
    - etapa sem `id` ou sem `text` lança `FormatException`;
  - `string Encode(StepCheck check)`: JSON com `goalId`, `stepId`, `periodStart` (`yyyy-MM-dd`), `checked` e `updatedAt` (`"O"`);
  - `StepCheck DecodeStepCheck(string json)`: `Id = StepCheckIds.For(...)`. Campo ausente lança `FormatException`.

- [ ] **Step 1: Write the failing tests.**
  - `Goal_with_description_and_steps_roundtrips_in_order`;
  - `Goal_format_4_decodes_without_details_and_CarriesGoalDetails_is_false`;
  - `Goal_step_without_text_is_FormatException`;
  - `StepCheck_roundtrips_with_derived_id`;
  - `StepCheck_with_bad_period_is_FormatException`;
  - `Format_6_is_unreadable`.
- [ ] **Step 2: Run and see it fail.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test --solution SlimeGoals.slnx`. Expected: PASS. O `AesGcmSyncCrypto` aceita o tipo novo pelo `Enum.IsDefined` e a versão pelo `FormatVersion`.
- [ ] **Step 5: Commit.** `feat(sync): formato 5 com descrição, etapas e marcas`

---

### Task 4: Fila, aplicação e convergência (Infrastructure)

**Files:**
- Modify:
  - `src/SlimeGoals.Infrastructure/Data/SyncLocalStore.cs`: `BuildItemAsync` monta `SyncRecordKind.StepCheck` com `StepCheckRows.Columns`, tabela `step_checks`;
  - `src/SlimeGoals.Infrastructure/Data/SyncApply.cs`:
    - `UpsertGoalAsync` grava `description` e `steps`;
    - `ApplyGoalAsync` ganha a regra do formato ≤ 4 (abaixo);
    - `ApplyStepCheckAsync`, chamado em `ApplyPageAsync` por `ApplyRecordsAsync(records, SyncOutbox.StepCheck, (_, known) => RemoveStepCheckAsync(known.RecordId), ...)`;
    - `RemoveGoalAsync` inclui os ids de `step_checks` da meta nas limpezas de `sync_outbox` e de `sync_records`;
    - `FinishFullResyncAsync` remove os `step_check` não confirmados;
  - `src/SlimeGoals.Infrastructure/Data/SyncStateRepository.cs`: `EnableAsync` enfileira `SELECT id, 'step_check', 'upsert', 0 FROM step_checks ORDER BY period_start`.
- Test:
  - `tests/SlimeGoals.Infrastructure.Tests/Data/SyncApplyTests.cs`;
  - `SyncLocalStoreOutboxTests.cs`;
  - `SyncStateRepositoryTests.cs`;
  - `tests/SlimeGoals.Infrastructure.Tests/Sync/ConvergenceTests.cs`.

**Interfaces:**
- Consumes: `SyncCodec.DecodeStepCheck`, `CarriesGoalDetails` (Task 3), `StepCheckRows` (Task 2), `ApplyNewestAsync`, `DiscardAsync`, `IsTombstonedAsync`.
- **Marca que chega:**
  1. com a meta sob marca de exclusão: `DiscardAsync(record, envelope, SyncOutbox.StepCheck)`;
  2. senão, `ApplyNewestAsync(record, envelope, deviceId, "step_checks", check.UpdatedAt, SyncOutbox.StepCheck, upsert)`. Sem chave estrangeira: a marca entra mesmo sem a meta.
  - Exclusão remota (blob nulo) de uma marca conhecida apaga a linha, a fila e o mapa, como `RemoveLinkAsync`.
- **Meta de formato 1 a 4 que vence o conflito** (o ramo `else` de `ApplyGoalAsync`):
  1. leia `description` e `steps` da linha local;
  2. se a linha existe e tem descrição ou alguma etapa, grave a meta recebida com esses dois campos e `UpdatedAt = remoto.UpdatedAt.AddMilliseconds(1)`. Em vez de tirar o upsert da fila, grave `INSERT INTO sync_outbox (record_id, kind, op, base_seq) VALUES (@Id, 'goal', 'upsert', @Seq)` com o `ReplaceOnConflict` de `SyncOutbox`;
  3. senão, siga o caminho de hoje.

- [ ] **Step 1: Write the failing tests.**
  - `SyncApplyTests`:
    - `Remote_step_check_newer_replaces_local`;
    - `Queued_local_step_check_newer_wins_and_keeps_queue`;
    - `Step_check_for_missing_goal_is_stored`;
    - `Step_check_for_tombstoned_goal_is_discarded`;
    - `Remote_goal_deletion_removes_step_checks`;
    - `Format5_goal_replaces_description_and_steps`;
    - `Format4_goal_that_wins_keeps_local_details_and_requeues`: `updated_at` = remoto + 1 ms, e a fila tem `upsert` com `base_seq` = seq do registro;
    - `Format4_goal_without_local_details_is_applied_as_today` (nada na fila);
    - `Full_resync_removes_unconfirmed_step_checks`.
  - `SyncLocalStoreOutboxTests`:
    - `Outbox_builds_step_check_item`;
    - `Goal_item_carries_description_and_steps`.
  - `SyncStateRepositoryTests`: `Enable_queues_step_checks`.
  - `ConvergenceTests`, com dois `SimulatedDevice`:
    - `Same_step_checked_on_both_devices_is_one_record`;
    - `Check_then_uncheck_on_other_device_converges_to_latest` (item 1 do Review Focus; datas pelo `TimeProvider` de cada aparelho);
    - `Goal_edit_on_A_and_step_check_on_B_both_survive`;
    - `Old_device_goal_edit_keeps_steps_everywhere` (item 2 do Review Focus): A envia uma edição de título no formato 4 com `LegacyPayload`; B, com etapas, sincroniza; as etapas continuam em B e chegam a um terceiro aparelho novo.
- [ ] **Step 2: Run and see it fail.**
- [ ] **Step 3: Implement**, seguindo `ApplyLinkAsync` e `RemoveLinkAsync`.
- [ ] **Step 4: Run** `dotnet test --solution SlimeGoals.slnx`. Expected: PASS.
- [ ] **Step 5: Commit.** `feat(sync): fila e aplicação das marcas, meta antiga sem perder etapas`

---

### Task 5: StepCheckService (Core)

**Files:**
- Create: `src/SlimeGoals.Core/Services/StepCheckService.cs`
- Modify: `src/SlimeGoals.App/Hosting/AppServiceCollectionExtensions.cs`: `services.AddSingleton<StepCheckService>()`.
- Test: `tests/SlimeGoals.Core.Tests/Services/StepCheckServiceTests.cs`

**Interfaces:**
- Consumes: `IGoalRepository`, `IStepCheckRepository` (Task 2), `StepCheckIds` (Task 1), `GoalPeriod.EvaluationPeriod`.
- Produces: `sealed class StepCheckService(IGoalRepository goals, IStepCheckRepository checks, TimeProvider time, DataChangeNotifier? changes = null)`:
  - `Task<StepCheck> SetAsync(Guid goalId, Guid stepId, bool isChecked, CancellationToken ct = default)`:
    - `GoalNotFoundException` para meta inexistente ou excluída;
    - `GoalStateException` para meta arquivada, fora do período hoje ou sem essa etapa;
    - grava pela regra de datas e chama `changes?.NotifyChanged()`;
  - `Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> CheckedTodayAsync(IReadOnlyCollection<Goal> goals, CancellationToken ct = default)`:
    - para cada meta com etapas e período hoje, os ids **das etapas que a meta ainda tem** marcados no período;
    - metas sem marca ficam fora do dicionário;
    - uma leitura `ListAsync` só;
  - `static DateOnly? PeriodStartOf(Goal goal, DateOnly date)`.

- [ ] **Step 1: Write the failing tests**, com `InMemoryGoalRepository`, `InMemoryStepCheckRepository` e `FakeTimeProvider`:
  - `Set_creates_check_with_derived_id_and_period_start`;
  - `Daily_period_start_is_today`;
  - `Weekly_period_start_is_monday`;
  - `Weekly_with_start_date_midweek_uses_start_date`;
  - `Uncheck_keeps_record_with_checked_false_and_later_updated_at`;
  - `Updated_at_is_previous_plus_1ms_when_clock_is_behind`;
  - `Checked_today_ignores_previous_period` (avança um dia na diária);
  - `Checked_today_ignores_removed_step`;
  - `Renaming_step_text_keeps_check` (item 5 do Review Focus: `GoalService.UpdateAsync` com o mesmo `GoalStep.Id` e outro texto);
  - `Set_rejects_archived_goal_unknown_step_and_goal_out_of_period`;
  - `Set_notifies_change`.
- [ ] **Step 2: Run and see it fail.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test --project tests/SlimeGoals.Core.Tests`. Expected: PASS. Rode também `ArchitectureTests` (o Core continua sem dependências).
- [ ] **Step 5: Commit.** `feat(core): serviço das marcas de etapa`

---

### Task 6: Detalhes da meta e indicador no Hoje (ViewModels)

**Files:**
- Create:
  - `src/SlimeGoals.App/ViewModels/GoalDetailsViewModel.cs`;
  - `src/SlimeGoals.App/ViewModels/GoalStepItemViewModel.cs`.
- Modify:
  - `src/SlimeGoals.App/ViewModels/TodayGoalViewModel.cs`;
  - `src/SlimeGoals.App/ViewModels/TodayPageViewModel.cs`.
- Test:
  - `tests/SlimeGoals.App.Tests/ViewModels/TodayPageViewModelTests.cs`;
  - `tests/SlimeGoals.App.Tests/ViewModels/GoalDetailsViewModelTests.cs`.

**Interfaces:**
- Consumes: `StepCheckService` (Task 5), `GoalFormatting.Interval/Window/Days/Period`.
- Produces:
  - `TodayGoalViewModel`:
    - parâmetro final opcional `IReadOnlySet<Guid>? checkedSteps = null`;
    - `IReadOnlySet<Guid> CheckedSteps`;
    - `bool HasSteps`;
    - `int StepsDone`;
    - `string? StepsText` (o texto do cartão);
    - `bool HasDescriptionOnly`;
    - `bool ShowsInfoLine => HasTags || HasSteps || HasDescriptionOnly`.
  - `sealed partial class GoalStepItemViewModel : ObservableObject`: `Guid Id`, `string Text`, `[ObservableProperty] bool IsChecked`.
  - `sealed partial class GoalDetailsViewModel : ObservableObject`:
    - ctor `(TodayGoalViewModel card, Func<Guid, bool, Task> saveStep)`, em que `saveStep(stepId, isChecked)` lança em caso de falha;
    - `[ObservableProperty] TodayGoalViewModel Card`: a View usa `TodayGoalActions` com ele;
    - `string Summary`, `string? Description`, `bool HasDescription`;
    - `ObservableCollection<GoalStepItemViewModel> Steps`, `bool HasSteps`, `string StepsCounter`, `double StepsFraction`;
    - `bool AllStepsDone`;
    - `bool IsMainActionHighlighted => !HasSteps || AllStepsDone`;
    - `string RemindersText`, `string DaysText`, `string PeriodText`, `bool HasPeriod`;
    - `[ObservableProperty] string? ErrorMessage`;
    - `[RelayCommand] Task ToggleStepAsync(GoalStepItemViewModel item)`: inverte na hora, chama `saveStep`; se falhar, desfaz e mostra o aviso;
    - `void Refresh(TodayGoalViewModel card)`: troca o cartão e recalcula tudo a partir de `card.Goal` e `card.CheckedSteps`.
  - `TodayPageViewModel`:
    - parâmetro final opcional `StepCheckService? steps = null`;
    - `[ObservableProperty] GoalDetailsViewModel? Details`;
    - `[ObservableProperty] GoalEditViewModel? Editor`;
    - `[RelayCommand] void OpenDetails(TodayGoalViewModel? item)`;
    - `[RelayCommand] void CloseDetails()`;
    - `[RelayCommand(CanExecute = nameof(CanEditFromDetails))] Task EditFromDetailsAsync()`:
      - fecha os detalhes;
      - abre `new GoalEditViewModel(goals, tags!, goal, locked, CloseEditor, navigator: navigator)`, com `locked = await goals.HasRecordsAsync(id)`;
      - `CanEditFromDetails => tags is not null`;
    - `CloseEditor(bool saved)` limpa `Editor` e recarrega;
    - `override bool TryGoBack()`: primeiro cancela o editor aberto, depois fecha os detalhes, senão devolve `false`.
  - **Na carga** (`LoadAsync`): `checkedToday = steps is null ? vazio : await steps.CheckedTodayAsync(snapshot.Goals.Select(g => g.Goal).ToList())`, passado a cada cartão. Com `Details` aberto, `Details.Refresh(cartão da mesma meta)`; sem o cartão, `Details = null`.
  - **`saveStep` do page:** grava com `_ownWrites` em volta, como `RunCoreAsync`, e recarrega depois. Não escreve em `ErrorMessage` da página: a exceção volta para os detalhes.

- [ ] **Step 1: Write the failing tests.**
  - `TodayPageViewModelTests`:
    - `Card_shows_steps_counter_of_current_period` (`1 de 3 etapas`; com uma etapa, `0 de 1 etapa`);
    - `Card_with_description_only_shows_description_indicator`;
    - `OpenDetails_then_toggle_saves_and_card_counter_updates`;
    - `Details_follow_reload_and_close_when_goal_leaves_today`;
    - `Day_rollover_with_details_open_shows_steps_unchecked` (item 3 do Review Focus: avança o `FakeTimeProvider` para o dia seguinte e recarrega);
    - `EditFromDetails_opens_editor_and_close_returns_to_today`;
    - `TryGoBack_cancels_editor_then_closes_details_then_returns_false`.
  - `GoalDetailsViewModelTests`:
    - `Summary_has_recurrence_progress_and_next_reminder`;
    - `Summary_without_reminder_has_no_reminder_part`;
    - `All_steps_done_highlights_main_action`;
    - `Goal_without_steps_highlights_main_action`;
    - `Toggle_failure_reverts_and_shows_error`;
    - `Period_hidden_when_goal_has_no_dates`.
- [ ] **Step 2: Run and see it fail.** `dotnet test --project tests/SlimeGoals.App.Tests -- --filter-class "*TodayPageViewModel*" --filter-class "*GoalDetails*"`.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test --project tests/SlimeGoals.App.Tests`. Expected: PASS.
- [ ] **Step 5: Commit.** `feat(app): detalhes da meta e etapas no Hoje`

---

### Task 7: Janela, folha e toque no cartão (Views do Hoje)

**Files:**
- Create:
  - `src/SlimeGoals.App/Views/GoalDetailsView.axaml` e `.axaml.cs`;
  - `src/SlimeGoals.App/Views/TodayCardTap.cs`.
- Modify:
  - `src/SlimeGoals.App/Views/TodayView.axaml` e `.axaml.cs`:
    - sobreposição dos detalhes como último filho da raiz;
    - `Editor` no lugar da página, como em `GoalsView`;
    - indicador na linha de tags do cartão e da linha do desktop;
    - `Escape` chama `CloseDetailsCommand`;
  - `src/SlimeGoals.App/Views/TodayGoalTags.axaml`: linha do indicador;
  - `src/SlimeGoals.App/Styles/Controls.axaml`: estilos `goal-details`, `goal-details sheet` e `step-row`;
  - ícones `IconChecklist` e `IconNote` junto dos outros ícones;
  - `tools/SlimeGoals.Render/Sample.cs`: "Aula de inglês" ganha a descrição `Aula às 19h pelo Meet.` e as três etapas da spec §1. A primeira fica marcada com `StepCheckService.SetAsync`;
  - `tools/SlimeGoals.Render/Program.cs`: modo `today-details` (também no `all`), que grava `today-details-{w}` (uma etapa marcada) e `today-details-done-{w}` (todas marcadas) a 320, 360, 412 e 1100.
- Test: `tests/SlimeGoals.App.Tests/Views/TodayCardTapTests.cs`

**Interfaces:**
- Consumes: `TodayPageViewModel.Details/OpenDetailsCommand/CloseDetailsCommand/Editor` (Task 6).
- Produces: `static class TodayCardTap { static bool OpensDetails(Visual source, Visual card) }`. Devolve falso se, entre `source` e `card`, houver um `Button` (inclusive `ToggleButton`), um `TextBox` ou um elemento com a classe `card-panels`. Os painéis de `TodayGoalPanels` recebem essa classe.
- **Toque:** um handler de `Gestures.TappedEvent` no cartão e na linha chama `OpenDetailsCommand` quando `OpensDetails` é verdadeiro. O cursor `Hand` fica na área que abre.
- **Sobreposição:**
  - fundo `#BF08060C` que fecha ao toque, como a `Panel` raiz;
  - **largo:** `Border` centralizado, com `MaxWidth = 600` e rolagem interna se passar da altura;
  - **estreito:** `Border` com `VerticalAlignment = Bottom`, `MaxHeight` = 85% da altura da página, `CornerRadius="24,24,0,0"`, conteúdo rolável e rodapé fixo;
  - largo e estreito seguem o mesmo critério que `TodayLayout` já usa.
- **Conteúdo** (spec §4.7):
  - título inteiro, com quebra de linha e sem reticências;
  - chips das tags com o mesmo `TagChip` do cartão;
  - descrição num `SelectableTextBlock` com `TextWrapping=Wrap`;
  - linha de etapa como `ToggleButton` ligado a `IsChecked`, com `Command = ToggleStepCommand`. A marcada fica com a caixa cheia e o texto esmaecido e riscado.
- **Botão principal no rodapé:** `TodayGoalActions` com `DataContext = Details.Card`. A classe `highlight` liga quando `IsMainActionHighlighted`; desligada, o botão principal usa o estilo `ghost`.

- [ ] **Step 1: Write the failing tests.** Em `TodayCardTapTests`, com a árvore real de um cartão montado como em `TodayPhoneTests`:
  - `Tap_on_title_opens`;
  - `Tap_on_plus_check_ellipsis_or_more_tags_does_not_open` (item 4 do Review Focus);
  - `Tap_inside_panels_does_not_open`.
- [ ] **Step 2: Run and see it fail.**
- [ ] **Step 3: Implement** as Views e o `TodayCardTap`.
- [ ] **Step 4: Run** `dotnet test --project tests/SlimeGoals.App.Tests`. Expected: PASS. Depois, `dotnet run --project tools/SlimeGoals.Render -- /tmp/render-steps today-details` e leia os PNGs:
  - nada cortado a 320 px;
  - "Todas as etapas feitas" e o botão em destaque em `today-details-done-*`;
  - o indicador `1 de 3 etapas` no cartão em `today-*`;
  - colunas e margens simétricas.
- [ ] **Step 5: Commit.** `feat(app): janela e folha de detalhes da meta`

---

### Task 8: Descrição e etapas na página da meta

**Files:**
- Create: `src/SlimeGoals.App/ViewModels/StepEditItemViewModel.cs`
- Modify:
  - `src/SlimeGoals.App/ViewModels/GoalEditViewModel.cs`;
  - `src/SlimeGoals.App/Views/GoalEditView.axaml`: campos logo depois de "Título";
  - `tools/SlimeGoals.Render/Program.cs`: captura `goal-edit-steps` (desktop e celular), com "Aula de inglês" aberta.
- Test: `tests/SlimeGoals.App.Tests/ViewModels/GoalEditViewModelTests.cs`

**Interfaces:**
- Consumes: `GoalStep`, `GoalDraft.Description/Steps`, os campos de erro `Steps[i]` e `Steps` (Task 1).
- Produces:
  - `sealed partial class StepEditItemViewModel : ObservableObject`:
    - `Guid Id`;
    - `[ObservableProperty] string Text`;
    - `[ObservableProperty] string? Error`;
    - `[ObservableProperty] bool CanMoveUp`;
    - `[ObservableProperty] bool CanMoveDown`;
    - `int Number` (1-base, para os nomes de acessibilidade).
  - `GoalEditViewModel`:
    - `[ObservableProperty] string? Description`, `string? DescriptionCounter` e `[ObservableProperty] string? DescriptionError`;
    - `ObservableCollection<StepEditItemViewModel> Steps`;
    - `[ObservableProperty] string? NewStepText`;
    - `bool StepsLimitReached`;
    - `string StepsHint` (muda com `Recurrence`);
    - `[ObservableProperty] string? StepsError`;
    - `[RelayCommand(CanExecute = nameof(CanAddStep))] void AddStep()`:
      - id `Guid.CreateVersion7()`;
      - texto com `Trim()`;
      - limpa `NewStepText`;
      - `CanAddStep` exige texto não vazio e menos de 20 etapas;
    - `[RelayCommand] void MoveStepUp(StepEditItemViewModel item)`, `MoveStepDown(...)` e `RemoveStep(...)`. Cada um recalcula `CanMoveUp/CanMoveDown`;
    - o rascunho leva `Description ?? ""` e `Steps.Select(s => new GoalStep(s.Id, s.Text)).ToList()`;
    - os erros `Steps[i]` vão para `Steps[i].Error`, e `Steps` vai para `StepsError`;
    - uma meta existente abre com a descrição e as etapas dela.

- [ ] **Step 1: Write the failing tests.**
  - `Existing_goal_loads_description_and_steps`;
  - `Add_step_appends_trims_and_clears_field`;
  - `Add_disabled_when_empty_or_at_20`;
  - `Move_up_and_down_reorder_and_update_flags`;
  - `Remove_then_add_same_text_gets_new_id` (item 5 do Review Focus);
  - `Save_sends_description_and_steps_in_order`;
  - `Empty_description_clears_on_save`;
  - `Step_error_goes_to_its_row`;
  - `Counter_shows_only_from_1800`;
  - `Hint_follows_recurrence`.
- [ ] **Step 2: Run and see it fail.**
- [ ] **Step 3: Implement** o ViewModel e a View.
  - A caixa da descrição tem `AcceptsReturn`, `TextWrapping=Wrap`, `MinHeight` de duas linhas, `MaxHeight` de seis e `MaxLength = GoalValidator.MaxDescriptionLength`.
  - Cada linha de etapa é `Grid ColumnDefinitions="*,Auto,Auto,Auto"`, com `TextBox MaxLength = GoalValidator.MaxStepLength` e três `Button Classes="ghost icon"` de 44 px. Os botões ficam na mesma linha também no layout estreito.
  - `Enter` no campo "Nova etapa…" chama `AddStepCommand`.
- [ ] **Step 4: Run** `dotnet test --project tests/SlimeGoals.App.Tests`. Expected: PASS. Rode a Render (`goal-edit-steps`) e leia os PNGs a 320 px e no desktop.
- [ ] **Step 5: Commit.** `feat(app): descrição e etapas na página da meta`

---

### Task 9: Documentos e verificação

**Files:**
- Modify:
  - `specs/Sincronizacao_v1.md`:
    - §3: linha `step_checks`. Vence o `updated_at` mais novo; desmarcar é campo do conteúdo; formato 5;
    - §3: linha da meta com "descrição e etapas no conteúdo desde o formato 5; meta de formato ≤ 4 que vence mantém as locais e volta para a fila";
    - §4: a frase dos formatos que o app grava e lê, agora até o 5;
  - `docs/arquitetura.md`: os arquivos novos, se a lista de pastas os citar;
  - `specs/Descricao_e_etapas_v1.md`: a seção "§6. Verificação", no modelo de `Tags_v1.md` §6.

- [ ] **Step 1: Formatar e compilar.** `dotnet format whitespace SlimeGoals.slnx` e `dotnet build SlimeGoals.slnx -c Release`. Expected: 0 avisos, 0 erros.
- [ ] **Step 2: Testes completos com o Docker ligado.** `dotnet test --solution SlimeGoals.slnx`. Expected: 0 falhas. Anote o total na §6.
- [ ] **Step 3: Android.** O build de `SlimeGoals.Android.slnx`, pelo comando de `docs/android.md`. Expected: sem avisos. Só compilar.
- [ ] **Step 4: Telas.** `dotnet run --project tools/SlimeGoals.Render -- /tmp/render-steps all`. Leia `today-details-*`, `today-details-done-*`, `goal-edit-steps-*` e um `today-*`, para conferir que nada mais mudou.
- [ ] **Step 5: Partida do desktop em pasta temporária.**
  - Popule: `dotnet run --project tools/SlimeGoals.Render -- /tmp/slimegoals-dev/data seed`.
  - Abra: `XDG_DATA_HOME=/tmp/slimegoals-dev/data XDG_CONFIG_HOME=/tmp/slimegoals-dev/config dotnet run --project src/SlimeGoals.Desktop`, por 25 s, sem nada na saída de erro.
  - Confira no banco a versão 12 e as colunas novas.
- [ ] **Step 6: Escrever a §6** com o que foi feito e o roteiro do que falta conferir à mão:
  - **desktop:**
    - abrir os detalhes pelo título e pelo espaço vazio do cartão;
    - os botões do cartão não abrem;
    - Esc fecha;
    - "Editar meta" volta para Hoje;
  - **emulador** (`-s emulator-5554`):
    - folha, "voltar" do Android, rolagem com 20 etapas;
    - marcar no emulador e ver a marca chegar ao desktop.
- [ ] **Step 7: Commit.** `docs(specs): sincronização no formato 5 e verificação de descrição e etapas`

A versão 0.19.0 vai depois do merge, num PR `build/versao-0.19.0` próprio.
