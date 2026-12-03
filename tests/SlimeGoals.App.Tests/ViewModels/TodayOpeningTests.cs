using Microsoft.Extensions.Time.Testing;
using SlimeGoals.App.Goals;
using SlimeGoals.App.Tests.Account;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Core.Abstractions;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Sync;
using SlimeGoals.Sync;
using SlimeGoals.Testing;

namespace SlimeGoals.App.Tests.ViewModels;

/// <summary>A primeira exibição do Hoje: o esqueleto e a espera do ciclo da abertura (spec Abertura e sincronização §4).</summary>
public class TodayOpeningTests
{
    // Quarta, 04/11/2026 12:00 em São Paulo (UTC-3).
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 15, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);
    private readonly InMemoryTagRepository _tagRepo = new();
    private readonly InMemoryGoalRepository _goals;
    private readonly InMemoryCheckinRepository _checkins = new();
    private readonly InMemoryTimerRepository _timers;
    private readonly InMemoryReminderLogRepository _log = new();
    private readonly FakeNotificationService _notifications = new();
    private readonly DataChangeNotifier _changes = new();
    private readonly InMemorySettingsRepository _settings = new();
    private readonly FakeSyncAccount _account = new();

    public TodayOpeningTests()
    {
        _goals = new(tags: _tagRepo);
        _timers = new(_checkins);
        _time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"));
    }

    private CheckinService CheckinService => new(_goals, _checkins, _time);

    private ReminderPause Pause => new(_settings, _time, _changes);

    /// <summary>O Hoje como no app; <paramref name="goals"/> troca o repositório das metas (ex.: um que segura a leitura).</summary>
    private TodayPageViewModel NewPage(ISyncAccount? account, IGoalRepository? goals = null)
    {
        var repo = goals ?? _goals;
        return new(
            new ProgressService(repo, _checkins, _timers, _time), CheckinService,
            new TimerService(repo, _timers, CheckinService, _time), new GoalService(repo, _checkins, _timers, _time, tags: _tagRepo),
            _time, new ReminderService(repo, _checkins, _timers, _log, _notifications, new ReminderFormatter(), _time, Pause),
            _changes, Pause, new ReportService(repo, _checkins, _log, _time), account: account);
    }

    /// <summary>Hoje carregado e exibido com a conta parada: o esqueleto já saiu.</summary>
    private async Task<TodayPageViewModel> Ready()
    {
        var page = NewPage(_account);
        await page.LoadCommand.ExecuteAsync(null);
        page.Shown();
        page.IsSkeleton.Should().BeFalse();
        return page;
    }

    private Task<Goal> CreateWater() =>
        new GoalService(_goals, _checkins, _timers, _time, tags: _tagRepo).CreateAsync(new GoalDraft("Água", Recurrence.Daily, 8,
            "water", GoalColor.Green, 60, new TimeOnly(8, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Quantity, "copos"));

    /// <summary>Um registro que chega de outro aparelho pelo ciclo: gravado direto no banco, sem aviso de mudança.</summary>
    private Task SyncedCheckin(Goal goal, int amount) => _checkins.AddAsync(new Checkin
    {
        Id = Guid.NewGuid(), GoalId = goal.Id, DoneAt = Now - TimeSpan.FromMinutes(5), Amount = amount, UpdatedAt = Now,
    });

    private static string WaterProgress(TodayPageViewModel page) => page.Goals.Single(g => g.Title == "Água").ProgressText;

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        condition().Should().BeTrue();
    }

    [Fact]
    public void Skeleton_shows_from_creation()
    {
        var page = NewPage(_account);

        (page.IsSkeleton, page.SyncBanner, page.HasSyncBanner).Should().Be((true, TodaySyncBanner.Hidden, false));
    }

    [Fact]
    public async Task Without_account_skeleton_leaves_after_the_first_load()
    {
        var page = NewPage(account: null);
        page.Shown();
        page.IsSkeleton.Should().BeTrue("a leitura do banco ainda não terminou");

        await page.LoadCommand.ExecuteAsync(null);

        page.IsSkeleton.Should().BeFalse();
    }

    [Fact]
    public async Task Skeleton_waits_until_shown()
    {
        var page = NewPage(_account);
        await page.LoadCommand.ExecuteAsync(null);

        page.IsSkeleton.Should().BeTrue("a janela ainda está escondida (--background)");
    }

    [Fact]
    public async Task Idle_account_does_not_wait()
    {
        var page = NewPage(_account);
        await page.LoadCommand.ExecuteAsync(null);
        page.Shown();

        (page.IsSkeleton, page.SyncBanner).Should().Be((false, TodaySyncBanner.Hidden));
    }

    [Fact]
    public async Task Fast_cycle_shows_fresh_data_without_banner()
    {
        var water = await CreateWater();
        _account.Activity = SyncActivity.Running;
        var page = NewPage(_account);
        await page.LoadCommand.ExecuteAsync(null);
        page.Shown();

        _time.Advance(TimeSpan.FromSeconds(1));
        page.IsSkeleton.Should().BeTrue("o ciclo da abertura ainda pode terminar dentro do limite");

        await SyncedCheckin(water, 3);
        _account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        await WaitUntilAsync(() => !page.IsSkeleton);

        (WaterProgress(page), page.SyncBanner).Should().Be(("3 de 8 copos hoje", TodaySyncBanner.Hidden));
    }

    [Fact]
    public async Task Slow_cycle_shows_device_data_with_banner_at_the_limit()
    {
        _account.Activity = SyncActivity.Running;
        var page = NewPage(_account);
        await page.LoadCommand.ExecuteAsync(null);
        page.Shown();

        _time.Advance(TodaySyncTiming.OpeningLimit - TimeSpan.FromMilliseconds(1));
        (page.IsSkeleton, page.SyncBanner).Should().Be((true, TodaySyncBanner.Hidden));
        _time.Advance(TimeSpan.FromMilliseconds(1));
        (page.IsSkeleton, page.SyncBanner, page.HasSyncBanner, page.IsSyncFailed, page.SyncBannerText)
            .Should().Be((false, TodaySyncBanner.Syncing, true, false, "Sincronizando…"));

        _account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);

        (page.SyncBanner, page.HasSyncBanner).Should().Be((TodaySyncBanner.Hidden, false));
    }

    [Fact]
    public async Task Stuck_starting_account_leaves_skeleton_at_the_limit()
    {
        _account.Activity = SyncActivity.Starting;
        var page = NewPage(_account);
        await page.LoadCommand.ExecuteAsync(null);
        page.Shown();

        _time.Advance(TodaySyncTiming.OpeningLimit);
        (page.IsSkeleton, page.SyncBanner).Should().Be((false, TodaySyncBanner.Syncing));

        _account.RaiseActivity(SyncActivity.Idle);

        page.SyncBanner.Should().Be(TodaySyncBanner.Hidden);
    }

    [Fact]
    public async Task Opening_failure_within_the_limit_shows_the_failure()
    {
        _account.Activity = SyncActivity.Running;
        var page = NewPage(_account);
        await page.LoadCommand.ExecuteAsync(null);
        page.Shown();

        _account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Failed);
        await WaitUntilAsync(() => !page.IsSkeleton);

        (page.SyncBanner, page.HasSyncBanner, page.IsSyncFailed, page.SyncBannerText)
            .Should().Be((TodaySyncBanner.Failed, true, true, "Não deu para sincronizar agora"));
    }

    [Fact]
    public async Task Limit_does_not_fire_after_the_cycle_ended()
    {
        _account.Activity = SyncActivity.Running;
        var page = NewPage(_account);
        await page.LoadCommand.ExecuteAsync(null);
        page.Shown();
        _account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        await WaitUntilAsync(() => !page.IsSkeleton);

        _account.RaiseActivity(SyncActivity.Running);
        _time.Advance(TodaySyncTiming.OpeningLimit);

        page.SyncBanner.Should().Be(TodaySyncBanner.Hidden, "o limite é só da abertura; este já é um ciclo de fundo");
    }

    [Fact]
    public async Task Cycle_ending_during_a_load_keeps_the_newest_data()
    {
        var water = await CreateWater();
        _account.Activity = SyncActivity.Running;
        var gated = new GatedGoalRepository(_goals);
        var page = NewPage(_account, gated);
        var held = new TaskCompletionSource();
        gated.ListGates.Enqueue(held);
        // A primeira leitura fica parada no banco enquanto o ciclo da abertura termina.
        var first = page.LoadCommand.ExecuteAsync(null);
        page.Shown();

        await SyncedCheckin(water, 3);
        _account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        await WaitUntilAsync(() => !page.IsSkeleton);
        WaterProgress(page).Should().Be("3 de 8 copos hoje");

        held.SetResult();
        await first;

        (page.IsSkeleton, WaterProgress(page)).Should().Be((false, "3 de 8 copos hoje"));
    }

    [Fact]
    public async Task Reload_after_the_cycle_replaced_by_a_newer_one_keeps_the_skeleton_until_it_finishes()
    {
        var water = await CreateWater();
        _account.Activity = SyncActivity.Running;
        var gated = new GatedGoalRepository(_goals);
        var page = NewPage(_account, gated);
        await page.LoadCommand.ExecuteAsync(null);
        page.Shown();
        var shownWith = new List<string>();
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TodayPageViewModel.IsSkeleton) && !page.IsSkeleton)
                shownWith.Add(WaterProgress(page));
        };
        var afterCycle = new TaskCompletionSource();
        var unrelated = new TaskCompletionSource();
        gated.ListGates.Enqueue(afterCycle);
        gated.ListGates.Enqueue(unrelated);

        await SyncedCheckin(water, 3);
        _account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        // Uma escrita qualquer (lembretes, cronômetro) recarrega no meio da releitura do ciclo e a substitui.
        _changes.NotifyChanged();
        afterCycle.SetResult();
        await Task.Delay(50);
        page.IsSkeleton.Should().BeTrue("a releitura do ciclo foi substituída e a mais nova ainda não terminou");

        unrelated.SetResult();
        await WaitUntilAsync(() => !page.IsSkeleton);

        shownWith.Should().Equal("3 de 8 copos hoje");
    }

    [Fact]
    public async Task Second_Shown_does_nothing()
    {
        var page = await Ready();

        _account.Activity = SyncActivity.Running;
        page.Shown();
        _time.Advance(TodaySyncTiming.OpeningLimit);

        (page.IsSkeleton, page.SyncBanner).Should().Be((false, TodaySyncBanner.Hidden));
    }

    [Fact]
    public async Task Reload_and_view_switch_never_show_the_skeleton()
    {
        var page = await Ready();
        var skeleton = new List<bool>();
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TodayPageViewModel.IsSkeleton))
                skeleton.Add(page.IsSkeleton);
        };

        await page.LoadCommand.ExecuteAsync(null);
        page.ShowCompleted = true;
        page.Activate();
        page.Deactivate();

        (page.IsSkeleton, skeleton.Count).Should().Be((false, 0));
    }
}
