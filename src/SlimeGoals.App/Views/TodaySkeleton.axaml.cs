using Avalonia.Controls;

namespace SlimeGoals.App.Views;

/// <summary>
/// O esqueleto da primeira exibição do Hoje, no lugar do <c>PageGrid</c> (spec Abertura e sincronização §4). Quem
/// mostra e esconde é o <see cref="TodayView"/>; a forma vem da classe do <c>PageRoot</c>.
/// </summary>
public partial class TodaySkeleton : UserControl
{
    public TodaySkeleton() => InitializeComponent();
}
