using Avalonia.Controls;

namespace SlimeGoals.App.Views;

public partial class GoalDetailsView : UserControl
{
    public GoalDetailsView()
    {
        InitializeComponent();
    }

    /// <summary>Põe o foco no ✕ ao abrir: o Esc chega à página, e o Tab começa dentro dos detalhes.</summary>
    public void FocusClose() => CloseButton.Focus();
}
