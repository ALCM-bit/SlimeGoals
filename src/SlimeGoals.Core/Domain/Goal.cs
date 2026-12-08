namespace SlimeGoals.Core.Domain;

/// <summary>
/// Meta persistida. Record imutável: alterações geram uma nova instância via <c>with</c>.
/// Instantes em UTC; datas e horários são locais (spec §8).
/// </summary>
public sealed record Goal
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public required Recurrence Recurrence { get; init; }
    public required int Target { get; init; }

    /// <summary>Padrão = metas anteriores à v1.4 (mesmo DEFAULT da migração 003).</summary>
    public Measure Measure { get; init; } = Measure.Quantity;

    /// <summary>Unidade livre; só em <see cref="Measure.Quantity"/>, nula nas outras medidas.</summary>
    public string? Unit { get; init; } = "vezes";
    public required string Icon { get; init; }
    public required GoalColor Color { get; init; }
    public required int ReminderEveryMinutes { get; init; }
    public required TimeOnly ActiveFrom { get; init; }
    public required TimeOnly ActiveUntil { get; init; }
    public required WeekDays ActiveDays { get; init; }
    public DateOnly? StartDate { get; init; }
    public DateOnly? EndDate { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset UpdatedAt { get; init; }
    public DateTimeOffset? ArchivedAt { get; init; }
    public DateTimeOffset? DeletedAt { get; init; }

    /// <summary>Nomes visíveis das tags, em ordem ordinal. Só leitura: a gravação passa por <see cref="TagChanges"/>.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Texto livre opcional (até 2000 caracteres, quebras de linha como <c>\n</c>); nulo quando não há.</summary>
    public string? Description { get; init; }

    /// <summary>Etapas na ordem em que o usuário as definiu.</summary>
    public IReadOnlyList<GoalStep> Steps { get; init; } = [];
}
