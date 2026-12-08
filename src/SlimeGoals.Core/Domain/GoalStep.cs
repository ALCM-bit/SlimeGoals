namespace SlimeGoals.Core.Domain;

/// <summary>Etapa de uma meta: um passo que o usuário marca a cada período. O id é estável entre edições.</summary>
public sealed record GoalStep(Guid Id, string Text);
