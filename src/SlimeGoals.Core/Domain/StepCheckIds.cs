using System.Globalization;

namespace SlimeGoals.Core.Domain;

/// <summary>Id derivado da marca de uma etapa: o mesmo (meta, etapa, período) gera o mesmo id em qualquer aparelho.</summary>
public static class StepCheckIds
{
    public static Guid For(Guid goalId, Guid stepId, DateOnly periodStart) =>
        DerivedIds.FromText("slimegoals:step-check:" + goalId.ToString("D") + ":" + stepId.ToString("D") + ":"
            + periodStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}
