using SlimeGoals.Core.Domain;

namespace SlimeGoals.Core.Abstractions;

/// <summary>Porta de saída para as marcas das etapas (implementada na Infrastructure).</summary>
public interface IStepCheckRepository
{
    Task<StepCheck?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Grava (upsert por id) a marca e a leva para a fila de sincronização, na mesma transação.</summary>
    Task SaveAsync(StepCheck check, CancellationToken ct = default);

    /// <summary>As marcas exatamente dos pares (meta, início do período) pedidos.</summary>
    Task<IReadOnlyList<StepCheck>> ListAsync(IReadOnlyCollection<(Guid GoalId, DateOnly PeriodStart)> periods, CancellationToken ct = default);
}
