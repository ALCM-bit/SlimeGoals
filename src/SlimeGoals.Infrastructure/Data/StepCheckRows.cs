using SlimeGoals.Core.Domain;

namespace SlimeGoals.Infrastructure.Data;

/// <summary>Linhas de <c>step_checks</c>: SQL e conversão para o domínio.</summary>
internal static class StepCheckRows
{
    /// <summary>Colunas de <see cref="StepCheckRow"/>, sem filtro nem ordem.</summary>
    public const string Columns = """
        SELECT id AS Id, goal_id AS GoalId, step_id AS StepId, period_start AS PeriodStart,
               checked AS Checked, updated_at AS UpdatedAt
        FROM step_checks
        """;

    /// <summary>Upsert por <c>id</c> com os parâmetros de <see cref="StepCheckRow"/>. Não mexe na fila.</summary>
    public const string Upsert = """
        INSERT INTO step_checks (id, goal_id, step_id, period_start, checked, updated_at)
        VALUES (@Id, @GoalId, @StepId, @PeriodStart, @Checked, @UpdatedAt)
        ON CONFLICT (id) DO UPDATE SET goal_id = excluded.goal_id, step_id = excluded.step_id,
            period_start = excluded.period_start, checked = excluded.checked, updated_at = excluded.updated_at
        """;
}

/// <summary>Linha crua de <c>step_checks</c>: <c>checked</c> em 0/1, data em <c>yyyy-MM-dd</c>, instante como <see cref="SqlText.Instant"/>.</summary>
internal sealed class StepCheckRow
{
    public required string Id { get; init; }
    public required string GoalId { get; init; }
    public required string StepId { get; init; }
    public required string PeriodStart { get; init; }
    public required long Checked { get; init; }
    public required string UpdatedAt { get; init; }

    public static StepCheckRow FromDomain(StepCheck c) => new()
    {
        Id = SqlText.Id(c.Id),
        GoalId = SqlText.Id(c.GoalId),
        StepId = SqlText.Id(c.StepId),
        PeriodStart = SqlText.Date(c.PeriodStart),
        Checked = c.Checked ? 1 : 0,
        UpdatedAt = SqlText.Instant(c.UpdatedAt),
    };

    public StepCheck ToDomain() => new()
    {
        Id = Guid.ParseExact(Id, "D"),
        GoalId = Guid.ParseExact(GoalId, "D"),
        StepId = Guid.ParseExact(StepId, "D"),
        PeriodStart = SqlText.ParseDate(PeriodStart),
        Checked = Checked != 0,
        UpdatedAt = SqlText.ParseInstant(UpdatedAt),
    };
}
