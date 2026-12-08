using Dapper;
using SlimeGoals.Core.Abstractions;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.Infrastructure.Data;

/// <summary>Adaptador SQLite da porta <see cref="IStepCheckRepository"/>. Uma conexão por operação.</summary>
public sealed class StepCheckRepository(SqliteConnectionFactory db) : IStepCheckRepository
{
    public async Task<StepCheck?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var c = db.Open();
        var rows = await RowReader.ReadValidAsync<StepCheckRow, StepCheck>(c,
            new CommandDefinition(StepCheckRows.Columns + " WHERE id = @Id", new { Id = SqlText.Id(id) }, cancellationToken: ct),
            "step_checks", r => r.ToDomain());
        return rows.Count == 0 ? null : rows[0];
    }

    public async Task SaveAsync(StepCheck check, CancellationToken ct = default)
    {
        await using var c = db.Open();
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(StepCheckRows.Upsert, StepCheckRow.FromDomain(check), tx, cancellationToken: ct));
        await SyncOutbox.EnqueueAsync(c, tx, check.Id, SyncOutbox.StepCheck, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<StepCheck>> ListAsync(
        IReadOnlyCollection<(Guid GoalId, DateOnly PeriodStart)> periods, CancellationToken ct = default)
    {
        if (periods.Count == 0)
            return [];
        await using var c = db.Open();
        // Um parâmetro por par: o filtro é exatamente (meta, período), nunca o produto cartesiano.
        var parameters = new DynamicParameters();
        var clauses = new List<string>(periods.Count);
        var i = 0;
        foreach (var (goalId, start) in periods)
        {
            clauses.Add($"(goal_id = @g{i} AND period_start = @p{i})");
            parameters.Add($"g{i}", SqlText.Id(goalId));
            parameters.Add($"p{i}", SqlText.Date(start));
            i++;
        }
        return await RowReader.ReadValidAsync<StepCheckRow, StepCheck>(c,
            new CommandDefinition(StepCheckRows.Columns + " WHERE " + string.Join(" OR ", clauses), parameters, cancellationToken: ct),
            "step_checks", r => r.ToDomain());
    }
}
