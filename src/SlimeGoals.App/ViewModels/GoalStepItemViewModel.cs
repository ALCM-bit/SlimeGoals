using CommunityToolkit.Mvvm.ComponentModel;

namespace SlimeGoals.App.ViewModels;

/// <summary>Uma etapa nos detalhes da meta: texto e a marca do período atual.</summary>
public sealed partial class GoalStepItemViewModel(Guid id, string text, bool isChecked) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Text { get; } = text;
    [ObservableProperty] public partial bool IsChecked { get; set; } = isChecked;
}
