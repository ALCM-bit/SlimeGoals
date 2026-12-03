using SlimeGoals.Core.Abstractions;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Support;

/// <summary>
/// Repositório que segura as primeiras leituras da lista até o teste liberar cada portão, na ordem em que foram
/// enfileirados: permite sobrepor duas leituras de uma página.
/// </summary>
public sealed class GatedGoalRepository(IGoalRepository inner) : IGoalRepository
{
    public Queue<TaskCompletionSource> ListGates { get; } = new();

    public Task AddAsync(Goal goal, TagChanges tagChanges, CancellationToken ct = default) => inner.AddAsync(goal, tagChanges, ct);

    public Task UpdateAsync(Goal goal, TagChanges tagChanges, CancellationToken ct = default) => inner.UpdateAsync(goal, tagChanges, ct);

    public Task DeleteAsync(Guid id, CancellationToken ct = default) => inner.DeleteAsync(id, ct);

    public Task<Goal?> GetAsync(Guid id, CancellationToken ct = default) => inner.GetAsync(id, ct);

    public async Task<IReadOnlyList<Goal>> ListAsync(bool includeArchived, CancellationToken ct = default)
    {
        if (ListGates.TryDequeue(out var gate))
            await gate.Task;
        return await inner.ListAsync(includeArchived, ct);
    }
}
