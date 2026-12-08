using SlimeGoals.Core.Domain;

namespace SlimeGoals.Core.Tests.Domain;

public class StepCheckIdsTests
{
    private static readonly Guid GoalId = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    private static readonly Guid StepId = Guid.Parse("0193a000-0000-7000-8000-000000000002");

    [Fact]
    public void Id_is_fixed_value()
    {
        var id = StepCheckIds.For(GoalId, StepId, new DateOnly(2026, 12, 7));
        id.Should().Be(Guid.Parse("5aee2ac9-502b-534a-a01f-e3e8e78a6a81"));
        id.Version.Should().Be(5);
    }

    [Fact]
    public void Other_period_gives_other_id() =>
        StepCheckIds.For(GoalId, StepId, new DateOnly(2026, 12, 8))
            .Should().NotBe(StepCheckIds.For(GoalId, StepId, new DateOnly(2026, 12, 7)));
}
