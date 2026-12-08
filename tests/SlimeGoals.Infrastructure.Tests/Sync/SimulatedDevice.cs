using Dapper;
using Microsoft.Extensions.Time.Testing;
using SlimeGoals.Core;
using SlimeGoals.Core.Abstractions;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Sync;
using SlimeGoals.Infrastructure.Data;
using SlimeGoals.Testing;

namespace SlimeGoals.Infrastructure.Tests.Sync;

/// <summary>Meta como a tabela guarda. <see cref="Row"/> traz todas as colunas, para a comparação não depender de uma lista.</summary>
internal sealed record SnapshotGoal(Guid Id, string Title, string UpdatedAt, string Row);

/// <summary>Registro como a tabela guarda, com <c>superseded</c>. <see cref="Row"/> traz todas as colunas.</summary>
internal sealed record SnapshotCheckin(Guid Id, Guid GoalId, int Amount, bool Superseded, string DoneAt, string? Period, string? Seen, string Row);

/// <summary>
/// O que tem de ser igual em todos os aparelhos. O que é só local (lembretes, cronômetro, tabelas da sincronização) fica de fora.
/// <see cref="TagLines"/> fica à parte de <see cref="Lines"/>: as tags padrão existem em todo aparelho, até no vazio.
/// <see cref="StepCheckLines"/> traz as marcas das etapas, uma linha da tabela por marca.
/// </summary>
internal sealed record DeviceSnapshot(IReadOnlyList<SnapshotGoal> Goals, IReadOnlyList<SnapshotCheckin> Checkins, IReadOnlyList<string> TagLines,
    IReadOnlyList<string> StepCheckLines)
{
    /// <summary>Uma linha por registro: a diferença entre dois aparelhos aparece legível na falha.</summary>
    public IReadOnlyList<string> Lines => [.. Goals.Select(g => g.Row), .. Checkins.Select(c => c.Row), .. StepCheckLines];
}

