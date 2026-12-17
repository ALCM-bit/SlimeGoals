using SlimeGoals.App.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using SlimeGoals.App.Account;
using SlimeGoals.App.Goals;
using SlimeGoals.App.Hosting;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Sync;
using SlimeGoals.App.Tests.Account;
using SlimeGoals.Testing;

using static SlimeGoals.App.Tests.Support.DurationText;

namespace SlimeGoals.App.Tests.ViewModels;

public class TodayPageViewModelTests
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
    private readonly InMemoryStepCheckRepository _stepChecks = new();

    public TodayPageViewModelTests()
    {
        _goals = new(tags: _tagRepo);
        _timers = new(_checkins);
        _time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"));
    }

    private TimerService Timers => new(_goals, _timers, CheckinService, _time);

    private GoalService GoalService => new(_goals, _checkins, _timers, _time, tags: _tagRepo);
    private CheckinService CheckinService => new(_goals, _checkins, _time);

    private ReminderPause Pause => new(_settings, _time, _changes);

    private StepCheckService Steps => new(_goals, _stepChecks, _time, _changes);

    private TodayPageViewModel NewPage(PlatformCapabilities? capabilities = null, IReminderPermissions? permissions = null,
        CheckinService? checkins = null, PageNavigator? navigator = null) => new(
        new ProgressService(_goals, _checkins, _timers, _time), checkins ?? CheckinService,
        new TimerService(_goals, _timers, CheckinService, _time), GoalService, _time,
        new ReminderService(_goals, _checkins, _timers, _log, _notifications, new ReminderFormatter(), _time, Pause),
        _changes, Pause, new ReportService(_goals, _checkins, _log, _time), capabilities, permissions,
        navigator: navigator, tags: new TagService(_tagRepo, _goals, _time), steps: Steps);

    private TodayPageViewModel NewPageWithAccount(FakeSyncAccount account, PageNavigator? navigator = null) => new(
        new ProgressService(_goals, _checkins, _timers, _time), CheckinService,
        new TimerService(_goals, _timers, CheckinService, _time), GoalService, _time,
        new ReminderService(_goals, _checkins, _timers, _log, _notifications, new ReminderFormatter(), _time, Pause),
        _changes, Pause, navigator: navigator, account: account);

    private AccountStatus SignedInSince(TimeSpan ago) =>
        new(AccountState.SignedIn, "ana@exemplo.com", new Uri("https://sync.exemplo.com/"), _time.GetUtcNow() - ago, 0, null);

    [Fact]
    public async Task Today_shows_the_sync_warning_when_stale()
    {
        var account = new FakeSyncAccount { Status = SignedInSince(TimeSpan.FromDays(4)) };
        var page = NewPageWithAccount(account);
        await page.LoadCommand.ExecuteAsync(null);

        (page.HasSyncWarning, page.SyncWarning).Should().Be((true, SyncStaleWarning.Text));
    }

    [Fact]
    public async Task Today_hides_the_warning_after_a_successful_sync()
    {
        var account = new FakeSyncAccount { Status = SignedInSince(TimeSpan.FromDays(4)) };
        var page = NewPageWithAccount(account);
        await page.LoadCommand.ExecuteAsync(null);
        page.HasSyncWarning.Should().BeTrue();

        account.Status = SignedInSince(TimeSpan.FromMinutes(1));
        account.RaiseStatusChanged();
        await WaitUntilAsync(() => !page.HasSyncWarning);

        page.SyncWarning.Should().BeNull();
    }

    [Fact]
    public async Task An_older_status_read_finishing_last_does_not_overwrite_the_newer_one()
    {
        var account = new FakeSyncAccount { Status = SignedInSince(TimeSpan.FromDays(4)) };
        var page = NewPageWithAccount(account);
        await page.LoadCommand.ExecuteAsync(null);
        page.HasSyncWarning.Should().BeTrue();

        var older = new TaskCompletionSource<AccountStatus>();
        var newer = new TaskCompletionSource<AccountStatus>();
        account.StatusGates.Enqueue(older);
        account.StatusGates.Enqueue(newer);
        account.RaiseStatusChanged();
        account.RaiseStatusChanged();

        newer.SetResult(SignedInSince(TimeSpan.FromMinutes(1)));
        await WaitUntilAsync(() => !page.HasSyncWarning);
        older.SetResult(SignedInSince(TimeSpan.FromDays(5)));
        await Task.Delay(100);

        page.HasSyncWarning.Should().BeFalse();
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task A_failing_status_read_leaves_no_warning_and_does_not_fault_the_load(Type failure)
    {
        var account = new FakeSyncAccount { Status = SignedInSince(TimeSpan.FromDays(4)) };
        var page = NewPageWithAccount(account);
        await page.LoadCommand.ExecuteAsync(null);
        page.HasSyncWarning.Should().BeTrue();

        account.StatusFailure = (Exception)Activator.CreateInstance(failure)!;
        var load = page.LoadCommand.ExecuteAsync(null);
        await load.Awaiting(t => t).Should().NotThrowAsync();

        (page.HasSyncWarning, page.ErrorMessage).Should().Be((false, null));
    }

    [Fact]
    public async Task The_goal_cards_do_not_wait_for_the_sync_status()
    {
        await Create("Água");
        var account = new FakeSyncAccount { Status = SignedInSince(TimeSpan.FromDays(4)) };
        account.StatusGates.Enqueue(new TaskCompletionSource<AccountStatus>());
        var page = NewPageWithAccount(account);

        var load = page.LoadCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => page.Goals.Count == 1);

        load.IsCompleted.Should().BeFalse("o aviso é só um complemento e é lido depois dos cartões");
    }

    [Fact]
    public async Task Today_has_no_sync_warning_without_an_account()
    {
        var page = NewPage();
        await page.LoadCommand.ExecuteAsync(null);

        (page.HasSyncWarning, page.SyncWarning).Should().Be((false, null));
    }

    [Fact]
    public async Task Open_sync_shows_the_sync_settings()
    {
        var navigator = new PageNavigator();
        var shown = new List<Type>();
        var sections = new List<SettingsSection>();
        navigator.Requested += shown.Add;
        navigator.SettingsRequested += (section, _) => sections.Add(section);
        var account = new FakeSyncAccount { Status = SignedInSince(TimeSpan.FromDays(4)) };
        var page = NewPageWithAccount(account, navigator);
        await page.LoadCommand.ExecuteAsync(null);

        page.OpenSyncCommand.Execute(null);

        (sections, shown).Should().BeEquivalentTo((new List<SettingsSection> { SettingsSection.Sync }, new List<Type> { typeof(SettingsPageViewModel) }));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        condition().Should().BeTrue();
    }

    [Fact]
    public async Task Without_reminders_hides_card_time_and_pause()
    {
        await Create("Água");
        var page = NewPage(new PlatformCapabilities(false, true, true, true));
        await page.LoadCommand.ExecuteAsync(null);

        (Card(page, "Água").HasNextReminder, page.CanPause, page.ShowReminders).Should().Be((false, false, false));
    }

    private const string NotificationsWarning = "Os lembretes estão desligados: permita as notificações do SlimeGoals.";
    private const string ExactAlarmsWarning = "Os lembretes podem atrasar alguns minutos: permita alarmes exatos.";

    [Fact]
    public async Task Today_warns_when_notifications_missing()
    {
        var permissions = new FakePermissions(new ReminderPermissionStatus(false, false));
        var page = NewPage(permissions: permissions);
        await page.LoadCommand.ExecuteAsync(null);

        (page.HasPermissionWarning, page.PermissionWarning).Should().Be((true, NotificationsWarning));
        page.RequestPermissionCommand.Execute(null);
        (permissions.NotificationRequests, permissions.ExactAlarmRequests).Should().Be((1, 0));
    }

    [Fact]
    public async Task Today_warns_when_only_exact_alarms_missing()
    {
        var permissions = new FakePermissions(new ReminderPermissionStatus(true, false));
        var page = NewPage(permissions: permissions);
        await page.LoadCommand.ExecuteAsync(null);

        page.PermissionWarning.Should().Be(ExactAlarmsWarning);
        page.RequestPermissionCommand.Execute(null);
        (permissions.NotificationRequests, permissions.ExactAlarmRequests).Should().Be((0, 1));
    }

    [Fact]
    public async Task Today_has_no_warning_when_granted_or_without_port()
    {
        var granted = NewPage(permissions: new FakePermissions(new ReminderPermissionStatus(true, true)));
        await granted.LoadCommand.ExecuteAsync(null);
        var noPort = NewPage();
        await noPort.LoadCommand.ExecuteAsync(null);
        var noReminders = NewPage(new PlatformCapabilities(false, false, false, false),
            new FakePermissions(new ReminderPermissionStatus(false, false)));
        await noReminders.LoadCommand.ExecuteAsync(null);

        (granted.HasPermissionWarning, noPort.HasPermissionWarning, noReminders.HasPermissionWarning)
            .Should().Be((false, false, false));
        noPort.PermissionWarning.Should().BeNull();
    }

    [Fact]
    public async Task Today_rechecks_permissions_on_data_change()
    {
        var permissions = new FakePermissions(new ReminderPermissionStatus(false, false));
        var page = NewPage(permissions: permissions);
        await page.LoadCommand.ExecuteAsync(null);
        page.HasPermissionWarning.Should().BeTrue();

        permissions.Status = new ReminderPermissionStatus(true, true);
        _changes.NotifyChanged();
        await Task.Delay(200);

        page.HasPermissionWarning.Should().BeFalse();
    }

    [Fact]
    public async Task Today_warning_ignores_battery()
    {
        var page = NewPage(permissions: new FakePermissions(new ReminderPermissionStatus(true, true, false)));
        await page.LoadCommand.ExecuteAsync(null);

        page.HasPermissionWarning.Should().BeFalse();
    }

    private sealed class FakePermissions(ReminderPermissionStatus status) : IReminderPermissions
    {
        public ReminderPermissionStatus Status { get; set; } = status;
        public int NotificationRequests { get; private set; }
        public int ExactAlarmRequests { get; private set; }

        public ReminderPermissionStatus Get() => Status;

        public void RequestNotifications() => NotificationRequests++;

        public void RequestExactAlarms() => ExactAlarmRequests++;

        public void RequestBatteryUnrestricted()
        {
        }
    }

    private async Task<TodayPageViewModel> Loaded()
    {
        var page = NewPage();
        await page.LoadCommand.ExecuteAsync(null);
        return page;
    }

    private Task<Goal> Create(string title, Measure measure = Measure.Quantity, int target = 8, string? unit = "copos") =>
        GoalService.CreateAsync(new GoalDraft(title, Recurrence.Daily, target, "water", GoalColor.Green, 60,
            new TimeOnly(8, 0), new TimeOnly(20, 0), WeekDays.All, null, null, measure,
            measure == Measure.Quantity ? unit : null));

    private Task<Goal> CreateTagged(string title, params string[] tags) =>
        GoalService.CreateAsync(new GoalDraft(title, Recurrence.Daily, 1, "water", GoalColor.Green, 60,
            new TimeOnly(8, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Completion, null) with
        { Tags = tags });

    [Fact]
    public async Task Cards_carry_tag_chips_with_the_tag_colors()
    {
        await CreateTagged("Remédio", "medicamentos", "zeta");
        await CreateTagged("Sem tag");
        var page = NewPage();
        await page.LoadCommand.ExecuteAsync(null);

        var card = Card(page, "Remédio");
        card.HasTags.Should().BeTrue();
        card.Tags.Select(t => (t.Name, t.Color)).Should().Equal(("medicamentos", GoalColor.Purple), ("zeta", GoalColor.Pink));
        Card(page, "Sem tag").HasTags.Should().BeFalse();
        page.Filter.Chips.Select(c => c.Name).Should().Equal("medicamentos", "zeta");
    }

    [Fact]
    public async Task Card_shows_first_tag_and_count_of_the_rest()
    {
        await CreateTagged("Treino", "saúde", "treino", "zumba");
        var page = await Loaded();

        var card = Card(page, "Treino");
        (card.PrimaryTag!.Name, card.PrimaryTag.DisplayName, card.MoreTagsText, card.HasMoreTags)
            .Should().Be(("saúde", "Saúde", "+2", true));
        card.TagsText.Should().Be("Saúde, Treino, Zumba"); // a dica do "+2" mostra todas
    }

    [Fact]
    public async Task Card_without_tags_has_no_primary_tag()
    {
        await CreateTagged("Sem tag");
        var page = await Loaded();

        (Card(page, "Sem tag").PrimaryTag, Card(page, "Sem tag").HasMoreTags).Should().Be((null, false));
    }

    [Fact]
    public async Task Card_with_one_tag_has_no_more_text()
    {
        await CreateTagged("Remédio", "estudos");
        var page = await Loaded();

        (Card(page, "Remédio").PrimaryTag!.DisplayName, Card(page, "Remédio").MoreTagsText).Should().Be(("Estudos", null));
    }

    [Fact]
    public async Task Filter_does_not_change_week_percent_counters_or_mascot()
    {
        await CreateTagged("A", "x");
        await CreateTagged("B", "y");
        await CreateTagged("C", "y");
        var page = NewPage();
        await page.LoadCommand.ExecuteAsync(null);
        var before = (page.WeekPercent, page.InProgress, page.Completed, page.Mascot, page.IsEmpty, page.StreakValue);

        page.Filter.ToggleCommand.Execute(page.Filter.Chips.Single(c => c.Name == "x"));

        page.Goals.Count(g => g.IsShown).Should().Be(1);
        (page.WeekPercent, page.InProgress, page.Completed, page.Mascot, page.IsEmpty, page.StreakValue).Should().Be(before);
        page.Goals.Should().HaveCount(3);
    }

    [Fact]
    public async Task Selection_survives_reload_and_drops_when_the_last_goal_of_the_tag_is_completed()
    {
        await CreateTagged("A", "x");
        var b = await CreateTagged("B", "y");
        var page = NewPage();
        await page.LoadCommand.ExecuteAsync(null);
        page.Filter.ToggleCommand.Execute(page.Filter.Chips.Single(c => c.Name == "y"));

        await page.LoadCommand.ExecuteAsync(null);
        page.Filter.HasSelection.Should().BeTrue();
        Card(page, "A").IsShown.Should().BeFalse();

        // Meta arquivada sai da lista: a tag "y" some da linha, e o filtro se limpa.
        await GoalService.ArchiveAsync(b.Id);
        await page.LoadCommand.ExecuteAsync(null);

        page.Filter.HasSelection.Should().BeFalse();
        Card(page, "A").IsShown.Should().BeTrue();
    }

    private static TodayGoalViewModel Card(TodayPageViewModel page, string title) => page.Goals.Single(g => g.Title == title);

    // ---- Descrição e etapas (specs/Descricao_e_etapas_v1.md §4.6 e §4.7) ----

    private Task<Goal> CreateWithSteps(string title, int steps, string? description = null) =>
        GoalService.CreateAsync(new GoalDraft(title, Recurrence.Daily, 1, "book", GoalColor.Blue, 60,
            new TimeOnly(8, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Completion, null) with
        {
            Description = description,
            Steps = [.. Enumerable.Range(1, steps).Select(i => new GoalStep(Guid.NewGuid(), $"Etapa {i}"))],
        });

    private async Task<(TodayPageViewModel Page, GoalDetailsViewModel Details)> OpenDetails(string title)
    {
        var page = await Loaded();
        page.OpenDetailsCommand.Execute(Card(page, title));
        return (page, page.Details!);
    }

    [Fact]
    public async Task Card_shows_steps_counter_of_current_period()
    {
        var english = await CreateWithSteps("Inglês", 3);
        await CreateWithSteps("Remédio", 1);
        await Steps.SetAsync(english.Id, english.Steps[0].Id, true);
        // Marca de ontem é de outro período: não conta.
        var yesterday = new DateOnly(2026, 11, 3);
        await _stepChecks.SaveAsync(new StepCheck
        {
            Id = StepCheckIds.For(english.Id, english.Steps[1].Id, yesterday),
            GoalId = english.Id,
            StepId = english.Steps[1].Id,
            PeriodStart = yesterday,
            Checked = true,
            UpdatedAt = Now.AddDays(-1),
        });

        var page = await Loaded();

        var card = Card(page, "Inglês");
        (card.HasSteps, card.StepsDone, card.StepsText, card.HasDescriptionOnly, card.ShowsInfoLine)
            .Should().Be((true, 1, "1 de 3 etapas", false, true));
        card.CheckedSteps.Should().BeEquivalentTo([english.Steps[0].Id]);
        Card(page, "Remédio").StepsText.Should().Be("0 de 1 etapa");
    }

    [Fact]
    public async Task Card_with_description_only_shows_description_indicator()
    {
        await CreateWithSteps("Aula", 0, "Aula às 19h pelo Meet.");
        await CreateWithSteps("Inglês", 2, "Levar o caderno.");
        await CreateTagged("Nada");

        var page = await Loaded();

        var aula = Card(page, "Aula");
        (aula.HasDescriptionOnly, aula.HasSteps, aula.StepsText, aula.ShowsInfoLine)
            .Should().Be((true, false, null, true));
        (Card(page, "Inglês").HasDescriptionOnly, Card(page, "Inglês").HasSteps).Should().Be((false, true));
        (Card(page, "Nada").HasDescriptionOnly, Card(page, "Nada").ShowsInfoLine).Should().Be((false, false));
    }

    [Fact]
    public async Task OpenDetails_then_toggle_saves_and_card_counter_updates()
    {
        var english = await CreateWithSteps("Inglês", 3);
        var (page, details) = await OpenDetails("Inglês");
        details.Card.Should().BeSameAs(Card(page, "Inglês"));

        await details.ToggleStepCommand.ExecuteAsync(details.Steps[1]);

        page.Details.Should().BeSameAs(details);
        details.Card.Should().BeSameAs(Card(page, "Inglês"), "a recarga troca o cartão e os detalhes o acompanham");
        Card(page, "Inglês").StepsText.Should().Be("1 de 3 etapas");
        (details.StepsCounter, details.Steps[1].IsChecked, details.ErrorMessage).Should().Be(("1 de 3", true, null));
        page.ErrorMessage.Should().BeNull();
        _stepChecks.Checks.Should().ContainSingle(c => c.StepId == english.Steps[1].Id && c.Checked);

        await details.ToggleStepCommand.ExecuteAsync(details.Steps[1]);

        (Card(page, "Inglês").StepsText, details.StepsCounter).Should().Be(("0 de 3 etapas", "0 de 3"));
    }

    [Fact]
    public async Task Details_follow_reload_and_close_when_goal_leaves_today()
    {
        var english = await CreateWithSteps("Inglês", 2);
        var (page, details) = await OpenDetails("Inglês");

        // Mudança de fora (sincronização, outro aparelho): uma etapa nova e a descrição.
        await GoalService.UpdateAsync(english.Id, new GoalDraft("Inglês", Recurrence.Daily, 1, "book", GoalColor.Blue,
            60, new TimeOnly(8, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Completion, null) with
        {
            Description = "Aula às 19h.",
            Steps = [.. english.Steps, new GoalStep(Guid.NewGuid(), "Etapa 3")],
        });
        await page.LoadCommand.ExecuteAsync(null);

        page.Details.Should().BeSameAs(details);
        details.Card.Should().BeSameAs(Card(page, "Inglês"));
        (details.Steps.Count, details.StepsCounter, details.Description).Should().Be((3, "0 de 3", "Aula às 19h."));

        await GoalService.ArchiveAsync(english.Id);
        await page.LoadCommand.ExecuteAsync(null);

        page.Details.Should().BeNull();
    }

    [Fact]
    public async Task Day_rollover_with_details_open_shows_steps_unchecked()
    {
        var english = await CreateWithSteps("Inglês", 3);
        await Steps.SetAsync(english.Id, english.Steps[0].Id, true);
        var (page, details) = await OpenDetails("Inglês");
        details.StepsCounter.Should().Be("1 de 3");

        _time.Advance(TimeSpan.FromDays(1));
        await page.LoadCommand.ExecuteAsync(null);

        details.Steps.Select(s => s.IsChecked).Should().Equal(false, false, false);
        (details.StepsCounter, Card(page, "Inglês").StepsText).Should().Be(("0 de 3", "0 de 3 etapas"));
    }

    [Fact]
    public async Task EditFromDetails_opens_editor_and_close_returns_to_today()
    {
        await CreateWithSteps("Inglês", 2);
        var (page, _) = await OpenDetails("Inglês");
        page.EditFromDetailsCommand.CanExecute(null).Should().BeTrue();

        await page.EditFromDetailsCommand.ExecuteAsync(null);

        page.Details.Should().BeNull();
        (page.Editor!.Title, page.Editor.IsNew, page.Editor.BackText).Should().Be(("Inglês", false, "← Hoje"));

        page.Editor.CancelCommand.Execute(null);

        page.Editor.Should().BeNull();
        page.Goals.Should().ContainSingle(g => g.Title == "Inglês");
    }

    [Fact]
    public async Task Manage_tags_from_the_editor_opened_in_today_returns_to_today()
    {
        await CreateWithSteps("Inglês", 2);
        var navigator = new PageNavigator();
        var requests = new List<(SettingsSection, Type?)>();
        navigator.SettingsRequested += (section, returnTo) => requests.Add((section, returnTo));
        var page = NewPage(navigator: navigator);
        await page.LoadCommand.ExecuteAsync(null);
        page.OpenDetailsCommand.Execute(Card(page, "Inglês"));
        await page.EditFromDetailsCommand.ExecuteAsync(null);

        page.Editor!.ManageTagsCommand.Execute(null);

        requests.Should().Equal((SettingsSection.Tags, typeof(TodayPageViewModel)));
        page.Editor.Should().NotBeNull("o editor espera a volta das configurações");
    }

    [Fact]
    public async Task Return_to_today_reloads_tags_of_the_open_editor()
    {
        await SeedTagsAndGoal();
        var page = NewPage();
        await page.LoadCommand.ExecuteAsync(null);
        page.OpenDetailsCommand.Execute(Card(page, "Inglês"));
        await page.EditFromDetailsCommand.ExecuteAsync(null);
        var editor = page.Editor!;
        await editor.Tags.ReloadCommand.ExecuteAsync(null);
        editor.Tags.Chips.Select(c => c.Name).Should().Equal("estudos", "tarefas");

        var tags = new TagService(_tagRepo, _goals, _time);
        await tags.RenameAsync("estudos", "aulas");
        await tags.DeleteAsync("tarefas");
        page.Activate();

        await WaitUntilAsync(() => editor.Tags.Chips.Select(c => c.Name).SequenceEqual(["aulas"]));
    }

    [Fact]
    public async Task Data_change_with_open_editor_reloads_its_tags()
    {
        await SeedTagsAndGoal();
        var page = NewPage();
        await page.LoadCommand.ExecuteAsync(null);
        page.OpenDetailsCommand.Execute(Card(page, "Inglês"));
        await page.EditFromDetailsCommand.ExecuteAsync(null);
        var editor = page.Editor!;
        await editor.Tags.ReloadCommand.ExecuteAsync(null);

        await new TagService(_tagRepo, _goals, _time).DeleteAsync("tarefas");
        _changes.NotifyChanged();

        await WaitUntilAsync(() => editor.Tags.Chips.Select(c => c.Name).SequenceEqual(["estudos"]));
    }

    [Fact]
    public async Task Deactivate_closes_the_details()
    {
        await CreateWithSteps("Inglês", 2);
        var (page, _) = await OpenDetails("Inglês");

        page.Deactivate();

        page.Details.Should().BeNull();
    }

    private async Task SeedTagsAndGoal()
    {
        var tags = new TagService(_tagRepo, _goals, _time);
        await tags.CreateAsync("estudos");
        await tags.CreateAsync("tarefas");
        await CreateWithSteps("Inglês", 2);
    }

    [Fact]
    public async Task TryGoBack_cancels_editor_then_closes_details_then_returns_false()
    {
        await CreateWithSteps("Inglês", 2);
        var (page, _) = await OpenDetails("Inglês");
        await page.EditFromDetailsCommand.ExecuteAsync(null);

        page.TryGoBack().Should().BeTrue();
        page.Editor.Should().BeNull();

        page.OpenDetailsCommand.Execute(Card(page, "Inglês"));
        page.TryGoBack().Should().BeTrue();
        page.Details.Should().BeNull();

        page.TryGoBack().Should().BeFalse();
    }

    [Fact]
    public async Task Streak_tile_shows_top_current_streak_and_updates_when_today_is_met()
    {
        var goal = await Create("Água", Measure.Completion, 1);
        await _goals.UpdateAsync(goal with { CreatedAt = new DateTimeOffset(2026, 10, 31, 12, 0, 0, TimeSpan.Zero) });
        foreach (var day in new[] { 1, 2, 3 })
            await _checkins.AddAsync(new Checkin
            {
                Id = Guid.NewGuid(), GoalId = goal.Id, DoneAt = new DateTimeOffset(2026, 11, day, 13, 0, 0, TimeSpan.Zero),
                Amount = 1, UpdatedAt = Now,
            });

        var page = await Loaded();

        Assert.Equal((3, "dias", "Água"), (page.StreakValue, page.StreakUnit, page.StreakGoal));
        page.StreakTip.Should().Be("Sequência: 3 dias, Água");
        await page.CompleteCommand.ExecuteAsync(Card(page, "Água"));
        Assert.Equal(4, page.StreakValue);
    }

    /// <summary>Água com registro na terça e na quarta (hoje); Leitura só na quarta. As duas existem desde 31/10.</summary>
    private async Task SeedWeekProgress()
    {
        var created = new DateTimeOffset(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
        var water = await Create("Água");
        await _goals.UpdateAsync(water with { CreatedAt = created });
        var reading = await Create("Leitura");
        await _goals.UpdateAsync(reading with { CreatedAt = created });
        foreach (var (goal, day) in new[] { (water, 3), (water, 4), (reading, 4) })
            await _checkins.AddAsync(new Checkin
            {
                Id = Guid.NewGuid(), GoalId = goal.Id, DoneAt = new DateTimeOffset(2026, 11, day, 13, 0, 0, TimeSpan.Zero),
                Amount = 1, UpdatedAt = Now,
            });
    }

    [Fact]
    public async Task Week_bars_count_goals_with_progress_per_day()
    {
        await SeedWeekProgress();

        var page = await Loaded();

        page.HasWeekBars.Should().BeTrue();
        page.WeekBars.Select(b => b.Label).Should().Equal("Seg", "Ter", "Qua", "Qui", "Sex", "Sáb", "Dom");
        (page.WeekBars[1].BarHeight, page.WeekBars[2].BarHeight).Should().Be((40, 80));
    }

    [Fact]
    public async Task Week_bar_of_today_is_marked()
    {
        await SeedWeekProgress();

        var page = await Loaded();

        page.WeekBars.Select(b => b.IsToday).Should().Equal(false, false, true, false, false, false, false);
    }

    [Fact]
    public async Task Week_bars_without_progress_have_minimum_height()
    {
        await SeedWeekProgress();

        var page = await Loaded();

        page.WeekBars[0].BarHeight.Should().Be(4);
    }

    [Fact]
    public async Task Streak_tile_without_streak_shows_zero_days()
    {
        var page = await Loaded();

        Assert.Equal((0, "dias", (string?)null), (page.StreakValue, page.StreakUnit, page.StreakGoal));
        page.StreakTip.Should().Be("Sequência: 0 dias");
    }

    [Fact]
    public async Task Load_shows_goals_texts_and_week_summary()
    {
        var empty = await Loaded();
        empty.IsEmpty.Should().BeTrue();
        empty.EmptyMessage.Should().Be("Nenhuma meta para hoje. Crie uma em Metas.");

        var water = await Create("Água");
        await Create("Mesa", Measure.Completion, 1);
        await CheckinService.AdjustAsync(water.Id, 3);

        var page = await Loaded();

        page.IsEmpty.Should().BeFalse();
        var card = Card(page, "Água");
        (card.ProgressText, card.Fraction, card.IsMet, card.IsQuantity).Should().Be(("3 de 8 copos hoje", 0.375, false, true));
        Card(page, "Mesa").ProgressText.Should().Be("Pendente");
        (page.InProgress, page.Completed, page.WeekPercent).Should().Be((2, 0, 19)); // criadas hoje (quarta): só hoje conta → (3/8 + 0) / 2
    }

    [Fact]
    public async Task Increment_and_decrement_update_progress()
    {
        await Create("Água");
        var page = await Loaded();

        await page.IncrementCommand.ExecuteAsync(Card(page, "Água"));
        await page.IncrementCommand.ExecuteAsync(Card(page, "Água"));
        await page.DecrementCommand.ExecuteAsync(Card(page, "Água"));

        Card(page, "Água").ProgressText.Should().Be("1 de 8 copos hoje");
        page.ErrorMessage.Should().BeNull();
    }

    // ---- Recarga sem recriar os cartões: só o que mudou se mexe na tela ----

    [Fact]
    public async Task Marking_keeps_every_card_and_updates_the_marked_one()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromMinutes(1));
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        var before = page.Goals.ToList();
        var water = Card(page, "Água");
        var changed = new List<string?>();
        water.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await page.IncrementCommand.ExecuteAsync(water);

        page.Goals.Should().Equal(before);
        water.ProgressText.Should().Be("1 de 8 copos hoje");
        water.Fraction.Should().Be(1d / 8);
        changed.Should().Contain(nameof(TodayGoalViewModel.ProgressText));
    }

    [Fact]
    public async Task Completing_a_goal_keeps_its_card_and_marks_it_met()
    {
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        var desk = Card(page, "Mesa");
        var changed = new List<string?>();
        desk.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await page.CompleteCommand.ExecuteAsync(desk);

        page.Goals.Should().ContainSingle().Which.Should().BeSameAs(desk);
        (desk.IsMet, desk.InCompleted, desk.IsLeaving).Should().Be((true, true, true));
        changed.Should().Contain(nameof(TodayGoalViewModel.IsMet));
    }

    [Fact]
    public async Task A_change_from_outside_updates_the_cards_in_place()
    {
        var water = await Create("Água");
        var page = await Loaded();
        var card = Card(page, "Água");

        await CheckinService.AdjustAsync(water.Id, 2);
        _changes.NotifyChanged();
        await WaitUntilAsync(() => card.ProgressText == "2 de 8 copos hoje");

        page.Goals.Should().ContainSingle().Which.Should().BeSameAs(card);
    }

    [Fact]
    public async Task An_edited_goal_updates_its_card_in_place()
    {
        var water = await Create("Água");
        var page = await Loaded();
        var card = Card(page, "Água");
        var changed = new List<string?>();
        card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await GoalService.UpdateAsync(water.Id, new GoalDraft("Água filtrada", Recurrence.Daily, 10, "water",
            GoalColor.Blue, 60, new TimeOnly(8, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Quantity,
            "copos"));
        await page.LoadCommand.ExecuteAsync(null);

        page.Goals.Should().ContainSingle().Which.Should().BeSameAs(card);
        (card.Title, card.Color, card.ProgressText).Should().Be(("Água filtrada", GoalColor.Blue, "0 de 10 copos hoje"));
        changed.Should().Contain([nameof(TodayGoalViewModel.Title), nameof(TodayGoalViewModel.Color)]);
    }

    [Fact]
    public async Task A_new_goal_gets_a_card_in_creation_order_and_the_others_stay()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromMinutes(2));
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        var before = page.Goals.ToList();

        // Uma meta que chega (da sincronização, por exemplo) com data de criação entre as duas entra no meio.
        await _goals.AddAsync(SomeGoal("Ler", Now + TimeSpan.FromMinutes(1)));
        await page.LoadCommand.ExecuteAsync(null);

        page.Goals.Select(g => g.Title).Should().Equal("Água", "Ler", "Mesa");
        page.Goals[0].Should().BeSameAs(before[0]);
        page.Goals[2].Should().BeSameAs(before[1]);
    }

    private static Goal SomeGoal(string title, DateTimeOffset createdAt) => new()
    {
        Id = Guid.NewGuid(), Title = title, Recurrence = Recurrence.Daily, Target = 8, Measure = Measure.Quantity,
        Unit = "copos", Icon = "water", Color = GoalColor.Green, ReminderEveryMinutes = 60,
        ActiveFrom = new TimeOnly(8, 0), ActiveUntil = new TimeOnly(20, 0), ActiveDays = WeekDays.All,
        CreatedAt = createdAt, UpdatedAt = createdAt,
    };

    [Fact]
    public async Task A_goal_created_later_gets_its_card_at_the_end()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromMinutes(1));
        var desk = await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        var before = page.Goals.ToList();

        _time.Advance(TimeSpan.FromMinutes(1));
        await Create("Ler");
        await page.LoadCommand.ExecuteAsync(null);

        page.Goals.Select(g => g.Title).Should().Equal("Água", "Mesa", "Ler");
        page.Goals[0].Should().BeSameAs(before[0]);
        page.Goals[1].Should().BeSameAs(before[1]);
        page.Goals[1].Goal.Id.Should().Be(desk.Id);
    }

    [Fact]
    public async Task A_deleted_goal_loses_its_card_and_the_others_stay()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromMinutes(1));
        var desk = await Create("Mesa", Measure.Completion, 1);
        _time.Advance(TimeSpan.FromMinutes(1));
        await Create("Ler");
        var page = await Loaded();
        var (water, read) = (Card(page, "Água"), Card(page, "Ler"));

        await GoalService.DeleteAsync(desk.Id);
        await page.LoadCommand.ExecuteAsync(null);

        page.Goals.Should().Equal(water, read);
    }

    [Fact]
    public async Task A_reload_still_closes_the_value_panel_on_the_same_card()
    {
        await Create("Estudar", Measure.Duration, 3600);
        var page = await Loaded();
        var card = Card(page, "Estudar");
        page.OpenPanelCommand.Execute(card);
        card.PanelMinutesInput = 30;

        await page.ConfirmPanelCommand.ExecuteAsync(card);

        page.Goals.Should().ContainSingle().Which.Should().BeSameAs(card);
        (card.IsPanelOpen, card.PanelMinutesInput).Should().Be((false, null));
        card.ProgressText.Should().Be(Dur("30 min de 1 h hoje"));
    }

    [Fact]
    public async Task A_reload_keeps_the_task_being_typed_on_the_same_card()
    {
        var study = await Create("Estudar", Measure.Duration, 3600);
        await Timers.StartAsync(study.Id);
        var page = await Loaded();
        var card = Card(page, "Estudar");
        card.TaskInput = "Capítulo 3";

        _changes.NotifyChanged();
        await page.LoadCommand.ExecuteAsync(null);

        page.Goals.Should().ContainSingle().Which.Should().BeSameAs(card);
        card.TaskInput.Should().Be("Capítulo 3");
        card.HasTaskDraft.Should().BeTrue();
    }

    [Fact]
    public async Task Decrement_at_zero_shows_service_message_and_keeps_total()
    {
        await Create("Água");
        var page = await Loaded();

        await page.DecrementCommand.ExecuteAsync(Card(page, "Água"));

        page.ErrorMessage.Should().Be("Não dá para remover mais do que o registrado no período.");
        Card(page, "Água").ProgressText.Should().Be("0 de 8 copos hoje");
    }

    [Fact]
    public async Task Complete_then_uncomplete_completion_goal()
    {
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        EndDepartures();
        (Card(page, "Mesa").IsMet, Card(page, "Mesa").ProgressText, page.Completed).Should().Be((true, "Feito hoje", 1));

        await page.UncompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        Card(page, "Mesa").IsMet.Should().BeFalse();
    }

    // A barra e o texto andam no toque, sem esperar a gravação e a recarga do dia (a barra parecia atrasada).
    [Fact]
    public async Task Increment_moves_the_bar_and_text_before_the_write_finishes()
    {
        await Create("Água");
        var page = await Loaded();
        var card = Card(page, "Água");
        var gate = new TaskCompletionSource();
        _checkins.AddGate = gate.Task;

        var run = page.IncrementCommand.ExecuteAsync(card);

        (card.Fraction, card.ProgressText).Should().Be((0.125, "1 de 8 copos hoje"));
        gate.SetResult();
        await run;
        (Card(page, "Água").Fraction, Card(page, "Água").ProgressText).Should().Be((0.125, "1 de 8 copos hoje"));
    }

    [Fact]
    public async Task Complete_fills_the_bar_before_the_write_finishes()
    {
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        var card = Card(page, "Mesa");
        var gate = new TaskCompletionSource();
        _checkins.AddGate = gate.Task;

        var run = page.CompleteCommand.ExecuteAsync(card);

        (card.Fraction, card.ProgressText).Should().Be((1.0, "Feito hoje"));
        gate.SetResult();
        await run;
    }

    [Fact]
    public async Task Panel_moves_the_bar_by_the_typed_time_before_the_write_finishes()
    {
        await Create("Estudar", Measure.Duration, 3600);
        var page = await Loaded();
        var card = Card(page, "Estudar");
        page.OpenPanelCommand.Execute(card);
        card.PanelMinutesInput = 15;
        var gate = new TaskCompletionSource();
        _checkins.AddGate = gate.Task;

        var run = page.ConfirmPanelCommand.ExecuteAsync(card);

        (card.Fraction, card.ProgressText).Should().Be((0.25, Dur("15 min de 1 h hoje")));
        gate.SetResult();
        await run;
    }

    // Sem nada registrado, o "−" não tem para onde ir: a barra fica, e a mensagem do serviço aparece depois da recarga.
    [Fact]
    public async Task Decrement_at_zero_does_not_move_the_bar_ahead()
    {
        await Create("Água");
        var page = await Loaded();
        var card = Card(page, "Água");
        var gate = new TaskCompletionSource();
        _checkins.AddGate = gate.Task;

        var run = page.DecrementCommand.ExecuteAsync(card);

        (card.Fraction, card.ProgressText).Should().Be((0.0, "0 de 8 copos hoje"));
        gate.SetResult();
        await run;
    }

    // O erro de validação do painel não recarrega (o painel fica aberto com o erro): o cartão volta ao valor gravado.
    [Fact]
    public async Task Panel_validation_error_brings_the_bar_back()
    {
        await Create("Estudar", Measure.Duration, 3600);
        var page = await Loaded();
        var card = Card(page, "Estudar");
        page.OpenPanelCommand.Execute(card);
        card.PanelMinutesInput = 15;
        card.PanelNote = new string('a', 201);

        await page.ConfirmPanelCommand.ExecuteAsync(card);

        (card.Fraction, card.ProgressText, card.IsPanelOpen).Should().Be((0.0, Dur("0 min de 1 h hoje"), true));
    }

    // A gravação avisa o DataChangeNotifier, e a página já recarrega depois da ação: o aviso da própria escrita não
    // pode pedir uma segunda leitura do dia, que atrasava os cartões novos.
    [Fact]
    public async Task A_tap_reloads_the_day_once()
    {
        await Create("Água");
        // Como no app: o serviço de registros avisa o notificador a cada gravação.
        var page = NewPage(checkins: new CheckinService(_goals, _checkins, _time, _changes));
        await page.LoadCommand.ExecuteAsync(null);
        // Cada recarga reaplica o filtro de tags uma vez.
        var reloads = 0;
        page.Filter.Applied += (_, _) => reloads++;

        await page.IncrementCommand.ExecuteAsync(Card(page, "Água"));

        reloads.Should().Be(1);
    }

    [Fact]
    public async Task A_write_from_outside_the_page_still_reloads_the_day()
    {
        var water = await Create("Água");
        var page = await Loaded();

        await new CheckinService(_goals, _checkins, _time, _changes).AdjustAsync(water.Id, 2);

        await WaitUntilAsync(() => Card(page, "Água").ProgressText == "2 de 8 copos hoje");
    }

    [Fact]
    public async Task Panel_adds_minutes_as_seconds()
    {
        await Create("Estudar", Measure.Duration, 7200);
        var page = await Loaded();
        var card = Card(page, "Estudar");

        page.OpenPanelCommand.Execute(card);
        card.PanelHoursInput = 0;
        card.PanelMinutesInput = 25;
        await page.ConfirmPanelCommand.ExecuteAsync(card);

        _checkins.All.Last().Amount.Should().Be(1500);
    }

    // O NumericUpDown com Maximum="59" cortava o dígito: "90" virava 9 min sem aviso. Agora o campo aceita e o painel recusa.
    [Fact]
    public async Task Panel_refuses_minutes_above_59_instead_of_registering_another_value()
    {
        await Create("Estudar", Measure.Duration, 7200);
        var page = await Loaded();
        var card = Card(page, "Estudar");

        page.OpenPanelCommand.Execute(card);
        card.PanelMinutesInput = 90;
        await page.ConfirmPanelCommand.ExecuteAsync(card);

        (card.PanelError, card.IsPanelOpen).Should().Be(("Os minutos vão de 0 a 59.", true));
        _checkins.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Panel_removes_30_minutes_from_duration_goal()
    {
        var study = await Create("Estudar", Measure.Duration, 120 * 60);
        await CheckinService.AdjustAsync(study.Id, 90 * 60);
        var page = await Loaded();
        var card = Card(page, "Estudar");

        page.OpenPanelCommand.Execute(card);
        card.IsPanelOpen.Should().BeTrue();
        card.PanelRemoves = true;
        card.PanelMinutesInput = 30;
        card.PanelNote = "contei errado";
        await page.ConfirmPanelCommand.ExecuteAsync(card);

        Card(page, "Estudar").ProgressText.Should().Be(Dur("1 h de 2 h hoje"));
        _checkins.All.Last().Should().Match<Checkin>(c => c.Amount == -1800 && c.Note == "contei errado");
    }

    [Fact]
    public async Task Panel_does_not_open_for_quantity_goal()
    {
        await Create("Água");
        var page = await Loaded();
        var card = Card(page, "Água");

        page.OpenPanelCommand.Execute(card);

        card.IsPanelOpen.Should().BeFalse();
    }

    [Fact]
    public async Task Panel_with_empty_value_shows_informe_um_valor()
    {
        await Create("Estudar", Measure.Duration, 60);
        var page = await Loaded();
        var card = Card(page, "Estudar");

        page.OpenPanelCommand.Execute(card);
        await page.ConfirmPanelCommand.ExecuteAsync(card);

        card.PanelError.Should().Be("Informe um valor.");
        card.IsPanelOpen.Should().BeTrue();
        _checkins.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Panel_note_too_long_keeps_panel_open_with_error()
    {
        await Create("Estudar", Measure.Duration, 60);
        var page = await Loaded();
        var card = Card(page, "Estudar");

        page.OpenPanelCommand.Execute(card);
        card.PanelMinutesInput = 20;
        card.PanelNote = new string('a', 201);
        await page.ConfirmPanelCommand.ExecuteAsync(card);

        card.PanelError.Should().Be("A nota deve ter até 200 caracteres.");
        card.IsPanelOpen.Should().BeTrue();
        page.Goals.Should().Contain(card);
    }

    [Fact]
    public async Task Timer_start_ticks_elapsed_then_stop_suggests_the_time_and_register_adds_it()
    {
        await Create("Estudar", Measure.Duration, 3600);
        var page = await Loaded();

        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        Card(page, "Estudar").IsTimerRunning.Should().BeTrue();
        _time.Advance(TimeSpan.FromSeconds(25 * 60 + 40));
        Card(page, "Estudar").Elapsed.Should().Be("0:25:40");

        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        var stopped = Card(page, "Estudar");
        (stopped.IsTimerRunning, stopped.IsTimerStopped, stopped.StoppedHoursInput, stopped.StoppedMinutesInput, stopped.StoppedSecondsInput)
            .Should().Be((false, true, 0m, 25m, 40m));

        await page.RegisterTimerCommand.ExecuteAsync(stopped);

        var done = Card(page, "Estudar");
        (done.IsTimerStopped, done.ProgressText).Should().Be((false, Dur("25 min 40 s de 1 h hoje")));
        _checkins.All.Should().ContainSingle().Which.Amount.Should().Be(25 * 60 + 40);
    }

    [Fact]
    public async Task Reopened_page_shows_running_timer_from_started_at()
    {
        await Create("Estudar", Measure.Duration, 60);
        var first = await Loaded();
        await first.StartTimerCommand.ExecuteAsync(Card(first, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(7));

        var reopened = await Loaded();

        (Card(reopened, "Estudar").IsTimerRunning, Card(reopened, "Estudar").Elapsed).Should().Be((true, "0:07:00"));
    }

    [Fact]
    public async Task Reopened_page_shows_stopped_timer_with_frozen_minutes()
    {
        await Create("Estudar", Measure.Duration, 60);
        var first = await Loaded();
        await first.StartTimerCommand.ExecuteAsync(Card(first, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(10));
        await first.StopTimerCommand.ExecuteAsync(Card(first, "Estudar"));
        _time.Advance(TimeSpan.FromHours(1));

        var reopened = await Loaded();

        var card = Card(reopened, "Estudar");
        (card.IsTimerStopped, card.StoppedHoursInput, card.StoppedMinutesInput).Should().Be((true, 0m, 10m));
    }

    [Fact]
    public async Task Timer_stopped_today_keeps_the_plain_message()
    {
        await Create("Estudar", Measure.Duration, 60);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(10));
        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        Card(page, "Estudar").StoppedText.Should().Be("Cronômetro parado. Confira o tempo antes de registrar.");
    }

    [Fact]
    public async Task Timer_stopped_on_another_day_shows_when_it_stopped()
    {
        await Create("Estudar", Measure.Duration, 60);
        var first = await Loaded();
        await first.StartTimerCommand.ExecuteAsync(Card(first, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(10));
        await first.StopTimerCommand.ExecuteAsync(Card(first, "Estudar"));
        _time.Advance(TimeSpan.FromDays(3));

        var reopened = await Loaded();

        Card(reopened, "Estudar").StoppedText.Should().Be("Cronômetro parado em 04/11, 12:10. Confira o tempo antes de registrar.");
    }

    [Fact]
    public async Task Other_duration_goals_cannot_start_while_timer_exists()
    {
        await Create("Estudar", Measure.Duration, 3600);
        await Create("Violão", Measure.Duration, 1800);
        var page = await Loaded();
        Card(page, "Violão").CanStartTimer.Should().BeTrue();

        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        Card(page, "Violão").CanStartTimer.Should().BeFalse();
        Card(page, "Estudar").CanStartTimer.Should().BeFalse();
    }

    [Fact]
    public async Task Today_disables_play_and_shows_the_band_during_a_session()
    {
        var sessions = new InMemoryFocusSessionRepository(_checkins, _timers);
        var focus = new FocusService(_goals, sessions, _timers, CheckinService, new AppSettings(_settings), _time, _changes);
        var navigator = new PageNavigator();
        var shown = new List<Type>();
        navigator.Requested += shown.Add;
        await Create("Estudar", Measure.Duration, 60);
        var page = new TodayPageViewModel(new ProgressService(_goals, _checkins, _timers, _time), CheckinService,
            new TimerService(_goals, _timers, CheckinService, _time, _changes, sessions), GoalService, _time,
            new ReminderService(_goals, _checkins, _timers, _log, _notifications, new ReminderFormatter(), _time, Pause),
            _changes, Pause, focus: focus, navigator: navigator);
        await page.LoadCommand.ExecuteAsync(null);
        (Card(page, "Estudar").CanStartTimer, page.FocusBandText).Should().Be((true, null));

        await focus.StartAsync(FocusPlan.Default, null);
        await page.LoadCommand.ExecutionTask!;

        (Card(page, "Estudar").CanStartTimer, page.FocusBandText, page.HasFocusBand)
            .Should().Be((false, "Sessão de Pomodoro em andamento.", true));
        page.OpenTimePageCommand.Execute(null);
        shown.Should().Equal(typeof(TimePageViewModel));

        _time.Advance(TimeSpan.FromMinutes(1));
        await focus.EndAsync(); // sem meta, terminada à espera de destino: ainda é uma sessão, mas não está andando
        await page.LoadCommand.ExecutionTask!;
        (Card(page, "Estudar").CanStartTimer, page.FocusBandText).Should()
            .Be((false, "Pomodoro concluído. Escolha o destino do tempo na aba Tempo."));

        await focus.DiscardAsync();
        await page.LoadCommand.ExecutionTask!;
        (Card(page, "Estudar").CanStartTimer, page.FocusBandText, page.HasFocusBand).Should().Be((true, null, false));
    }

    [Fact]
    public async Task Archived_goal_with_timer_disappears_without_error()
    {
        var study = await Create("Estudar", Measure.Duration, 60);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        await GoalService.ArchiveAsync(study.Id);
        await page.LoadCommand.ExecuteAsync(null);
        _time.Advance(TimeSpan.FromSeconds(5)); // tick do cronômetro antigo não pode quebrar nada

        page.Goals.Should().BeEmpty();
        page.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task Unexpected_error_shows_generic_message()
    {
        await Create("Água");
        var page = await Loaded();
        _checkins.FailWritesWith = new IOException("disco cheio");

        await page.IncrementCommand.ExecuteAsync(Card(page, "Água"));

        page.ErrorMessage.Should().Be("Não foi possível registrar.");
    }

    // Revisão final #1: cronômetro de meta que não aparece hoje (ex.: dia inativo) pode ser parado e descartado.
    [Fact]
    public async Task Timer_of_goal_not_shown_today_appears_in_strip_and_can_be_stopped_and_discarded()
    {
        var weekend = await GoalService.CreateAsync(new GoalDraft("Fim de semana", Recurrence.Daily, 3600, "book", GoalColor.Purple, 60,
            new TimeOnly(8, 0), new TimeOnly(20, 0), WeekDays.Saturday | WeekDays.Sunday, null, null, Measure.Duration, null));
        await Create("Violão", Measure.Duration, 1800);
        await _timers.TryStartAsync(new ActiveTimer(weekend.Id, Now.AddSeconds(-(12 * 60 + 40))));

        var page = await Loaded();

        page.Goals.Select(g => g.Title).Should().Equal("Violão");
        (page.HasOffscreenTimer, page.OffscreenTimerText).Should().Be((true, "Cronômetro rodando em \"Fim de semana\" · 0:12:40"));
        Card(page, "Violão").CanStartTimer.Should().BeFalse();

        await page.StopOffscreenTimerCommand.ExecuteAsync(null);
        page.OffscreenTimerText.Should().Be(Dur("Cronômetro parado em \"Fim de semana\" · 12 min 40 s"));
        await page.DiscardOffscreenTimerCommand.ExecuteAsync(null);

        page.HasOffscreenTimer.Should().BeFalse();
        Card(page, "Violão").CanStartTimer.Should().BeTrue();
        page.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task Today_reloads_when_data_changes()
    {
        var water = await Create("Água");
        var page = await Loaded();

        await CheckinService.AdjustAsync(water.Id, 2); // escrita de fora da tela (ex.: notificação)
        _changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;

        Card(page, "Água").ProgressText.Should().Be("2 de 8 copos hoje");
    }

    [Fact]
    public async Task Card_shows_next_reminder_of_today()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(19)); // quinta, 07:00 em São Paulo: primeiro lembrete às 08:00

        var page = await Loaded();

        (Card(page, "Água").NextReminder, Card(page, "Água").HasNextReminder).Should().Be(("08:00", true));
    }

    [Fact]
    public async Task Card_without_reminder_today_shows_no_time()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(9)); // quarta, 21:00: janela (08–20h) já acabou

        var page = await Loaded();

        (Card(page, "Água").NextReminder, Card(page, "Água").HasNextReminder).Should().Be((null, false));
    }

    [Fact]
    public async Task Met_goal_card_shows_no_time()
    {
        await Create("Mesa", Measure.Completion, 1);
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(19)); // quinta, 07:00: as duas teriam lembrete às 08:00
        var page = await Loaded();

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        await page.LoadCommand.ExecutionTask!;

        (Card(page, "Mesa").IsMet, Card(page, "Mesa").HasNextReminder).Should().Be((true, false));
        Card(page, "Água").NextReminder.Should().Be("08:00");
    }

    [Fact]
    public async Task Date_text_is_long_weekday_and_month()
    {
        var page = await Loaded();

        page.DateText.Should().Be("Quarta-feira, 4 de novembro");
    }

    [Fact]
    public async Task Completed_label_agrees_with_count()
    {
        await Create("Mesa", Measure.Completion, 1);
        await Create("Cama", Measure.Completion, 1);
        var page = await Loaded();
        page.CompletedLabel.Should().Be("Concluída");

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        await page.LoadCommand.ExecutionTask!;
        EndDepartures();
        page.Completed.Should().Be(1);
        page.CompletedLabel.Should().Be("Concluída");

        await page.CompleteCommand.ExecuteAsync(Card(page, "Cama"));
        await page.LoadCommand.ExecutionTask!;
        EndDepartures();
        page.CompletedLabel.Should().Be("Concluídas");
    }

    [Fact]
    public async Task Next_notification_is_the_earliest_reminder_today()
    {
        await GoalService.CreateAsync(new GoalDraft("Leitura", Recurrence.Daily, 1, "book", GoalColor.Purple, 60,
            new TimeOnly(9, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Completion, null));
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(19)); // quinta, 07:00: Água às 08:00, Leitura às 09:00

        var page = await Loaded();

        (page.NextNotificationTitle, page.NextNotificationIn, page.HasNextNotification).Should().Be(("Água", "em 1 h", true));
        (page.NextNotificationWhen, page.HasReminderToday).Should().Be(("Hoje às 08:00", true));
    }

    private Task<Goal> CreateAt(string title, int hour) =>
        GoalService.CreateAsync(new GoalDraft(title, Recurrence.Daily, 1, "book", GoalColor.Purple, 60,
            new TimeOnly(hour, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Completion, null));

    /// <summary>Quinta, 07:00, com Água às 08:00, Leitura às 09:00 e Corrida às 10:00.</summary>
    private async Task<Goal[]> CreateCarouselGoals()
    {
        var agua = await CreateAt("Água", 8);
        var leitura = await CreateAt("Leitura", 9);
        var corrida = await CreateAt("Corrida", 10);
        _time.Advance(TimeSpan.FromHours(19));
        return [agua, leitura, corrida];
    }

    [Fact]
    public async Task Notifications_carousel_starts_at_the_earliest()
    {
        await CreateCarouselGoals();

        var page = await Loaded();

        (page.NotificationPositionText, page.NextNotificationTitle, page.HasManyNotifications).Should()
            .Be(("1 de 3", "Água", true));
        (page.CanShowPreviousNotification, page.CanShowNextNotification).Should().Be((false, true));
        page.Notifications.Select(n => n.Title).Should().Equal("Água", "Leitura", "Corrida");
    }

    // A View reserva a largura da pílula "em X" pela mais larga das posições de verdade, e não por um "em 23 h 59 min".
    [Fact]
    public async Task Notification_in_texts_list_the_today_positions_only()
    {
        // Das 05:00 às 06:00: às 07:00 o próximo disparo já é amanhã, sem "em X".
        await GoalService.CreateAsync(new GoalDraft("Cedo", Recurrence.Daily, 1, "book", GoalColor.Purple, 60,
            new TimeOnly(5, 0), new TimeOnly(6, 0), WeekDays.All, null, null, Measure.Completion, null));
        await CreateCarouselGoals();
        var page = await Loaded();
        page.Notifications.Should().HaveCount(4);

        page.NotificationInTexts.Should().Equal("em 1 h", "em 2 h", "em 3 h");
        var before = page.NotificationInTexts;
        page.ShowNextNotificationCommand.Execute(null);
        page.NotificationInTexts.Should().BeSameAs(before, "a lista só é trocada quando o texto muda");
    }

    [Fact]
    public async Task Show_next_and_previous_move_one_position_without_wrapping()
    {
        await CreateCarouselGoals();
        var page = await Loaded();

        page.ShowNextNotificationCommand.Execute(null);

        (page.NotificationPositionText, page.NextNotificationTitle).Should().Be(("2 de 3", "Leitura"));
        (page.NextNotificationWhen, page.NextNotificationIn).Should().Be(("Hoje às 09:00", "em 2 h"));
        page.ShowNextNotificationCommand.Execute(null);
        page.CanShowNextNotification.Should().BeFalse();
        page.ShowNextNotificationCommand.CanExecute(null).Should().BeFalse();
        page.ShowPreviousNotificationCommand.Execute(null);
        page.ShowPreviousNotificationCommand.Execute(null);
        page.NotificationPositionText.Should().Be("1 de 3");
        page.ShowPreviousNotificationCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Arrow_click_on_a_stale_card_after_every_reminder_fired_does_not_throw()
    {
        await CreateCarouselGoals();
        var page = await Loaded();
        page.Deactivate(); // sem o tique de 30 s: o cartão fica velho
        _time.Advance(TimeSpan.FromHours(5)); // 12:00: já passaram os três disparos de antes

        var act = () => page.ShowNextNotificationCommand.Execute(null);

        act.Should().NotThrow();
        (page.NotificationPositionText, page.HasNextNotification).Should().Be((null, false));
    }

    [Fact]
    public async Task Single_goal_has_no_position_and_no_arrows()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(19));

        var page = await Loaded();

        (page.NotificationPositionText, page.HasManyNotifications).Should().Be((null, false));
    }

    [Fact]
    public async Task Front_position_follows_the_new_earliest_when_it_fires()
    {
        await CreateCarouselGoals();
        var page = await Loaded();

        _time.Advance(TimeSpan.FromMinutes(90)); // 08:30: o disparo de Água passou; só o tique de 30 s

        (page.NotificationPositionText, page.NextNotificationTitle).Should().Be(("1 de 2", "Leitura"));
        page.NextNotificationTitle.Should().Be(page.Notifications[0].Title);
    }

    // Como os agendadores: o SyncAsync dispara o devido e o aviso de mudança recarrega a página.
    [Fact]
    public async Task Goal_that_fires_goes_to_the_end_of_the_carousel()
    {
        await CreateCarouselGoals();
        var page = await Loaded();
        _time.Advance(TimeSpan.FromMinutes(90)); // 08:30: o de Água (08:00, de hora em hora) é devido
        var scheduler = new ReminderService(_goals, _checkins, _timers, _log, _notifications, new ReminderFormatter(), _time, Pause);

        await scheduler.SyncAsync();
        await page.LoadCommand.ExecuteAsync(null);

        (page.NotificationPositionText, page.NextNotificationTitle).Should().Be(("1 de 3", "Leitura"));
        page.Notifications.Select(n => n.Title).Should().BeEquivalentTo("Água", "Leitura", "Corrida");
    }

    // A meta do meio dispara com o cartão nela, entre duas recargas: só o tique de 30 s.
    [Fact]
    public async Task Shown_middle_goal_that_fires_returns_to_the_front()
    {
        await CreateCarouselGoals();
        var page = await Loaded();
        page.ShowNextNotificationCommand.Execute(null);
        page.NextNotificationTitle.Should().Be("Leitura");

        _time.Advance(TimeSpan.FromMinutes(150)); // 09:30

        (page.NextNotificationTitle, page.HasManyNotifications, page.NotificationPositionText).Should().Be(("Corrida", false, null));
    }

    [Fact]
    public async Task Shown_goal_stays_when_the_order_changes()
    {
        var goals = await CreateCarouselGoals();
        var page = await Loaded();
        page.ShowNextNotificationCommand.Execute(null);
        page.NextNotificationTitle.Should().Be("Leitura");

        await GoalService.UpdateAsync(goals[0].Id, new GoalDraft("Água", Recurrence.Daily, 1, "water", GoalColor.Green,
            60, new TimeOnly(11, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Completion, null));
        await page.LoadCommand.ExecuteAsync(null);

        (page.NextNotificationTitle, page.NotificationPositionText).Should().Be(("Leitura", "1 de 3"));
    }

    [Fact]
    public async Task Shown_goal_leaving_the_list_returns_to_the_front()
    {
        var goals = await CreateCarouselGoals();
        var page = await Loaded();
        page.ShowNextNotificationCommand.Execute(null);

        await GoalService.ArchiveAsync(goals[1].Id);
        await page.LoadCommand.ExecuteAsync(null);

        (page.NotificationPositionText, page.NextNotificationTitle).Should().Be(("1 de 2", "Água"));
    }

    [Fact]
    public async Task Activate_returns_to_the_front()
    {
        await CreateCarouselGoals();
        var page = await Loaded();
        page.ShowNextNotificationCommand.Execute(null);

        page.Deactivate();
        page.Activate();
        await page.LoadCommand.ExecutionTask!;

        page.NotificationPositionText.Should().Be("1 de 3");
    }

    [Fact]
    public async Task Pause_hides_the_position_and_resume_opens_at_the_front()
    {
        await CreateCarouselGoals();
        var page = await Loaded();
        page.ShowNextNotificationCommand.Execute(null);
        var pause = new ReminderPause(_settings, _time);

        await pause.PauseAsync();
        await page.LoadCommand.ExecuteAsync(null);
        (page.HasManyNotifications, page.NotificationPositionText).Should().Be((false, null));

        await pause.ResumeAsync();
        await page.LoadCommand.ExecuteAsync(null);
        page.NotificationPositionText.Should().Be("1 de 3");
    }

    [Fact]
    public async Task Bell_dot_follows_the_earliest_not_the_shown()
    {
        await CreateAt("Água", 8);
        await GoalService.CreateAsync(new GoalDraft("Cedo", Recurrence.Daily, 1, "book", GoalColor.Purple, 60,
            new TimeOnly(6, 0), new TimeOnly(7, 0), WeekDays.All, null, null, Measure.Completion, null));
        _time.Advance(TimeSpan.FromHours(19) + TimeSpan.FromMinutes(30)); // 07:30: Cedo só volta amanhã
        var page = await Loaded();

        page.ShowNextNotificationCommand.Execute(null);

        (page.NextNotificationTitle, page.NextNotificationWhen).Should().Be(("Cedo", "Amanhã às 06:00"));
        page.HasReminderToday.Should().BeTrue();
    }

    [Fact]
    public async Task Next_notification_after_today_shows_the_day_and_no_countdown()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(9)); // quarta, 21:00: a janela (08–20h) de hoje acabou

        var page = await Loaded();

        (page.NextNotificationTitle, page.NextNotificationWhen, page.NextNotificationIn).Should()
            .Be(("Água", "Amanhã às 08:00", null));
        (page.HasNextNotification, page.HasNextNotificationIn, page.HasReminderToday).Should().Be((true, false, false));
        Card(page, "Água").HasNextReminder.Should().BeFalse();
    }

    [Theory]
    [InlineData(0, "Hoje às 08:00")]
    [InlineData(1, "Amanhã às 08:00")]
    [InlineData(3, "Sábado às 08:00")]
    [InlineData(6, "Terça-feira às 08:00")]
    [InlineData(7, "11 de novembro às 08:00")]
    public void When_text_names_the_day(int days, string expected) =>
        TodayPageViewModel.WhenText(new DateTime(2026, 11, 4, 8, 0, 0).AddDays(days), new DateOnly(2026, 11, 4))
            .Should().Be(expected);

    [Fact]
    public async Task Next_notification_hidden_when_paused()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(19));
        await new ReminderPause(_settings, _time).PauseAsync();

        var page = await Loaded();

        page.HasNextNotification.Should().BeFalse();
    }

    [Fact]
    public async Task Next_notification_moves_on_each_minute()
    {
        await GoalService.CreateAsync(new GoalDraft("Água", Recurrence.Daily, 8, "water", GoalColor.Green, 60,
            new TimeOnly(8, 0), new TimeOnly(8, 30), WeekDays.All, null, null, Measure.Quantity, "copos"));
        _time.Advance(TimeSpan.FromHours(19) + TimeSpan.FromMinutes(49)); // quinta, 07:49
        var page = await Loaded();
        page.NextNotificationIn.Should().Be("em 11 min");

        _time.Advance(TimeSpan.FromMinutes(1));
        page.NextNotificationIn.Should().Be("em 10 min");

        _time.Advance(TimeSpan.FromMinutes(11)); // 08:01: o único lembrete de hoje passou
        page.HasNextNotification.Should().BeFalse();
    }

    [Fact]
    public async Task Next_notification_stops_ticking_off_the_page_and_resumes_on_return()
    {
        await GoalService.CreateAsync(new GoalDraft("Água", Recurrence.Daily, 8, "water", GoalColor.Green, 60,
            new TimeOnly(8, 0), new TimeOnly(8, 30), WeekDays.All, null, null, Measure.Quantity, "copos"));
        _time.Advance(TimeSpan.FromHours(19) + TimeSpan.FromMinutes(49)); // quinta, 07:49
        var page = await Loaded();

        page.Deactivate();
        _time.Advance(TimeSpan.FromMinutes(1));
        page.NextNotificationIn.Should().Be("em 11 min", "fora do Hoje o relógio do cartão não anda");

        await page.LoadCommand.ExecuteAsync(null); // o que o Activate faz ao voltar
        page.NextNotificationIn.Should().Be("em 10 min");
        _time.Advance(TimeSpan.FromMinutes(1));
        page.NextNotificationIn.Should().Be("em 9 min");
    }

    [Theory]
    [InlineData(30, "agora")]
    [InlineData(11 * 60, "em 11 min")]
    [InlineData(60 * 60, "em 1 h")]
    [InlineData(75 * 60, "em 1 h 15 min")]
    public void Relative_in_reads_like_the_mockup(int seconds, string expected) =>
        TodayPageViewModel.RelativeIn(TimeSpan.FromSeconds(seconds)).Should().Be(expected);

    [Fact]
    public async Task Today_shows_paused_state_and_hides_upcoming()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(19)); // quinta, 07:00: haveria lembrete às 08:00
        await new ReminderPause(_settings, _time).PauseAsync();

        var page = await Loaded();

        (page.IsPaused, Card(page, "Água").HasNextReminder).Should().Be((true, false));
        page.PauseButtonText.Should().Be("Retomar lembretes");
        page.Goals.Should().ContainSingle(); // o resto da tela continua
    }

    [Fact]
    public async Task Notification_card_stays_while_paused_without_the_next()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(19));
        var page = await Loaded();
        (page.ShowNotificationCard, page.HasNextNotification).Should().Be((true, true));

        await page.TogglePauseCommand.ExecuteAsync(null);
        await page.LoadCommand.ExecutionTask!;

        // O cartão ao lado do sino diz "Lembretes pausados" e tem "Retomar" (decisão 21)
        (page.ShowNotificationCard, page.HasNextNotification).Should().Be((true, false));
    }

    [Fact]
    public async Task Notification_card_hides_without_reminders_and_without_pause()
    {
        var page = await Loaded();

        page.ShowNotificationCard.Should().BeFalse();
    }

    [Fact]
    public async Task Toggle_pause_pauses_then_resumes()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(19));
        var page = await Loaded();
        (page.IsPaused, page.PauseButtonText, Card(page, "Água").HasNextReminder).Should().Be((false, "Pausar lembretes", true));

        await page.TogglePauseCommand.ExecuteAsync(null);
        await page.LoadCommand.ExecutionTask!;
        (page.IsPaused, page.PauseButtonText, Card(page, "Água").HasNextReminder).Should().Be((true, "Retomar lembretes", false));
        (await Pause.GetAsync()).IsPaused.Should().BeTrue();

        await page.TogglePauseCommand.ExecuteAsync(null);
        await page.LoadCommand.ExecutionTask!;
        (page.IsPaused, page.PauseButtonText, Card(page, "Água").HasNextReminder).Should().Be((false, "Pausar lembretes", true));
    }

    [Fact]
    public async Task Without_pause_toggle_cannot_execute()
    {
        var page = new TodayPageViewModel(
            new ProgressService(_goals, _checkins, _timers, _time), CheckinService,
            new TimerService(_goals, _timers, CheckinService, _time), GoalService, _time,
            new ReminderService(_goals, _checkins, _timers, _log, _notifications, new ReminderFormatter(), _time), _changes);
        await page.LoadCommand.ExecuteAsync(null);

        (page.IsPaused, page.TogglePauseCommand.CanExecute(null)).Should().Be((false, false));
    }

    [Fact]
    public async Task Pause_is_available_without_upcoming_reminders()
    {
        await Create("Água");
        _time.Advance(TimeSpan.FromHours(9)); // quarta, 21:00: janela (08–20h) já acabou
        var page = await Loaded();
        (Card(page, "Água").HasNextReminder, page.CanPause, page.TogglePauseCommand.CanExecute(null)).Should().Be((false, true, true));

        await page.TogglePauseCommand.ExecuteAsync(null);
        await page.LoadCommand.ExecutionTask!;

        (page.IsPaused, page.CanPause).Should().Be((true, false));
        (await Pause.GetAsync()).IsPaused.Should().BeTrue();
    }

    [Fact]
    public async Task Mascot_follows_today_progress()
    {
        var page = await Loaded();
        page.Mascot.Pose.Should().Be(MascotPose.Sleeping);

        var water = await Create("Água");
        await Create("Mesa", Measure.Completion, 1);
        await page.LoadCommand.ExecuteAsync(null);
        page.Mascot.Pose.Should().Be(MascotPose.Idle);

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        (page.Mascot.Pose, page.Mascot.Message).Should().Be((MascotPose.Happy, "Falta pouco!"));

        await CheckinService.AdjustAsync(water.Id, 8);
        await page.LoadCommand.ExecuteAsync(null);
        page.Mascot.Pose.Should().Be(MascotPose.Celebrating);

        await page.UncompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        page.Mascot.Pose.Should().Be(MascotPose.Happy);
    }

    [Fact]
    public async Task Mascot_sleeps_while_paused()
    {
        await Create("Água");
        var page = await Loaded();
        page.Mascot.Pose.Should().Be(MascotPose.Idle);

        await page.TogglePauseCommand.ExecuteAsync(null);
        await page.LoadCommand.ExecuteAsync(null);
        page.Mascot.Pose.Should().Be(MascotPose.Sleeping);

        await page.TogglePauseCommand.ExecuteAsync(null);
        await page.LoadCommand.ExecuteAsync(null);
        page.Mascot.Pose.Should().Be(MascotPose.Idle);
    }

    [Fact]
    public async Task Mascot_shows_only_after_first_load()
    {
        await Create("Água");
        var page = NewPage();
        page.HasMascot.Should().BeFalse();

        await page.LoadCommand.ExecuteAsync(null);

        (page.HasMascot, page.Mascot.Pose).Should().Be((true, MascotPose.Idle));
    }

    [Fact]
    public async Task Mascot_stays_hidden_when_first_load_fails()
    {
        var page = NewPage();
        _goals.FailReadsWith = new IOException("x");

        await page.LoadCommand.ExecuteAsync(null);

        page.HasMascot.Should().BeFalse();
    }

    [Fact]
    public async Task Mascot_keeps_pose_when_load_fails()
    {
        var goal = await Create("Mesa", Measure.Completion, 1);
        await CheckinService.AdjustAsync(goal.Id, 1);
        var page = await Loaded();
        page.Mascot.Pose.Should().Be(MascotPose.Celebrating);

        _goals.FailReadsWith = new IOException("x");
        await page.LoadCommand.ExecuteAsync(null);

        (page.ErrorMessage, page.Mascot.Pose).Should().Be(("Não foi possível carregar o dia.", MascotPose.Celebrating));
    }

    // ---- Tarefa do cronômetro (specs/Tarefas_no_cronometro_v1.md) ----

    private async Task<TodayPageViewModel> RunningStudyAsync(string? task = null)
    {
        var goal = await Create("Estudar", Measure.Duration, 60, unit: null);
        await Timers.StartAsync(goal.Id);
        if (task is not null)
            await Timers.SetTaskAsync(task);
        return await Loaded();
    }

    [Fact]
    public async Task Running_item_shows_the_task_and_suggestions()
    {
        var goal = await Create("Estudar", Measure.Duration, 60, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 10, "Inglês");
        await Timers.StartAsync(goal.Id);
        await Timers.SetTaskAsync("Capítulo 3");

        var page = await Loaded();

        var card = Card(page, "Estudar");
        (card.TimerTask, card.TaskInput).Should().Be(("Capítulo 3", "Capítulo 3"));
        card.TaskSuggestions.Should().Contain("Inglês");
    }

    [Fact]
    public async Task Timer_started_from_a_reminder_has_an_empty_task_field()
    {
        var page = await RunningStudyAsync();
        var card = Card(page, "Estudar");
        card.TaskInput.Should().BeNull();

        card.TaskInput = " Ler ";
        await page.SaveTaskCommand.ExecuteAsync(card);

        (await _timers.GetAsync())!.Task.Should().Be("Ler");
        Card(page, "Estudar").TaskInput.Should().Be("Ler");
    }

    [Fact]
    public async Task Save_task_unchanged_does_not_write()
    {
        var page = await RunningStudyAsync("Ler");
        var calls = _timers.SetTaskCalls;
        var card = Card(page, "Estudar");

        card.TaskInput = "Ler ";
        await page.SaveTaskCommand.ExecuteAsync(card);

        _timers.SetTaskCalls.Should().Be(calls);
    }

    [Fact]
    public async Task Confirm_switch_registers_and_renames()
    {
        var page = await RunningStudyAsync("Inglês");
        _time.Advance(TimeSpan.FromMinutes(25));
        var card = Card(page, "Estudar");

        page.BeginSwitchTaskCommand.Execute(card);
        (card.IsSwitchingTask, card.TaskInput).Should().Be((true, null));
        card.TaskInput = "Capítulo 3";
        await page.ConfirmSwitchTaskCommand.ExecuteAsync(card);

        _checkins.All.Should().ContainSingle().Which.Should().Match<Checkin>(c => c.Amount == 25 * 60 && c.Note == "Inglês");
        var after = Card(page, "Estudar");
        (after.TimerTask, after.TaskInput, after.IsSwitchingTask).Should().Be(("Capítulo 3", "Capítulo 3", false));
    }

    [Fact]
    public async Task Cancel_switch_restores_the_current_name()
    {
        var page = await RunningStudyAsync("Inglês");
        var card = Card(page, "Estudar");
        page.BeginSwitchTaskCommand.Execute(card);
        card.TaskInput = "Outra";

        page.CancelSwitchTaskCommand.Execute(card);

        (card.IsSwitchingTask, card.TaskInput).Should().Be((false, "Inglês"));
    }

    [Fact]
    public async Task Stopped_timer_panel_starts_with_the_task_as_note()
    {
        var page = await RunningStudyAsync("Inglês");
        _time.Advance(TimeSpan.FromMinutes(10));

        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        Card(page, "Estudar").PanelNote.Should().Be("Inglês");
    }

    [Fact]
    public async Task Typing_survives_a_reload()
    {
        var page = await RunningStudyAsync("Inglês");
        var card = Card(page, "Estudar");
        page.BeginSwitchTaskCommand.Execute(card);
        card.TaskInput = "Rev";

        _changes.NotifyChanged(); // como uma sincronização ou outro processo faria

        var reloaded = Card(page, "Estudar");
        reloaded.Should().BeSameAs(card);
        (reloaded.TaskInput, reloaded.IsSwitchingTask).Should().Be(("Rev", true));

        await Timers.StopAsync();
        await page.LoadCommand.ExecuteAsync(null);
        await Timers.DiscardAsync();
        var goal = (await GoalService.ListAsync()).Single();
        await Timers.StartAsync(goal.Id);
        await page.LoadCommand.ExecuteAsync(null);

        (Card(page, "Estudar").TaskInput, Card(page, "Estudar").IsSwitchingTask).Should().Be((null, false));
    }

    [Fact]
    public async Task Switch_race_shows_the_error()
    {
        var page = await RunningStudyAsync("Inglês");
        _time.Advance(TimeSpan.FromMinutes(5));
        var card = Card(page, "Estudar");
        page.BeginSwitchTaskCommand.Execute(card);
        card.TaskInput = "B";
        await Timers.DiscardAsync(); // o "Parar" ou o "Descartar" de outro processo

        await page.ConfirmSwitchTaskCommand.ExecuteAsync(card);

        page.ErrorMessage.Should().Be("O cronômetro mudou. Confira em Hoje.");
        _checkins.All.Should().BeEmpty();
        (await _timers.GetAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Stop_keeps_the_task_typed_but_not_saved()
    {
        // Tocar ■ com o campo em edição: o toque não pode depender de o campo ter gravado antes.
        var page = await RunningStudyAsync("Inglês");
        Card(page, "Estudar").TaskInput = "Gramática";

        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        (await _timers.GetAsync())!.Task.Should().Be("Gramática");
        Card(page, "Estudar").PanelNote.Should().Be("Gramática");
    }

    [Fact]
    public async Task Begin_switch_saves_the_task_typed_first()
    {
        var page = await RunningStudyAsync("Inglês");
        Card(page, "Estudar").TaskInput = "Gramática";

        page.BeginSwitchTaskCommand.Execute(Card(page, "Estudar"));

        (await _timers.GetAsync())!.Task.Should().Be("Gramática");
        var card = Card(page, "Estudar");
        card.IsSwitchingTask.Should().BeTrue();
        card.TaskInput.Should().BeNullOrEmpty();
    }

    // ---- Campo da tarefa com estados (specs/Tarefas_no_cronometro_v1.md §7.1) ----

    [Fact]
    public async Task Saved_task_shows_as_label()
    {
        var page = await RunningStudyAsync("Inglês");

        var card = Card(page, "Estudar");
        (card.ShowsTaskLabel, card.ShowsTaskField, card.TaskLabel).Should().Be((true, false, "▸ Inglês"));
    }

    [Fact]
    public async Task Running_timer_without_task_shows_the_field_with_confirm()
    {
        var page = await RunningStudyAsync();

        var card = Card(page, "Estudar");
        (card.ShowsTaskLabel, card.ShowsTaskField, card.ShowsConfirmTask, card.IsEditingTask).Should().Be((false, true, true, false));
    }

    [Fact]
    public async Task Edit_task_opens_the_field_with_the_current_name()
    {
        var page = await RunningStudyAsync("Inglês");
        var card = Card(page, "Estudar");

        page.BeginEditTaskCommand.Execute(card);

        (card.ShowsTaskLabel, card.ShowsTaskField, card.ShowsConfirmTask, card.TaskInput).Should().Be((false, true, true, "Inglês"));
    }

    [Fact]
    public async Task Confirm_edit_saves_and_closes()
    {
        var page = await RunningStudyAsync("Inglês");
        var card = Card(page, "Estudar");
        page.BeginEditTaskCommand.Execute(card);
        card.TaskInput = "Leitura";

        await page.SaveTaskCommand.ExecuteAsync(card);

        var after = Card(page, "Estudar");
        (after.TimerTask, after.IsEditingTask, after.ShowsTaskLabel).Should().Be(("Leitura", false, true));
    }

    [Fact]
    public async Task Confirm_unchanged_edit_closes_without_writing()
    {
        var page = await RunningStudyAsync("Inglês");
        var calls = _timers.SetTaskCalls;
        var card = Card(page, "Estudar");
        page.BeginEditTaskCommand.Execute(card);

        await page.SaveTaskCommand.ExecuteAsync(card);

        (card.IsEditingTask, card.ShowsTaskLabel).Should().Be((false, true));
        _timers.SetTaskCalls.Should().Be(calls);
    }

    [Fact]
    public async Task Cancel_edit_restores_the_name()
    {
        var page = await RunningStudyAsync("Inglês");
        var card = Card(page, "Estudar");
        page.BeginEditTaskCommand.Execute(card);
        card.TaskInput = "Outra";

        page.CancelEditTaskCommand.Execute(card);

        (card.IsEditingTask, card.TaskInput, card.ShowsTaskLabel).Should().Be((false, "Inglês", true));
    }

    [Fact]
    public async Task Reload_keeps_the_task_being_edited()
    {
        var page = await RunningStudyAsync("Inglês");
        var card = Card(page, "Estudar");
        page.BeginEditTaskCommand.Execute(card);
        card.TaskInput = "Lei";

        _changes.NotifyChanged();

        var reloaded = Card(page, "Estudar");
        reloaded.Should().BeSameAs(card);
        (reloaded.IsEditingTask, reloaded.TaskInput).Should().Be((true, "Lei"));
    }

    [Fact]
    public async Task Reload_keeps_an_unchanged_edit_open()
    {
        var page = await RunningStudyAsync("Inglês");
        page.BeginEditTaskCommand.Execute(Card(page, "Estudar"));

        _changes.NotifyChanged();

        (Card(page, "Estudar").IsEditingTask, Card(page, "Estudar").TaskInput).Should().Be((true, "Inglês"));
    }

    // ---- Trechos de hoje no cartão (specs/Tarefas_no_cronometro_v1.md §7.2) ----

    private async Task<Goal> StudyWithRecordsAsync()
    {
        var goal = await Create("Estudar", Measure.Duration, 3600, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 25 * 60, "Inglês");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CheckinService.AdjustAsync(goal.Id, 12 * 60);
        return goal;
    }

    private static IEnumerable<(string Name, string Text)> Rows(TodayGoalViewModel card) =>
        card.Chunks.Select(c => (c.Name, c.Text));

    [Fact]
    public async Task Row_panels_open_with_the_ellipsis_and_stay_while_chunks_are_open()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var card = Card(page, "Estudar");
        card.ShowsRowPanels.Should().BeFalse(); // na linha do desktop, a faixa dos trechos não fica à vista

        page.OpenPanelCommand.Execute(card);
        (card.ShowsRowPanels, card.HasChunks).Should().Be((true, true));

        page.ToggleChunksCommand.Execute(card);
        page.CancelPanelCommand.Execute(card);
        card.ShowsRowPanels.Should().BeTrue();

        page.ToggleChunksCommand.Execute(card);
        card.ShowsRowPanels.Should().BeFalse();
    }

    [Fact]
    public async Task Duration_card_lists_todays_records_newest_first()
    {
        await StudyWithRecordsAsync();

        var card = Card(await Loaded(), "Estudar");

        Rows(card).Should().Equal(("Sem nome", Dur("12 min")), ("Inglês", Dur("25 min")));
        (card.HasChunks, card.ChunksHeader, card.IsChunksOpen).Should().Be((true, Dur("Hoje · 37 min"), false));
        card.Chunks.Should().OnlyContain(c => c.CanEdit && !c.IsRunning);
    }

    [Fact]
    public async Task Card_shows_seconds_in_progress_header_and_chunks()
    {
        var goal = await Create("Estudar", Measure.Duration, 9000, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 4200, "Projeto");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CheckinService.AdjustAsync(goal.Id, 160, "Revisar capítulo 3");

        var card = Card(await Loaded(), "Estudar");

        card.ProgressText.Should().Be(Dur("1 h 12 min 40 s de 2 h 30 min hoje"));
        card.ChunksHeader.Should().Be(Dur("Hoje · 1 h 12 min 40 s"));
        Rows(card).Should().Equal(("Revisar capítulo 3", Dur("2 min 40 s")), ("Projeto", Dur("1 h 10 min")));
    }

    [Fact]
    public async Task Card_without_records_today_has_no_list()
    {
        await Create("Estudar", Measure.Duration, 60, unit: null);
        var water = await Create("Água");
        await CheckinService.AdjustAsync(water.Id, 2);

        var page = await Loaded();

        (Card(page, "Estudar").HasChunks, Card(page, "Água").HasChunks).Should().Be((false, false));
    }

    [Fact]
    public async Task Running_chunk_comes_first_and_is_not_editable()
    {
        var goal = await StudyWithRecordsAsync();
        await Timers.StartAsync(goal.Id);
        await Timers.SetTaskAsync("Leitura");
        _time.Advance(TimeSpan.FromMinutes(3));

        var card = Card(await Loaded(), "Estudar");

        var running = card.Chunks[0];
        (running.IsRunning, running.CanEdit, running.Name, running.Text, running.CheckinId).Should().Be((true, false, "Leitura", "0:03:00", null));
        card.ChunksHeader.Should().Be(Dur("Hoje · 37 min"));
        _time.Advance(TimeSpan.FromSeconds(5));
        card.UpdateElapsed();
        running.Text.Should().Be("0:03:05");
    }

    [Fact]
    public async Task Compensation_record_is_not_editable()
    {
        var goal = await Create("Estudar", Measure.Duration, 60, unit: null);
        await _checkins.AddAsync(new Checkin
        {
            Id = Guid.CreateVersion7(), GoalId = goal.Id, DoneAt = Now, Amount = 5, UpdatedAt = Now,
            Compensation = new Compensation(new DateOnly(2026, 11, 4), []),
        });

        Card(await Loaded(), "Estudar").Chunks.Should().ContainSingle().Which.CanEdit.Should().BeFalse();
    }

    [Fact]
    public async Task Negative_record_shows_with_minus()
    {
        var goal = await StudyWithRecordsAsync();
        _time.Advance(TimeSpan.FromMinutes(1));
        await CheckinService.AdjustAsync(goal.Id, -5 * 60);

        var card = Card(await Loaded(), "Estudar");

        (card.Chunks[0].Text, card.ChunksHeader).Should().Be((Dur("-5 min"), Dur("Hoje · 32 min")));
    }

    [Fact]
    public async Task Toggle_survives_reload()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();

        page.ToggleChunksCommand.Execute(Card(page, "Estudar"));
        _changes.NotifyChanged();

        Card(page, "Estudar").IsChunksOpen.Should().BeTrue();
        page.ToggleChunksCommand.Execute(Card(page, "Estudar"));
        _changes.NotifyChanged();
        Card(page, "Estudar").IsChunksOpen.Should().BeFalse();
    }

    [Fact]
    public async Task Edit_chunk_prefills_and_closes_other_editors()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var (unnamed, english) = (Card(page, "Estudar").Chunks[0], Card(page, "Estudar").Chunks[1]);

        page.EditChunkCommand.Execute(unnamed);
        page.EditChunkCommand.Execute(english);

        unnamed.IsEditing.Should().BeFalse();
        (english.IsEditing, english.HoursInput, english.MinutesInput, english.NoteInput).Should().Be((true, 0m, 25m, "Inglês"));
        page.CancelChunkEditCommand.Execute(english);
        english.IsEditing.Should().BeFalse();
    }

    [Fact]
    public async Task Save_chunk_replaces_the_record()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var english = Card(page, "Estudar").Chunks[1];
        page.EditChunkCommand.Execute(english);
        english.MinutesInput = 20;
        english.NoteInput = "Inglês 2";

        await page.SaveChunkCommand.ExecuteAsync(english);

        var card = Card(page, "Estudar");
        (card.ChunksHeader, card.Chunks.Any(c => c.IsEditing)).Should().Be((Dur("Hoje · 32 min"), false));
        Rows(card).Should().Contain(("Inglês 2", Dur("20 min")));
    }

    [Fact]
    public async Task Save_chunk_refuses_seconds_above_59()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var english = Card(page, "Estudar").Chunks[1];
        page.EditChunkCommand.Execute(english);
        english.SecondsInput = 75;

        await page.SaveChunkCommand.ExecuteAsync(english);

        (english.Error, english.IsEditing).Should().Be(("Os segundos vão de 0 a 59.", true));
        Rows(Card(page, "Estudar")).Should().Contain(("Inglês", Dur("25 min")));
    }

    [Fact]
    public async Task Register_stopped_timer_refuses_minutes_above_59()
    {
        await Create("Estudar", Measure.Duration, 3600);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(10));
        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        var stopped = Card(page, "Estudar");
        stopped.StoppedMinutesInput = 120;

        await page.RegisterTimerCommand.ExecuteAsync(stopped);

        (stopped.PanelError, stopped.IsTimerStopped).Should().Be(("Os minutos vão de 0 a 59.", true));
        _checkins.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_chunk_removes_it()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var unnamed = Card(page, "Estudar").Chunks[0];
        page.EditChunkCommand.Execute(unnamed);

        await page.DeleteChunkCommand.ExecuteAsync(unnamed);

        Rows(Card(page, "Estudar")).Should().Equal(("Inglês", Dur("25 min")));
    }

    [Fact]
    public async Task Chunk_error_stays_in_the_editor()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var unnamed = Card(page, "Estudar").Chunks[0];
        page.EditChunkCommand.Execute(unnamed);
        await _checkins.DeleteAsync(unnamed.CheckinId!.Value); // outro aparelho apagou

        unnamed.MinutesInput = 10;
        await page.SaveChunkCommand.ExecuteAsync(unnamed);

        (unnamed.IsEditing, unnamed.Error, page.ErrorMessage).Should().Be((true, "O registro mudou. Confira em Hoje.", null));
    }

    [Fact]
    public async Task Reload_keeps_the_open_chunk_editor()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var english = Card(page, "Estudar").Chunks[1];
        page.EditChunkCommand.Execute(english);
        (english.HoursInput, english.MinutesInput) = (1, 18);

        _changes.NotifyChanged();

        var reloaded = Card(page, "Estudar").Chunks[1];
        reloaded.Should().BeSameAs(english, "os registros não mudaram: a lista de trechos fica");
        (reloaded.IsEditing, reloaded.HoursInput, reloaded.MinutesInput, reloaded.NoteInput).Should().Be((true, 1m, 18m, "Inglês"));
    }

    [Fact]
    public async Task Empty_time_fields_show_inform_value()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var english = Card(page, "Estudar").Chunks[1];
        page.EditChunkCommand.Execute(english);
        (english.HoursInput, english.MinutesInput, english.SecondsInput) = (null, null, null);

        await page.SaveChunkCommand.ExecuteAsync(english);

        english.Error.Should().Be("Informe um valor.");
        _checkins.All.Should().HaveCount(2);
    }

    [Fact]
    public async Task Chunk_editor_works_in_hours_minutes_and_seconds()
    {
        var goal = await Create("Estudar", Measure.Duration, 300 * 60, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 150 * 60, "Projeto");
        var page = await Loaded();
        var chunk = Card(page, "Estudar").Chunks.Single();
        chunk.Text.Should().Be(Dur("2 h 30 min"));

        page.EditChunkCommand.Execute(chunk);
        (chunk.HoursInput, chunk.MinutesInput).Should().Be((2m, 30m));
        (chunk.HoursInput, chunk.MinutesInput) = (3, null);
        await page.SaveChunkCommand.ExecuteAsync(chunk);

        Rows(Card(page, "Estudar")).Should().Equal(("Projeto", Dur("3 h")));
    }

    [Fact]
    public async Task Stopped_timer_is_reviewed_in_hours_and_minutes()
    {
        await Create("Estudar", Measure.Duration, 300 * 60, unit: null);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(125));
        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        var stopped = Card(page, "Estudar");
        (stopped.StoppedHoursInput, stopped.StoppedMinutesInput).Should().Be((2m, 5m));
        (stopped.StoppedHoursInput, stopped.StoppedMinutesInput) = (1, null);
        await page.RegisterTimerCommand.ExecuteAsync(stopped);

        Card(page, "Estudar").ProgressText.Should().Be(Dur("1 h de 5 h hoje"));
        _checkins.All.Should().ContainSingle().Which.Amount.Should().Be(3600);
    }

    [Fact]
    public async Task Chunk_editor_saved_unchanged_keeps_exact_seconds()
    {
        var goal = await Create("Estudar", Measure.Duration, 3600, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 160, "Revisar capítulo 3");
        var page = await Loaded();
        var chunk = Card(page, "Estudar").Chunks.Single();
        var id = chunk.CheckinId;

        page.EditChunkCommand.Execute(chunk);
        (chunk.HoursInput, chunk.MinutesInput, chunk.SecondsInput).Should().Be((0m, 2m, 40m));
        await page.SaveChunkCommand.ExecuteAsync(chunk);

        chunk.Error.Should().BeNull();
        _checkins.All.Should().ContainSingle().Which.Should().Match<Checkin>(c => c.Id == id && c.Amount == 160);
    }

    [Fact]
    public async Task Negative_chunk_editor_keeps_the_sign_and_the_seconds()
    {
        var goal = await StudyWithRecordsAsync();
        _time.Advance(TimeSpan.FromMinutes(1));
        await CheckinService.AdjustAsync(goal.Id, -160);
        var page = await Loaded();
        var negative = Card(page, "Estudar").Chunks[0];
        var id = negative.CheckinId;

        page.EditChunkCommand.Execute(negative);
        (negative.HoursInput, negative.MinutesInput, negative.SecondsInput).Should().Be((0m, 2m, 40m));
        await page.SaveChunkCommand.ExecuteAsync(negative);

        negative.Error.Should().BeNull();
        _checkins.All.Should().ContainSingle(c => c.Amount < 0).Which.Should().Match<Checkin>(c => c.Id == id && c.Amount == -160);

        var reloaded = Card(page, "Estudar").Chunks[0];
        page.EditChunkCommand.Execute(reloaded);
        (reloaded.HoursInput, reloaded.MinutesInput, reloaded.SecondsInput) = (0, 3, 5);
        await page.SaveChunkCommand.ExecuteAsync(reloaded);

        reloaded.Error.Should().BeNull();
        _checkins.All.Should().ContainSingle(c => c.Amount < 0).Which.Amount.Should().Be(-185);
        Rows(Card(page, "Estudar")).First().Should().Be(("Sem nome", Dur("-3 min 5 s")));
    }

    [Fact]
    public async Task Chunk_editor_saves_seconds()
    {
        var goal = await Create("Estudar", Measure.Duration, 3600, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 160, "Revisar capítulo 3");
        var page = await Loaded();
        var chunk = Card(page, "Estudar").Chunks.Single();

        page.EditChunkCommand.Execute(chunk);
        (chunk.MinutesInput, chunk.SecondsInput) = (3, 5);
        await page.SaveChunkCommand.ExecuteAsync(chunk);

        _checkins.All.Should().ContainSingle().Which.Amount.Should().Be(185);
        Rows(Card(page, "Estudar")).Should().Equal(("Revisar capítulo 3", Dur("3 min 5 s")));
    }

    [Fact]
    public async Task Chunk_editor_accepts_only_seconds()
    {
        var goal = await Create("Estudar", Measure.Duration, 3600, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 160);
        var page = await Loaded();
        var chunk = Card(page, "Estudar").Chunks.Single();

        page.EditChunkCommand.Execute(chunk);
        (chunk.HoursInput, chunk.MinutesInput, chunk.SecondsInput) = (null, null, 45);
        await page.SaveChunkCommand.ExecuteAsync(chunk);

        _checkins.All.Should().ContainSingle().Which.Amount.Should().Be(45);
    }

    [Fact]
    public async Task Reload_keeps_the_typed_seconds_of_the_chunk_editor()
    {
        await StudyWithRecordsAsync();
        var page = await Loaded();
        var english = Card(page, "Estudar").Chunks[1];
        page.EditChunkCommand.Execute(english);
        english.SecondsInput = 7;

        _changes.NotifyChanged();

        Card(page, "Estudar").Chunks[1].SecondsInput.Should().Be(7m);
    }

    [Fact]
    public async Task Stopped_timer_review_shows_and_registers_seconds()
    {
        await Create("Estudar", Measure.Duration, 3600, unit: null);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        _time.Advance(TimeSpan.FromSeconds(160) + TimeSpan.FromMilliseconds(700));
        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        var stopped = Card(page, "Estudar");
        (stopped.StoppedHoursInput, stopped.StoppedMinutesInput, stopped.StoppedSecondsInput).Should().Be((0m, 2m, 40m));
        await page.RegisterTimerCommand.ExecuteAsync(stopped);

        _checkins.All.Should().ContainSingle().Which.Amount.Should().Be(160);
        Card(page, "Estudar").ProgressText.Should().Be(Dur("2 min 40 s de 1 h hoje"));
    }

    [Fact]
    public async Task Stopped_timer_accepts_only_seconds()
    {
        await Create("Estudar", Measure.Duration, 3600, unit: null);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(10));
        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        var stopped = Card(page, "Estudar");
        (stopped.StoppedHoursInput, stopped.StoppedMinutesInput, stopped.StoppedSecondsInput) = (null, null, 30);

        await page.RegisterTimerCommand.ExecuteAsync(stopped);

        _checkins.All.Should().ContainSingle().Which.Amount.Should().Be(30);
    }

    [Fact]
    public async Task Stopped_timer_without_time_asks_for_a_value()
    {
        await Create("Estudar", Measure.Duration, 60, unit: null);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(10));
        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        var stopped = Card(page, "Estudar");
        (stopped.StoppedHoursInput, stopped.StoppedMinutesInput, stopped.StoppedSecondsInput) = (null, null, null);

        await page.RegisterTimerCommand.ExecuteAsync(stopped);

        (stopped.PanelError, Card(page, "Estudar").IsTimerStopped).Should().Be(("Informe um valor.", true));
    }

    // ---- Vista das concluídas no Hoje (specs/Concluidas_no_Hoje_v1.md) ----

    private async Task<TodayPageViewModel> WithOneMetAsync()
    {
        await Create("Mesa", Measure.Completion, 1);
        await Create("Água");
        var page = await Loaded();
        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        EndDepartures();
        return page;
    }

    /// <summary>Deixa terminar as partidas em curso: o cartão passa à outra vista e as contagens mudam.</summary>
    private void EndDepartures() => _time.Advance(TodayListMotion.Departure);

    [Fact]
    public async Task Opens_on_the_in_progress_view_and_lists_only_unmet_goals()
    {
        var page = await WithOneMetAsync();

        page.ShowCompleted.Should().BeFalse();
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Água");
    }

    [Fact]
    public async Task Completed_tile_switches_to_the_met_goals()
    {
        var page = await WithOneMetAsync();

        page.ShowCompleted = true;

        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Mesa");
        (page.ListTitle, page.ListTitleWide).Should().Be(("Concluídas hoje", "Concluídas hoje"));
        page.IsInProgressView.Should().BeFalse();
        page.ShowCompleted = false;
        (page.ListTitle, page.ListTitleWide).Should().Be(("Metas de hoje", "Suas metas de hoje"));
        page.IsInProgressView.Should().BeTrue();
    }

    [Fact]
    public async Task Activate_returns_to_the_in_progress_view()
    {
        var page = await WithOneMetAsync();
        page.ShowCompleted = true;

        page.Activate();
        await WaitUntilAsync(() => !page.ShowCompleted && page.Goals.Count > 0);

        page.ShowCompleted.Should().BeFalse();
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Água");
    }

    // Cronômetro ligado (rodando ou parado à espera de decisão): o cartão fica na vista em que estava até o cronômetro
    // acabar (revisão final #1). Antes, um cronômetro numa meta cumprida a mandava para "Em andamento", e ligar o ▶ dentro
    // de "Concluídas" tirava o cartão da frente da pessoa, com o tempo correndo sem nada na tela para pará-lo.
    [Fact]
    public async Task Starting_a_timer_in_completed_keeps_the_card_in_completed()
    {
        var goal = await Create("Estudar", Measure.Duration, 60, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 60, null);
        await Create("Água");
        var page = await Loaded();
        page.ShowCompleted = true;
        var pulses = RecordPulses(page);

        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        var study = Card(page, "Estudar");
        (study.IsTimerRunning, study.InCompleted, study.IsShown, study.IsLeaving).Should().Be((true, true, true, false));
        (page.InProgress, page.Completed, page.ViewEmptyMessage, page.HasOffscreenTimer).Should().Be((1, 1, null, false));

        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        (study.IsShown, study.IsLeaving).Should().Be((true, false));
        await page.StopTimerCommand.ExecuteAsync(study);
        study = Card(page, "Estudar");
        (study.IsTimerStopped, study.InCompleted, study.IsShown, study.IsLeaving).Should().Be((true, true, true, false));
        (page.InProgress, page.Completed, page.HasOffscreenTimer).Should().Be((1, 1, false));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        pulses.Should().BeEmpty();
    }

    [Fact]
    public async Task Timer_card_keeps_its_view_until_the_timer_ends_then_departs()
    {
        var goal = await Create("Estudar", Measure.Duration, 60, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 60, null);
        var page = await Loaded();
        page.ShowCompleted = true;
        var pulses = RecordPulses(page);
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        // Tirar o tempo com o cronômetro rodando: a meta deixa de estar cumprida, mas o cartão fica em "Concluídas".
        var card = Card(page, "Estudar");
        card.ResetPanel(open: true);
        card.PanelRemoves = true;
        card.PanelMinutesInput = 1;
        await page.ConfirmPanelCommand.ExecuteAsync(card);
        var study = Card(page, "Estudar");
        (study.IsMet, study.IsTimerRunning, study.InCompleted, study.IsShown, study.IsLeaving)
            .Should().Be((false, true, true, true, false));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        (study.IsShown, page.InProgress, page.Completed).Should().Be((true, 0, 1));
        pulses.Should().BeEmpty();

        // O cronômetro acaba: vale a regra de sempre, e o cartão sai para "Em andamento" com a animação.
        await page.DiscardTimerCommand.ExecuteAsync(study);
        study = Card(page, "Estudar");
        (study.HasNoTimer, study.InCompleted, study.IsShown, study.IsLeaving).Should().Be((true, false, true, true));
        _time.Advance(TodayListMotion.Departure);
        (study.IsShown, study.IsLeaving, page.InProgress, page.Completed).Should().Be((false, false, 1, 0));
        pulses.Should().Equal("▷");
    }

    [Fact]
    public async Task Timer_in_progress_keeps_a_goal_that_becomes_met_until_the_timer_ends()
    {
        await Create("Estudar", Measure.Duration, 60, unit: null);
        var page = await Loaded();
        var pulses = RecordPulses(page);
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        var card = Card(page, "Estudar");
        card.ResetPanel(open: true);
        card.PanelMinutesInput = 1;
        await page.ConfirmPanelCommand.ExecuteAsync(card);
        var study = Card(page, "Estudar");
        (study.IsMet, study.InCompleted, study.IsShown, study.IsLeaving).Should().Be((true, false, true, false));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        (study.IsShown, page.InProgress, page.Completed).Should().Be((true, 1, 0));

        await page.DiscardTimerCommand.ExecuteAsync(study);
        study = Card(page, "Estudar");
        (study.InCompleted, study.IsShown, study.IsLeaving).Should().Be((true, true, true));
        _time.Advance(TodayListMotion.Departure);
        (study.IsShown, page.InProgress, page.Completed).Should().Be((false, 0, 1));
        pulses.Should().Equal("✓");
    }

    [Fact]
    public async Task Starting_a_timer_on_a_leaving_card_keeps_it_where_it_is()
    {
        // Desfeita dentro de "Concluídas", a meta começa a sair; o ▶ tocado antes do fim a mantém à vista, sem pulso.
        var goal = await Create("Estudar", Measure.Duration, 60, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 60, null);
        var page = await Loaded();
        page.ShowCompleted = true;
        var pulses = RecordPulses(page);
        var card = Card(page, "Estudar");
        card.ResetPanel(open: true);
        card.PanelRemoves = true;
        card.PanelMinutesInput = 1;
        await page.ConfirmPanelCommand.ExecuteAsync(card);
        Card(page, "Estudar").IsLeaving.Should().BeTrue();
        _time.Advance(TimeSpan.FromMilliseconds(100));

        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        var study = Card(page, "Estudar");
        (study.IsTimerRunning, study.InCompleted, study.IsShown, study.IsLeaving, study.IsCollapsing)
            .Should().Be((true, true, true, false, false));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        (study.IsShown, study.IsLeaving, page.InProgress, page.Completed, page.HasOffscreenTimer)
            .Should().Be((true, false, 0, 1, false));
        pulses.Should().BeEmpty();
    }

    [Fact]
    public async Task Timer_without_history_goes_to_in_progress()
    {
        // O app abre com um cronômetro já ligado numa meta cumprida: sem vista anterior, o cartão fica em "Em andamento".
        var goal = await Create("Estudar", Measure.Duration, 60, unit: null);
        await CheckinService.AdjustAsync(goal.Id, 60, null);
        await _timers.TryStartAsync(new ActiveTimer(goal.Id, Now.AddMinutes(-5)));

        var page = await Loaded();

        var study = Card(page, "Estudar");
        (study.IsMet, study.InCompleted, study.IsShown, page.HasOffscreenTimer).Should().Be((true, false, true, false));
        (page.InProgress, page.Completed).Should().Be((1, 0));
        page.ShowCompleted = true;
        (study.IsShown, page.HasOffscreenTimer).Should().Be((false, true));
        page.ViewEmptyMessage.Should().Be("Nenhuma meta concluída hoje ainda.");
    }

    [Fact]
    public async Task Timer_band_shows_when_its_card_is_in_the_other_view()
    {
        await Create("Estudar", Measure.Duration, 3600, unit: null);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        page.HasOffscreenTimer.Should().BeFalse();
        _time.Advance(TimeSpan.FromSeconds(12 * 60 + 40));

        page.ShowCompleted = true;
        (page.HasOffscreenTimer, page.IsOffscreenTimerRunning, page.OffscreenTimerText)
            .Should().Be((true, true, "Cronômetro rodando em \"Estudar\" · 0:12:40"));

        // Uma recarga (sincronização, notificação) mantém a faixa enquanto o cartão está na outra vista.
        _changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;
        page.HasOffscreenTimer.Should().BeTrue();
        await page.StopOffscreenTimerCommand.ExecuteAsync(null);
        (page.HasOffscreenTimer, page.IsOffscreenTimerRunning, page.OffscreenTimerText)
            .Should().Be((true, false, Dur("Cronômetro parado em \"Estudar\" · 12 min 40 s")));

        page.ShowCompleted = false;
        (Card(page, "Estudar").IsShown, Card(page, "Estudar").IsTimerStopped, page.HasOffscreenTimer)
            .Should().Be((true, true, false));
    }

    [Fact]
    public async Task Timer_band_shows_when_its_card_is_filtered_out()
    {
        await GoalService.CreateAsync(new GoalDraft("Estudar", Recurrence.Daily, 3600, "book", GoalColor.Green, 60,
            new TimeOnly(8, 0), new TimeOnly(20, 0), WeekDays.All, null, null, Measure.Duration, null) with
        { Tags = ["estudos"] });
        await CreateTagged("Mesa", "casa");
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));

        page.Filter.ToggleCommand.Execute(page.Filter.Chips.Single(c => c.Name == "casa"));
        (Card(page, "Estudar").IsShown, page.HasOffscreenTimer, page.OffscreenTimerText)
            .Should().Be((false, true, "Cronômetro rodando em \"Estudar\" · 0:00:00"));
        await page.LoadCommand.ExecuteAsync(null);
        page.HasOffscreenTimer.Should().BeTrue("a seleção sobrevive à recarga, e o cartão continua escondido");

        page.Filter.ClearCommand.Execute(null);
        (Card(page, "Estudar").IsShown, page.HasOffscreenTimer).Should().Be((true, false));
    }

    [Fact]
    public async Task Quantity_above_target_stays_completed()
    {
        await Create("Água", target: 2);
        var page = await Loaded();
        await page.IncrementCommand.ExecuteAsync(Card(page, "Água"));
        await page.IncrementCommand.ExecuteAsync(Card(page, "Água"));
        Card(page, "Água").InCompleted.Should().BeTrue();
        EndDepartures();

        await page.IncrementCommand.ExecuteAsync(Card(page, "Água"));

        (Card(page, "Água").InCompleted, page.InProgress, page.Completed).Should().Be((true, 0, 1));
    }

    [Fact]
    public async Task Counts_follow_the_views()
    {
        await Create("Mesa", Measure.Completion, 1);
        await Create("Cama", Measure.Completion, 1);
        var study = await Create("Estudar", Measure.Duration, 60, unit: null);
        await Create("Água");
        await CheckinService.AdjustAsync(study.Id, 60, null);
        var page = await Loaded();
        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        await page.CompleteCommand.ExecuteAsync(Card(page, "Cama"));
        // Estudar já estava em "Concluídas": o cronômetro ligado não a tira de lá (revisão final #1).
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        EndDepartures();

        (page.InProgress, page.Completed).Should().Be((1, 3));
        page.Goals.Count(g => !g.InCompleted).Should().Be(page.InProgress);
        page.Goals.Count(g => g.InCompleted).Should().Be(page.Completed);
        page.ShowCompleted = true;
        page.Goals.Count(g => g.IsShown).Should().Be(page.Completed);
        page.ShowCompleted = false;
        page.Goals.Count(g => g.IsShown).Should().Be(page.InProgress);
    }

    [Fact]
    public async Task Empty_view_messages()
    {
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        page.ViewEmptyMessage.Should().BeNull();

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        EndDepartures();
        (page.ViewEmptyMessage, page.HasViewEmptyMessage).Should().Be(("Tudo feito por hoje.", true));
        page.ShowCompleted = true;
        (page.ViewEmptyMessage is null, page.HasViewEmptyMessage).Should().Be((true, false));

        await page.UncompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        EndDepartures();
        (page.ViewEmptyMessage, page.HasViewEmptyMessage).Should().Be(("Nenhuma meta concluída hoje ainda.", true));
        page.ShowCompleted = false;
        page.ViewEmptyMessage.Should().BeNull();
    }

    [Fact]
    public async Task Day_without_goals_has_no_view_message()
    {
        var page = await Loaded();

        (page.IsEmpty, page.ViewEmptyMessage is null, page.HasViewEmptyMessage).Should().Be((true, true, false));
        page.ShowCompleted = true;
        (page.IsEmpty, page.ViewEmptyMessage is null).Should().Be((true, true));
    }

    // ---- Partida entre as vistas (spec Concluídas no Hoje §4, "A animação") ----

    private static readonly TimeSpan UntilCollapse = TodayListMotion.BarFill + TodayListMotion.Hold;

    /// <summary>Anota cada vez que um dos quadros começa a pulsar.</summary>
    private static List<string> RecordPulses(TodayPageViewModel page)
    {
        var pulses = new List<string>();
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TodayPageViewModel.IsInProgressTilePulsing) && page.IsInProgressTilePulsing)
                pulses.Add("▷");
            if (e.PropertyName == nameof(TodayPageViewModel.IsCompletedTilePulsing) && page.IsCompletedTilePulsing)
                pulses.Add("✓");
        };
        return pulses;
    }

    [Fact]
    public async Task Met_goal_stays_in_progress_until_the_departure_ends()
    {
        await Create("Mesa", Measure.Completion, 1);
        await Create("Água");
        var page = await Loaded();

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        var mesa = Card(page, "Mesa");
        (mesa.IsShown, mesa.IsLeaving, mesa.IsCollapsing).Should().Be((true, true, false));
        (page.InProgress, page.Completed, page.ViewEmptyMessage).Should().Be((2, 0, null));

        _time.Advance(UntilCollapse);
        (mesa.IsShown, mesa.IsLeaving, mesa.IsCollapsing).Should().Be((true, true, true));
        page.IsCompletedTilePulsing.Should().BeFalse();

        _time.Advance(TodayListMotion.Collapse);
        (mesa.IsShown, mesa.IsLeaving, mesa.IsCollapsing).Should().Be((false, false, false));
        (page.InProgress, page.Completed).Should().Be((1, 1));
        (page.IsCompletedTilePulsing, page.IsInProgressTilePulsing).Should().Be((true, false));

        _time.Advance(TodayListMotion.Pulse);
        page.IsCompletedTilePulsing.Should().BeFalse();
        page.ShowCompleted = true;
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Mesa");
    }

    [Fact]
    public async Task Undo_in_completed_leaves_to_in_progress()
    {
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        page.ShowCompleted = true;
        var pulses = RecordPulses(page);

        await page.UncompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        var mesa = Card(page, "Mesa");
        (mesa.IsShown, mesa.IsLeaving, mesa.IsCollapsing).Should().Be((true, true, false));
        (page.InProgress, page.Completed, page.ViewEmptyMessage).Should().Be((0, 1, null));

        _time.Advance(UntilCollapse);
        mesa.IsCollapsing.Should().BeTrue();

        _time.Advance(TodayListMotion.Collapse);
        (mesa.IsShown, mesa.IsLeaving).Should().Be((false, false));
        (page.InProgress, page.Completed).Should().Be((1, 0));
        page.ViewEmptyMessage.Should().Be("Nenhuma meta concluída hoje ainda.");
        pulses.Should().Equal("▷");
        page.IsInProgressTilePulsing.Should().BeTrue();
        _time.Advance(TodayListMotion.Pulse);
        page.IsInProgressTilePulsing.Should().BeFalse();
    }

    [Fact]
    public async Task Reload_during_departure_keeps_the_phase()
    {
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        var before = Card(page, "Mesa");
        _time.Advance(TimeSpan.FromMilliseconds(100));

        _changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;
        var reloaded = Card(page, "Mesa");
        reloaded.Should().BeSameAs(before, "a recarga atualiza o cartão no lugar");
        (reloaded.IsShown, reloaded.IsLeaving, reloaded.IsCollapsing).Should().Be((true, true, false));
        (page.InProgress, page.Completed).Should().Be((1, 0));

        _time.Advance(UntilCollapse - TimeSpan.FromMilliseconds(100));
        _changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;
        var collapsing = Card(page, "Mesa");
        (collapsing.IsShown, collapsing.IsLeaving, collapsing.IsCollapsing).Should().Be((true, true, true));

        _time.Advance(TodayListMotion.Collapse);
        (collapsing.IsShown, collapsing.IsLeaving, collapsing.IsCollapsing).Should().Be((false, false, false));
        (page.InProgress, page.Completed, page.IsCompletedTilePulsing).Should().Be((0, 1, true));
    }

    [Fact]
    public async Task Card_carries_how_far_the_collapse_went()
    {
        // Uma caixa nova no meio do fechamento (a largura troca o layout do celular pelo do desktop e refaz o template)
        // precisa saber quanto do fechamento já passou para continuar de onde parou, e não fechar de uma vez (os cartões
        // de baixo saltariam). A recarga mantém o valor em dia.
        await Create("Mesa", Measure.Completion, 1);
        await Create("Água");
        var page = await Loaded();
        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        Card(page, "Mesa").CollapseElapsed.Should().Be(TimeSpan.Zero);

        _time.Advance(UntilCollapse);
        Card(page, "Mesa").CollapseElapsed.Should().Be(TimeSpan.Zero, "o fechamento acabou de começar");

        _time.Advance(TimeSpan.FromMilliseconds(100));
        _changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;
        var rebuilt = Card(page, "Mesa");
        (rebuilt.IsCollapsing, rebuilt.CollapseElapsed).Should().Be((true, TimeSpan.FromMilliseconds(100)));
        Card(page, "Água").CollapseElapsed.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public async Task Quick_undo_cancels_the_departure()
    {
        await Create("Mesa", Measure.Completion, 1);
        var page = await Loaded();
        var pulses = RecordPulses(page);

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        _time.Advance(TimeSpan.FromMilliseconds(100));
        await page.UncompleteCommand.ExecuteAsync(Card(page, "Mesa"));

        var mesa = Card(page, "Mesa");
        (mesa.IsShown, mesa.IsLeaving, mesa.IsCollapsing, mesa.IsEntering).Should().Be((true, false, false, false));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        (mesa.IsShown, mesa.IsLeaving, page.InProgress, page.Completed).Should().Be((true, false, 1, 0));
        pulses.Should().BeEmpty();
    }

    [Fact]
    public async Task Two_goals_depart_independently()
    {
        await Create("Mesa", Measure.Completion, 1);
        await Create("Cama", Measure.Completion, 1);
        var page = await Loaded();

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        _time.Advance(TimeSpan.FromMilliseconds(200));
        await page.CompleteCommand.ExecuteAsync(Card(page, "Cama"));
        (Card(page, "Mesa").IsLeaving, Card(page, "Cama").IsLeaving).Should().Be((true, true));

        _time.Advance(TodayListMotion.Departure - TimeSpan.FromMilliseconds(200));
        var (mesa, cama) = (Card(page, "Mesa"), Card(page, "Cama"));
        (mesa.IsShown, mesa.IsLeaving).Should().Be((false, false));
        (cama.IsShown, cama.IsLeaving, cama.IsCollapsing).Should().Be((true, true, true));
        (page.InProgress, page.Completed).Should().Be((1, 1));

        _time.Advance(TimeSpan.FromMilliseconds(200));
        (cama.IsShown, cama.IsLeaving).Should().Be((false, false));
        (page.InProgress, page.Completed, page.ViewEmptyMessage).Should().Be((0, 2, "Tudo feito por hoje."));
    }

    [Fact]
    public async Task Switching_views_or_leaving_the_page_ends_departures()
    {
        await Create("Mesa", Measure.Completion, 1);
        await Create("Água");
        var page = await Loaded();
        var pulses = RecordPulses(page);

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        page.ShowCompleted = true;
        var mesa = Card(page, "Mesa");
        (mesa.IsShown, mesa.IsLeaving, mesa.IsCollapsing).Should().Be((true, false, false));
        (page.InProgress, page.Completed).Should().Be((1, 1));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        (mesa.IsShown, mesa.IsLeaving).Should().Be((true, false));

        await page.UncompleteCommand.ExecuteAsync(mesa);
        Card(page, "Mesa").IsLeaving.Should().BeTrue();
        page.Deactivate();
        mesa = Card(page, "Mesa");
        (mesa.IsShown, mesa.IsLeaving, mesa.IsCollapsing).Should().Be((false, false, false));
        (page.InProgress, page.Completed).Should().Be((2, 0));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        (mesa.IsShown, mesa.IsLeaving).Should().Be((false, false));
        pulses.Should().BeEmpty();
    }

    [Fact]
    public async Task Registering_the_timer_that_meets_the_goal_departs_it()
    {
        await Create("Estudar", Measure.Duration, 60, unit: null);
        var page = await Loaded();
        await page.StartTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        _time.Advance(TimeSpan.FromMinutes(2));

        await page.StopTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        (Card(page, "Estudar").IsShown, Card(page, "Estudar").IsLeaving).Should().Be((true, false));

        await page.RegisterTimerCommand.ExecuteAsync(Card(page, "Estudar"));
        var study = Card(page, "Estudar");
        (study.IsMet, study.IsShown, study.IsLeaving, page.InProgress).Should().Be((true, true, true, 1));

        _time.Advance(TodayListMotion.Departure);
        (study.IsShown, study.IsLeaving, page.Completed, page.IsCompletedTilePulsing).Should().Be((false, false, 1, true));
    }

    [Fact]
    public async Task Goal_arriving_in_the_open_view_enters_and_pulses_its_tile()
    {
        var mesa = await Create("Mesa", Measure.Completion, 1);
        await CheckinService.AdjustAsync(mesa.Id, 1);
        var page = await Loaded();
        Card(page, "Mesa").IsShown.Should().BeFalse();

        // Desfeita de fora da tela (outro aparelho, notificação): a meta chega a "Em andamento", que está aberta.
        await CheckinService.AdjustAsync(mesa.Id, -1);
        _changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;

        var card = Card(page, "Mesa");
        (card.IsShown, card.IsEntering, card.IsLeaving, page.IsInProgressTilePulsing).Should().Be((true, true, false, true));
        (page.InProgress, page.Completed).Should().Be((1, 0));
        _time.Advance(TodayListMotion.Collapse);
        card.IsEntering.Should().BeFalse();
        _time.Advance(TodayListMotion.Pulse - TodayListMotion.Collapse);
        page.IsInProgressTilePulsing.Should().BeFalse();

        // Uma recarga depois não repete a entrada.
        _changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;
        Card(page, "Mesa").IsEntering.Should().BeFalse();
    }

    [Fact]
    public async Task Returning_to_today_does_not_animate_changes_made_elsewhere()
    {
        // Fora do Hoje (outra aba, virada do dia): uma meta foi cumprida e outra desfeita. Ao voltar, a lista já abre
        // como está, sem partida, sem entrada e sem pulso.
        var mesa = await Create("Mesa", Measure.Completion, 1);
        var cama = await Create("Cama", Measure.Completion, 1);
        await CheckinService.AdjustAsync(cama.Id, 1);
        var page = await Loaded();
        var pulses = RecordPulses(page);
        page.Deactivate();
        await CheckinService.AdjustAsync(mesa.Id, 1);
        await CheckinService.AdjustAsync(cama.Id, -1);

        page.Activate();
        await page.LoadCommand.ExecutionTask!;

        page.Goals.Should().AllSatisfy(g => (g.IsLeaving, g.IsCollapsing, g.IsEntering).Should().Be((false, false, false)));
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Cama");
        (page.InProgress, page.Completed).Should().Be((1, 1));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        pulses.Should().BeEmpty();

        // Depois de voltar, as mudanças feitas na tela animam de novo.
        await page.UncompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        page.ShowCompleted.Should().BeFalse();
        Card(page, "Mesa").IsEntering.Should().BeTrue();
    }

    [Fact]
    public async Task Leaving_card_keeps_its_place_in_the_list()
    {
        // A meta que muda de vista sai do lugar dela (spec §4, "com o cartão ainda no lugar"): em cada vista a ordem é a
        // de criação, e cumprir a meta não a manda para o fim da lista antes da partida.
        await Create("Mesa", Measure.Completion, 1);
        _time.Advance(TimeSpan.FromMinutes(1));
        await Create("Cama", Measure.Completion, 1);
        _time.Advance(TimeSpan.FromMinutes(1));
        await Create("Água");
        var page = await Loaded();

        await page.CompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Mesa", "Cama", "Água");
        await page.CompleteCommand.ExecuteAsync(Card(page, "Cama"));
        EndDepartures();
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Água");

        page.ShowCompleted = true;
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Mesa", "Cama");
        await page.UncompleteCommand.ExecuteAsync(Card(page, "Cama"));
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Mesa", "Cama");
        await page.UncompleteCommand.ExecuteAsync(Card(page, "Mesa"));
        page.Goals.Where(g => g.IsShown).Select(g => g.Title).Should().Equal("Mesa", "Cama");
    }

    [Fact]
    public async Task Goal_hidden_by_the_tag_filter_changes_view_without_departure()
    {
        await CreateTagged("A", "x");
        await CreateTagged("B", "y");
        var page = await Loaded();
        var pulses = RecordPulses(page);
        page.Filter.ToggleCommand.Execute(page.Filter.Chips.Single(c => c.Name == "x"));

        await page.CompleteCommand.ExecuteAsync(Card(page, "B"));

        var b = Card(page, "B");
        (b.IsShown, b.IsLeaving, page.InProgress, page.Completed).Should().Be((false, false, 1, 1));
        _time.Advance(TodayListMotion.Departure + TodayListMotion.Pulse);
        pulses.Should().BeEmpty();
    }

    [Fact]
    public async Task Empty_message_waits_for_the_first_load()
    {
        var page = NewPage();

        page.HasLoaded.Should().BeFalse();
        page.IsEmpty.Should().BeFalse();
        page.HasViewEmptyMessage.Should().BeFalse();

        await page.LoadCommand.ExecuteAsync(null);

        page.HasLoaded.Should().BeTrue();
        page.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task Superseded_first_load_does_not_mark_the_page_as_loaded()
    {
        var gated = new GatedGoalRepository(_goals);
        var page = new TodayPageViewModel(
            new ProgressService(gated, _checkins, _timers, _time), CheckinService,
            new TimerService(gated, _timers, CheckinService, _time), new GoalService(gated, _checkins, _timers, _time, tags: _tagRepo), _time,
            new ReminderService(gated, _checkins, _timers, _log, _notifications, new ReminderFormatter(), _time, Pause),
            _changes, Pause, new ReportService(gated, _checkins, _log, _time));
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        gated.ListGates.Enqueue(first);
        gated.ListGates.Enqueue(second);

        var older = page.LoadCommand.ExecuteAsync(null);
        var newer = page.LoadCommand.ExecuteAsync(null);
        first.SetResult();
        await older;

        page.HasLoaded.Should().BeFalse();
        page.IsEmpty.Should().BeFalse();

        second.SetResult();
        await newer;

        page.HasLoaded.Should().BeTrue();
        page.IsEmpty.Should().BeTrue();
    }
}
