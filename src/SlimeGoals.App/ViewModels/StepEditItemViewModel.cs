using CommunityToolkit.Mvvm.ComponentModel;

namespace SlimeGoals.App.ViewModels;

/// <summary>Uma linha de etapa na página da meta: texto editável, erro da linha e o que cada seta pode fazer.</summary>
public sealed partial class StepEditItemViewModel(Guid id, string text) : ObservableObject
{
    public Guid Id { get; } = id;

    [ObservableProperty] public partial string Text { get; set; } = text;
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool CanMoveUp { get; set; }
    [ObservableProperty] public partial bool CanMoveDown { get; set; }

    /// <summary>Posição da linha, a partir de 1: entra nos nomes de acessibilidade dos botões.</summary>
    [ObservableProperty] public partial int Number { get; set; }
}
