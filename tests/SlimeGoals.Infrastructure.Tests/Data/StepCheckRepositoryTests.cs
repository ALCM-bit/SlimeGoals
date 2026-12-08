using Dapper;
using SlimeGoals.Core.Domain;
using SlimeGoals.Infrastructure.Data;

namespace SlimeGoals.Infrastructure.Tests.Data;

public class StepCheckRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 8);
    private readonly TestDatabase _db = new();
    private StepCheckRepository Checks => new(_db.Factory);

    public void Dispose() => _db.Dispose();

    private static StepCheck NewCheck(Guid goalId, Guid stepId, DateOnly period, bool isChecked = true, DateTimeOffset? at = null) => new()
    {
        Id = StepCheckIds.For(goalId, stepId, period), GoalId = goalId, StepId = stepId, PeriodStart = period,
        Checked = isChecked, UpdatedAt = at ?? T0,
    };

    [Fact]
    public async Task Save_twice_keeps_one_row()
    {
        var check = NewCheck(Guid.NewGuid(), Guid.NewGuid(), Day);
        var unchecked_ = check with { Checked = false, UpdatedAt = T0.AddMinutes(1) };

        await Checks.SaveAsync(check);
        (await Checks.GetAsync(check.Id)).Should().Be(check);
        await Checks.SaveAsync(unchecked_);

        _db.Anchor.ExecuteScalar<long>("SELECT COUNT(*) FROM step_checks").Should().Be(1);
        (await Checks.GetAsync(check.Id)).Should().Be(unchecked_);
        (await Checks.GetAsync(Guid.NewGuid())).Should().BeNull();
    }

    [Fact]
    public async Task Save_queues_when_sync_on()
    {
        var check = NewCheck(Guid.NewGuid(), Guid.NewGuid(), Day);
        await Checks.SaveAsync(check);
        _db.Anchor.ExecuteScalar<long>("SELECT COUNT(*) FROM sync_outbox").Should().Be(0);

        _db.Anchor.Execute("UPDATE sync_state SET enabled = 1");
        await Checks.SaveAsync(check with { UpdatedAt = T0.AddMinutes(1) });
        await Checks.SaveAsync(check with { UpdatedAt = T0.AddMinutes(2) });

        var queue = _db.Anchor.Query("SELECT record_id, kind, op, revision FROM sync_outbox").ToList();
        var item = queue.Should().ContainSingle().Subject;
        ((string)item.record_id).Should().Be(check.Id.ToString("D"));
        ((string)item.kind).Should().Be("step_check");
        ((string)item.op).Should().Be("upsert");
        ((long)item.revision).Should().Be(2);
    }

    [Fact]
    public async Task List_returns_only_requested_periods()
    {
        var goalA = Guid.NewGuid();
        var goalB = Guid.NewGuid();
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var yesterday = Day.AddDays(-1);
        var a1 = NewCheck(goalA, s1, Day);
        var a2 = NewCheck(goalA, s2, Day, isChecked: false);
        var aOld = NewCheck(goalA, s1, yesterday);
        var b1 = NewCheck(goalB, s1, Day);
        var bOld = NewCheck(goalB, s1, yesterday);
        foreach (var c in new[] { a1, a2, aOld, b1, bOld })
            await Checks.SaveAsync(c);

        var listed = await Checks.ListAsync([(goalA, Day), (goalB, yesterday)]);

        listed.Should().BeEquivalentTo([a1, a2, bOld]);
        (await Checks.ListAsync([])).Should().BeEmpty();
    }
}
