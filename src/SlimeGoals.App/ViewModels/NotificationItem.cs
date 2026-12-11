namespace SlimeGoals.App.ViewModels;

/// <summary>Uma posição do carrossel "Próxima notificação": a meta e quando ela dispara; a View mede a largura com a lista.</summary>
public sealed record NotificationItem(string Title, string When);