/// <summary>Um aparelho completo: banco e relógio próprios, serviços reais e o motor ligado ao servidor da conta.</summary>
internal sealed class SimulatedDevice : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly DeviceTransport _transport;
    private readonly SyncEngine _engine;
    private readonly SyncStateRepository _state;
    private readonly DataChangeNotifier _changes = new();
    private readonly GoalService _goals;
    private readonly CheckinService _checkins;
    private readonly TagRepository _tags;
    private readonly StepCheckRepository _stepChecks;

    /// <param name="crypto">Cripto do motor; sem ela, <see cref="PlainSyncCrypto"/>.</param>
    public SimulatedDevice(string name, Guid id, ISyncTransport server, DateTimeOffset now, ISyncCrypto? crypto = null)
    {
        Name = name;
        Id = id;
        Time = new FakeTimeProvider(now);
        _transport = new DeviceTransport(server);
        _state = new SyncStateRepository(_db.Factory);

        var goals = new GoalRepository(_db.Factory);
        var checkins = new CheckinRepository(_db.Factory);
        var timers = new TimerRepository(_db.Factory);
        var reminders = new ReminderService(goals, checkins, timers, new ReminderLogRepository(_db.Factory), Notifications,
            new PlainFormatter(), Time);
        _goals = new GoalService(goals, checkins, timers, Time, _changes, reminders);
        _checkins = new CheckinService(goals, checkins, Time, _changes);
        _tags = new TagRepository(_db.Factory);
        _stepChecks = new StepCheckRepository(_db.Factory);
        _engine = new SyncEngine(_state, new SyncLocalStore(_db.Factory), _transport, crypto ?? new PlainSyncCrypto(), reminders, _changes, Time);
        // EnableAsync mantém o id que já existe: assim cada aparelho tem o seu, escolhido pelo teste.
        _db.Anchor.Execute("UPDATE sync_state SET device_id = @Id", new { Id = id.ToString("D") });
    }

    public string Name { get; }
    public Guid Id { get; }
    public FakeTimeProvider Time { get; }
    public FakeNotificationService Notifications { get; } = new();

    /// <summary>O estado da sincronização deste aparelho, para quem liga e desliga por fora (o serviço de conta).</summary>
    public ISyncStateStore State => _state;

    /// <summary>Ciclos rodados pelo agendador de <see cref="NewScheduler"/>.</summary>
    public int ScheduledCycles { get; private set; }

    /// <summary>Tamanho da página pedida ao servidor. Menor que o padrão, faz registros chegarem antes da meta.</summary>
    public int? PageSize
    {
        get => _transport.PageSize;
        set => _transport.PageSize = value;
    }

    /// <summary>Roda uma vez, com o envio já lido da fila e ainda sem resposta do servidor.</summary>
    public Func<Task>? DuringNextPush
    {
        get => _transport.DuringNextPush;
        set => _transport.DuringNextPush = value;
    }

    public int Pending => _db.Anchor.ExecuteScalar<int>("SELECT COUNT(*) FROM sync_outbox");

    public long LastSeq => _db.Anchor.ExecuteScalar<long>("SELECT last_seq FROM sync_state");

    public bool FullResync => _db.Anchor.ExecuteScalar<long>("SELECT full_resync FROM sync_state") == 1;

    public string? LastError => _db.Anchor.ExecuteScalar<string?>("SELECT last_error FROM sync_state");

    /// <summary>A fila em texto, para a mensagem de quem não terminou.</summary>
    public string Queue => string.Join(", ", _db.Anchor.Query<string>(
        "SELECT kind || ' ' || op || ' ' || record_id || ' base ' || base_seq FROM sync_outbox ORDER BY position"));

    public void Dispose() => _db.Dispose();

    public Task EnableAsync() => _state.EnableAsync();

    public Task DisableAsync() => _state.DisableAsync();

    public Task<Goal> CreateGoal(string title, Measure measure = Measure.Quantity, int target = 10) =>
        _goals.CreateAsync(Draft(title, measure, target));

    /// <summary>Parte do que a meta tem hoje: só muda o título e o que <paramref name="change"/> pedir.</summary>
    public async Task<Goal> EditGoal(Guid id, string title, Func<GoalDraft, GoalDraft>? change = null)
    {
        var goal = await _goals.GetAsync(id) ?? throw new GoalNotFoundException(id);
        var draft = new GoalDraft(title, goal.Recurrence, goal.Target, goal.Icon, goal.Color, goal.ReminderEveryMinutes,
            goal.ActiveFrom, goal.ActiveUntil, goal.ActiveDays, goal.StartDate, goal.EndDate, goal.Measure, goal.Unit);
        return await _goals.UpdateAsync(id, change is null ? draft : change(draft));
    }

    /// <summary>Troca a descrição e as etapas da meta, como a página da meta faz. Devolve a meta gravada.</summary>
    public async Task<Goal> SetDetails(Guid id, string description, params string[] steps)
    {
        var goal = await _goals.GetAsync(id) ?? throw new GoalNotFoundException(id);
        return await EditGoal(id, goal.Title, d => d with
        {
            Description = description,
            Steps = [.. steps.Select(text => new GoalStep(Guid.CreateVersion7(), text))],
        });
    }

    /// <summary>A meta como este aparelho a guarda.</summary>
    public async Task<Goal> GoalOf(Guid id) => await _goals.GetAsync(id) ?? throw new GoalNotFoundException(id);

    /// <summary>
    /// Marca ou desmarca a etapa no período de hoje, com o relógio deste aparelho. Sem o StepCheckService (outra tarefa),
    /// o id e a data seguem a regra dele: id derivado e max(agora, local + 1 ms).
    /// </summary>
    public async Task<StepCheck> CheckStep(Guid goalId, Guid stepId, bool done = true)
    {
        var goal = await _goals.GetAsync(goalId) ?? throw new GoalNotFoundException(goalId);
        var today = DateOnly.FromDateTime(Time.GetLocalNow().DateTime);
        var start = GoalPeriod.EvaluationPeriod(goal, today)!.Value.Start;
        var id = StepCheckIds.For(goalId, stepId, start);
        var current = await _stepChecks.GetAsync(id);
        var check = new StepCheck
        {
            Id = id, GoalId = goalId, StepId = stepId, PeriodStart = start, Checked = done, UpdatedAt = Stamp(current?.UpdatedAt),
        };
        await _stepChecks.SaveAsync(check);
        return check;
    }

    /// <summary>A marca como este aparelho a guarda; nula se ele não a tem.</summary>
    public Task<StepCheck?> StepCheckOf(Guid id) => _stepChecks.GetAsync(id);

    /// <summary>Arquiva a meta ativa e desarquiva a arquivada. Devolve como ela ficou.</summary>
    public async Task<Goal> ToggleArchive(Guid id)
    {
        var goal = await _goals.GetAsync(id) ?? throw new GoalNotFoundException(id);
        await (goal.ArchivedAt is null ? _goals.ArchiveAsync(id) : _goals.UnarchiveAsync(id));
        return await _goals.GetAsync(id) ?? throw new GoalNotFoundException(id);
    }

    public Task<int> Adjust(Guid goalId, int amount, string? note = null) => _checkins.AdjustAsync(goalId, amount, note);

    public Task<IReadOnlyList<Checkin>> Today() => _checkins.TodayAsync();

    public Task<int> Replace(Guid goalId, Guid checkinId, int minutes, string? note) =>
        _checkins.ReplaceAsync(goalId, checkinId, minutes, note);

    public Task<int> DeleteCheckin(Guid goalId, Guid checkinId) => _checkins.DeleteAsync(goalId, checkinId);

    public Task DeleteGoal(Guid id) => _goals.DeleteAsync(id);

    /// <summary>Cria ou muda a tag. Sem o TagService (outra tarefa), a data segue a regra dele: max(agora, local + 1 ms).</summary>
    public async Task SaveTag(string name, GoalColor color)
    {
        var current = (await _tags.ListTagsAsync()).SingleOrDefault(t => t.Name == name);
        var tag = new Tag { Id = TagIds.ForTag(name), Name = name, Color = color, UpdatedAt = Stamp(current?.UpdatedAt) };
        await _tags.SaveAsync(new TagChanges([tag], []));
    }

    /// <summary>Exclui a tag e tira, com o mesmo instante, as ligações dela que este aparelho conhece.</summary>
    public async Task DeleteTag(string name)
    {
        var tag = (await _tags.ListTagsAsync()).Single(t => t.Name == name);
        var links = (await _tags.ListLinksAsync()).Where(l => l.TagName == name && l.RemovedAt is null).ToList();
        var at = Stamp(links.Select(l => l.UpdatedAt).Append(tag.UpdatedAt).Max());
        await _tags.SaveAsync(new TagChanges([tag with { UpdatedAt = at, DeletedAt = at }],
            [.. links.Select(l => l with { UpdatedAt = at, RemovedAt = at })]));
    }

    /// <summary>Marca a tag na meta, como o quadro da meta fará.</summary>
    public async Task LinkTag(Guid goalId, string name)
    {
        var id = TagIds.ForLink(goalId, name);
        var current = (await _tags.ListLinksAsync()).SingleOrDefault(l => l.Id == id);
        await _tags.SaveAsync(new TagChanges([],
            [new GoalTag { Id = id, GoalId = goalId, TagName = name, UpdatedAt = Stamp(current?.UpdatedAt) }]));
    }

    /// <summary>As tags que a meta mostra.</summary>
    public async Task<IReadOnlyList<string>> TagsOf(Guid goalId) =>
        (await _goals.GetAsync(goalId) ?? throw new GoalNotFoundException(goalId)).Tags;

    public Task<IReadOnlyList<Tag>> ListTags() => _tags.ListTagsAsync();

    public Task<IReadOnlyList<GoalTag>> ListLinks() => _tags.ListLinksAsync();

    private DateTimeOffset Stamp(DateTimeOffset? previous)
    {
        var now = Time.GetUtcNow();
        return previous is { } p && p.AddMilliseconds(1) > now ? p.AddMilliseconds(1) : now;
    }

    /// <summary>O motor trata exceção como falha de rede: a ação do teste que falhou com o envio no ar tem de aparecer aqui.</summary>
    public async Task<SyncCycleResult> SyncAsync()
    {
        var result = await _engine.RunCycleAsync();
        if (_transport.TakeActionFailure() is { } failure)
            throw new InvalidOperationException($"A ação durante o envio falhou em {Name}: {failure}", failure);
        return result;
    }

    /// <summary>O agendador de verdade, com o motor, os avisos de mudança e o relógio deste aparelho.</summary>
    public SyncScheduler NewScheduler() => new(ct =>
    {
        ScheduledCycles++;
        return _engine.RunCycleAsync(ct);
    }, _changes, Time);

    /// <summary>Lembrete já mostrado e sem resposta, como o log guarda. Devolve o id da linha.</summary>
    public async Task<Guid> AddPendingReminder(Guid goalId)
    {
        var entry = new ReminderLogEntry(Guid.NewGuid(), goalId, Time.GetUtcNow());
        await new ReminderLogRepository(_db.Factory).AddAsync(entry);
        return entry.Id;
    }

    /// <summary>Total do período como a tela mostra.</summary>
    public Task<int> ShownTotal(Guid goalId) => _checkins.PeriodTotalAsync(goalId);

    /// <summary>Soma real dos registros que contam, sem o limite da tela.</summary>
    public int RealTotal(Guid goalId) => Snapshot().Checkins.Where(c => c.GoalId == goalId && !c.Superseded).Sum(c => c.Amount);

    public DeviceSnapshot Snapshot()
    {
        var goals = Rows("SELECT * FROM goals ORDER BY id").Select(r => new SnapshotGoal(
            Guid.ParseExact((string)r["id"]!, "D"), (string)r["title"]!, (string)r["updated_at"]!, Describe(r))).ToList();
        var checkins = Rows("SELECT * FROM checkins ORDER BY id").Select(r => new SnapshotCheckin(
            Guid.ParseExact((string)r["id"]!, "D"), Guid.ParseExact((string)r["goal_id"]!, "D"), (int)(long)r["amount"]!,
            (long)r["superseded"]! == 1, (string)r["done_at"]!, (string?)r["compensation_period"], (string?)r["compensation_seen"],
            Describe(r))).ToList();
        var tags = Rows("SELECT * FROM tags ORDER BY id").Concat(Rows("SELECT * FROM goal_tags ORDER BY id")).Select(Describe).ToList();
        var stepChecks = Rows("SELECT * FROM step_checks ORDER BY id").Select(Describe).ToList();
        return new DeviceSnapshot(goals, checkins, tags, stepChecks);
    }

    private IEnumerable<IDictionary<string, object?>> Rows(string sql) =>
        _db.Anchor.Query(sql).Cast<IDictionary<string, object?>>();

    private static string Describe(IDictionary<string, object?> row) =>
        string.Join(" | ", row.Select(c => $"{c.Key}={c.Value ?? "null"}"));

    private static GoalDraft Draft(string title, Measure measure, int target) => new(title, Recurrence.Weekly, target, "book",
        GoalColor.Purple, 60, new TimeOnly(8, 0), new TimeOnly(22, 0), WeekDays.All, null, null, measure,
        measure == Measure.Quantity ? "vezes" : null);

    private sealed class PlainFormatter : IReminderFormatter
    {
        public ReminderText Format(Goal goal, int periodTotal) => new(goal.Title, "", "Feito!");
    }

    /// <summary>Passa tudo ao servidor da conta, com o tamanho de página e a ação durante o envio pedidos pelo teste.</summary>
    private sealed class DeviceTransport(ISyncTransport server) : ISyncTransport
    {
        private Exception? _actionFailure;

        public int? PageSize { get; set; }
        public Func<Task>? DuringNextPush { get; set; }

        public Exception? TakeActionFailure()
        {
            var failure = _actionFailure;
            _actionFailure = null;
            return failure;
        }

        public Task<SyncPullPage> PullAsync(long after, int limit, bool full, CancellationToken ct = default) =>
            server.PullAsync(after, PageSize ?? limit, full, ct);

        public async Task<PushResult> PushAsync(IReadOnlyList<PushItem> items, CancellationToken ct = default)
        {
            if (DuringNextPush is { } action)
            {
                DuringNextPush = null;
                try
                {
                    await action();
                }
                catch (Exception e)
                {
                    _actionFailure = e;
                }
            }
            return await server.PushAsync(items, ct);
        }
    }
}
