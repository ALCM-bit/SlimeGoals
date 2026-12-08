using Microsoft.Extensions.Time.Testing;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Tests.Validation;
using SlimeGoals.Testing;

namespace SlimeGoals.Core.Tests.Services;

public class StepCheckServiceTests
{
    // Segunda, 02/11/2026 09:00 em São Paulo (UTC-3).
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(T0);
    private readonly InMemoryGoalRepository _goals = new();
    private readonly InMemoryCheckinRepository _checkins = new();
    private readonly InMemoryTimerRepository _timers = new();
    private readonly InMemoryStepCheckRepository _checks = new();
    private readonly DataChangeNotifier _changes = new();

    public StepCheckServiceTests() => _time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"));

    private GoalService Goals => new(_goals, _checkins, _timers, _time);
    private StepCheckService Service => new(_goals, _checks, _time, _changes);

    private static readonly GoalStep A = new(Guid.Parse("00000000-0000-0000-0000-00000000000a"), "A");
    private static readonly GoalStep B = new(Guid.Parse("00000000-0000-0000-0000-00000000000b"), "B");

    private Task<Goal> Create(Recurrence recurrence = Recurrence.Daily, DateOnly? start = null) =>
        Goals.CreateAsync(GoalValidatorTests.Valid() with
        {
            Recurrence = recurrence,
            ActiveDays = WeekDays.All,
            StartDate = start,
            Steps = [A, B],
        });

    [Fact]
    public async Task Set_creates_check_with_derived_id_and_period_start()
    {
        var goal = await Create();

        var check = await Service.SetAsync(goal.Id, A.Id, true);

        var today = new DateOnly(2026, 11, 2);
        check.Id.Should().Be(StepCheckIds.For(goal.Id, A.Id, today));
        check.GoalId.Should().Be(goal.Id);
        check.StepId.Should().Be(A.Id);
        check.PeriodStart.Should().Be(today);
        check.Checked.Should().BeTrue();
        check.UpdatedAt.Should().Be(T0);
        (await _checks.GetAsync(check.Id)).Should().Be(check);
    }

    [Fact]
    public async Task Daily_period_start_is_today()
    {
        var goal = await Create();
        _time.Advance(TimeSpan.FromDays(2));

        (await Service.SetAsync(goal.Id, A.Id, true)).PeriodStart.Should().Be(new DateOnly(2026, 11, 4));
    }

    [Fact]
    public async Task Weekly_period_start_is_monday()
    {
        var goal = await Create(Recurrence.Weekly);
        _time.Advance(TimeSpan.FromDays(3));

        (await Service.SetAsync(goal.Id, A.Id, true)).PeriodStart.Should().Be(new DateOnly(2026, 11, 2));
    }

    [Fact]
    public async Task Weekly_with_start_date_midweek_uses_start_date()
    {
        var goal = await Create(Recurrence.Weekly, new DateOnly(2026, 11, 4));
        _time.Advance(TimeSpan.FromDays(2));

        (await Service.SetAsync(goal.Id, A.Id, true)).PeriodStart.Should().Be(new DateOnly(2026, 11, 4));
    }

    [Fact]
    public async Task Uncheck_keeps_record_with_checked_false_and_later_updated_at()
    {
        var goal = await Create();
        var first = await Service.SetAsync(goal.Id, A.Id, true);
        _time.Advance(TimeSpan.FromMinutes(1));

        var second = await Service.SetAsync(goal.Id, A.Id, false);

        second.Id.Should().Be(first.Id);
        second.Checked.Should().BeFalse();
        second.UpdatedAt.Should().Be(T0.AddMinutes(1));
        (await _checks.GetAsync(first.Id))!.Checked.Should().BeFalse();
    }

    [Fact]
    public async Task Updated_at_is_previous_plus_1ms_when_clock_is_behind()
    {
        var goal = await Create();
        var first = await Service.SetAsync(goal.Id, A.Id, true);
        var behind = new FakeTimeProvider(T0.AddHours(-1));
        behind.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"));

        var second = await new StepCheckService(_goals, _checks, behind).SetAsync(goal.Id, A.Id, false);

        second.UpdatedAt.Should().Be(first.UpdatedAt.AddMilliseconds(1));
    }

    [Fact]
    public async Task Checked_today_ignores_previous_period()
    {
        var goal = await Create();
        await Service.SetAsync(goal.Id, A.Id, true);
        _time.Advance(TimeSpan.FromDays(1));

        (await Service.CheckedTodayAsync([await Goals.GetAsync(goal.Id) ?? goal])).Should().BeEmpty();
    }

    [Fact]
    public async Task Checked_today_returns_only_checked_steps_of_the_goal()
    {
        var goal = await Create();
        await Service.SetAsync(goal.Id, A.Id, true);
        await Service.SetAsync(goal.Id, B.Id, true);
        await Service.SetAsync(goal.Id, B.Id, false);

        var result = await Service.CheckedTodayAsync([goal]);

        result.Should().ContainSingle().Which.Value.Should().BeEquivalentTo(new[] { A.Id });
    }

    [Fact]
    public async Task Checked_today_ignores_removed_step()
    {
        var goal = await Create();
        await Service.SetAsync(goal.Id, A.Id, true);
        await Service.SetAsync(goal.Id, B.Id, true);
        var updated = await Goals.UpdateAsync(goal.Id, GoalValidatorTests.Valid() with
        {
            Recurrence = Recurrence.Daily,
            ActiveDays = WeekDays.All,
            Steps = [A],
        });

        var result = await Service.CheckedTodayAsync([updated]);

        result[goal.Id].Should().BeEquivalentTo(new[] { A.Id });
    }

    [Fact]
    public async Task Renaming_step_text_keeps_check()
    {
        var goal = await Create();
        await Service.SetAsync(goal.Id, A.Id, true);
        var updated = await Goals.UpdateAsync(goal.Id, GoalValidatorTests.Valid() with
        {
            Recurrence = Recurrence.Daily,
            ActiveDays = WeekDays.All,
            Steps = [A with { Text = "Outro texto" }, B],
        });

        var result = await Service.CheckedTodayAsync([updated]);

        result[goal.Id].Should().BeEquivalentTo(new[] { A.Id });
    }

    [Fact]
    public async Task Set_rejects_archived_goal_unknown_step_and_goal_out_of_period()
    {
        var goal = await Create();
        await Service.Invoking(s => s.SetAsync(Guid.NewGuid(), A.Id, true)).Should().ThrowAsync<GoalNotFoundException>();
        await Service.Invoking(s => s.SetAsync(goal.Id, Guid.NewGuid(), true)).Should().ThrowAsync<GoalStateException>();

        var future = await Create(start: new DateOnly(2026, 12, 1));
        await Service.Invoking(s => s.SetAsync(future.Id, A.Id, true)).Should().ThrowAsync<GoalStateException>();

        await Goals.ArchiveAsync(goal.Id);
        await Service.Invoking(s => s.SetAsync(goal.Id, A.Id, true)).Should().ThrowAsync<GoalStateException>();
        _checks.Checks.Should().BeEmpty();
    }

    [Fact]
    public async Task Set_notifies_change()
    {
        var goal = await Create();
        var raised = 0;
        _changes.Changed += (_, _) => raised++;

        await Service.SetAsync(goal.Id, A.Id, true);

        raised.Should().Be(1);
    }
}
