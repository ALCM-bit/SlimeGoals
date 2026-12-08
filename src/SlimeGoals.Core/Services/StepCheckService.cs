using SlimeGoals.Core.Abstractions;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.Core.Services;

/// <summary>
/// Marca e desmarca as etapas de uma meta no período atual (dia ou semana). A marca tem id derivado de meta, etapa e
/// início do período; desmarcar mantém o registro com <c>Checked = false</c> para a sincronização propagar.
/// </summary>
public sealed class StepCheckService(IGoalRepository goals, IStepCheckRepository checks, TimeProvider time,
    DataChangeNotifier? changes = null)
{
    public async Task<StepCheck> SetAsync(Guid goalId, Guid stepId, bool isChecked, CancellationToken ct = default)
    {
        var goal = await goals.GetAsync(goalId, ct);
        if (goal is null || goal.DeletedAt is not null)
            throw new GoalNotFoundException(goalId);
        if (goal.ArchivedAt is not null)
            throw new GoalStateException(goalId, "Meta arquivada não recebe marcas.");
        var today = Today();
        if (PeriodStartOf(goal, today) is not { } periodStart)
            throw new GoalStateException(goalId, "Esta meta não está ativa hoje.");
        if (goal.Steps.All(s => s.Id != stepId))
            throw new GoalStateException(goalId, "A meta não tem essa etapa.");

        var id = StepCheckIds.For(goalId, stepId, periodStart);
        var now = time.GetUtcNow();
        var existing = await checks.GetAsync(id, ct);
        var check = new StepCheck
        {
            Id = id,
            GoalId = goalId,
            StepId = stepId,
            PeriodStart = periodStart,
            Checked = isChecked,
            UpdatedAt = existing is null ? now : Max(now, existing.UpdatedAt.AddMilliseconds(1)),
        };
        await checks.SaveAsync(check, ct);
        changes?.NotifyChanged();
        return check;
    }

    /// <summary>
    /// Para cada meta com etapas e período hoje, as etapas que ela ainda tem marcadas no período; metas sem marca ficam
    /// fora. Uma leitura só.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> CheckedTodayAsync(IReadOnlyCollection<Goal> goals,
        CancellationToken ct = default)
    {
        var today = Today();
        var periods = new List<(Guid GoalId, DateOnly PeriodStart)>();
        var byGoal = new Dictionary<Guid, (Goal Goal, DateOnly Start)>();
        foreach (var goal in goals)
        {
            if (goal.Steps.Count == 0 || PeriodStartOf(goal, today) is not { } start)
                continue;
            periods.Add((goal.Id, start));
            byGoal[goal.Id] = (goal, start);
        }
        var result = new Dictionary<Guid, IReadOnlySet<Guid>>();
        if (periods.Count == 0)
            return result;

        foreach (var group in (await checks.ListAsync(periods, ct)).Where(c => c.Checked).GroupBy(c => c.GoalId))
        {
            if (!byGoal.TryGetValue(group.Key, out var entry))
                continue;
            var current = entry.Goal.Steps.Select(s => s.Id).ToHashSet();
            var ids = group.Where(c => c.PeriodStart == entry.Start && current.Contains(c.StepId))
                .Select(c => c.StepId).ToHashSet();
            if (ids.Count > 0)
                result[group.Key] = ids;
        }
        return result;
    }

    /// <summary>Início do período avaliado da meta na data, ou null fora do período.</summary>
    public static DateOnly? PeriodStartOf(Goal goal, DateOnly date) => GoalPeriod.EvaluationPeriod(goal, date)?.Start;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b;

    private DateOnly Today() => DateOnly.FromDateTime(time.GetLocalNow().DateTime);
}
