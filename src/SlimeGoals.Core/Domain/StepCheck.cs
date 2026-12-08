namespace SlimeGoals.Core.Domain;

/// <summary>
/// Marca de uma etapa em um período (dia ou semana). O id é derivado de meta, etapa e início do período
/// (<see cref="StepCheckIds"/>), então marcas do mesmo período em aparelhos diferentes convergem.
/// </summary>
public sealed record StepCheck
{
    public required Guid Id { get; init; }
    public required Guid GoalId { get; init; }
    public required Guid StepId { get; init; }

    /// <summary>Início do período avaliado, em data local.</summary>
    public required DateOnly PeriodStart { get; init; }
    public required bool Checked { get; init; }
    public required DateTimeOffset UpdatedAt { get; init; }
}
