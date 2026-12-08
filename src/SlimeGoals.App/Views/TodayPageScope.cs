using Avalonia;
using SlimeGoals.App.ViewModels;

namespace SlimeGoals.App.Views;

/// <summary>
/// A página Hoje herdada pela árvore: o <see cref="TodayView"/> a põe nele mesmo, e o shell, na camada dos detalhes da
/// meta, que ficam sobre a tela inteira e fora do TodayView (specs/Descricao_e_etapas_v1.md §4.7). Assim o botão
/// principal do cartão (<see cref="TodayGoalActions"/>) usa os comandos da página nos dois lugares.
/// </summary>
public static class TodayPageScope
{
    public static readonly AttachedProperty<TodayPageViewModel?> PageProperty =
        AvaloniaProperty.RegisterAttached<StyledElement, TodayPageViewModel?>("Page", typeof(TodayPageScope), inherits: true);

    public static TodayPageViewModel? GetPage(StyledElement element) => element.GetValue(PageProperty);

    public static void SetPage(StyledElement element, TodayPageViewModel? value) => element.SetValue(PageProperty, value);
}
