using SlimeGoals.Core.Abstractions;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.Testing;

/// <summary>Implementação em memória de <see cref="IStepCheckRepository"/>: upsert por id, como a tabela.</summary>
public sealed class InMemoryStepCheckRepository : IStepCheckRepository
{
    private readonly Dictionary<Guid, StepCheck> _checks = new();

    public IReadOnlyList<StepCheck> Checks => [.. _checks.Values];

    /// <summary>Quantas vezes <see cref="SaveAsync"/> gravou.</summary>
    public int Writes { get; private set; }

    /// <summary>Faz o próximo <see cref="SaveAsync"/> falhar, como um banco indisponível.</summary>
    public bool FailNextSave { get; set; }

    public Task<StepCheck?> GetAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(_checks.GetValueOrDefault(id));

    public Task SaveAsync(StepCheck check, CancellationToken ct = default)
    {
        if (FailNextSave)
        {
            FailNextSave = false;
            throw new InvalidOperationException("falha simulada ao gravar a marca");
        }
        Writes++;
        _checks[check.Id] = check;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<StepCheck>> ListAsync(
        IReadOnlyCollection<(Guid GoalId, DateOnly PeriodStart)> periods, CancellationToken ct = default)
    {
        var wanted = periods.ToHashSet();
        return Task.FromResult<IReadOnlyList<StepCheck>>(
            [.. _checks.Values.Where(c => wanted.Contains((c.GoalId, c.PeriodStart)))]);
    }
}
