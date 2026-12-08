namespace SlimeGoals.Core.Domain;

/// <summary>
/// Dados editáveis de uma meta, como vêm do formulário (sem id nem carimbos de tempo).
/// Medida e unidade vêm por último, com padrão, para as chamadas anteriores à v1.4 continuarem válidas.
/// <see cref="Tags"/>, <see cref="Description"/> e <see cref="Steps"/> nulos mantêm o valor atual da meta;
/// descrição <c>""</c> a limpa.
/// </summary>
public sealed record GoalDraft(
    string Title,
    Recurrence Recurrence,
    int Target,
    string Icon,
    GoalColor Color,
    int ReminderEveryMinutes,
    TimeOnly ActiveFrom,
    TimeOnly ActiveUntil,
    WeekDays ActiveDays,
    DateOnly? StartDate,
    DateOnly? EndDate,
    Measure Measure = Measure.Quantity,
    string? Unit = "vezes",
    IReadOnlyList<string>? Tags = null,
    string? Description = null,
    IReadOnlyList<GoalStep>? Steps = null);
