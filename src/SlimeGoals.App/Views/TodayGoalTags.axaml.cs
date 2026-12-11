using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace SlimeGoals.App.Views;

public partial class TodayGoalTags : UserControl
{
    /// <summary>O espaço entre as tags e o sino da linha (14) e o sino com a hora (13 de ícone, 5 e "09:00").</summary>
    private const double RowReminderWidth = 14 + 56;

    /// <summary>
    /// A largura para as tags e o indicador de etapas ficarem lado a lado; passou dela, o indicador desce
    /// (<see cref="TagInfoPanel"/>). Só a linha do desktop a informa: a coluna das tags dela é Auto e mede sem limite.
    /// </summary>
    public static readonly StyledProperty<double> InfoWrapWidthProperty =
        AvaloniaProperty.Register<TodayGoalTags, double>(nameof(InfoWrapWidth), double.PositiveInfinity);

    public TodayGoalTags() => InitializeComponent();

    /// <summary>A largura da coluna do título → o que ela deixa para as tags e o indicador, guardado o lugar do sino.</summary>
    public static FuncValueConverter<double, double> RowWidthConverter { get; } =
        new(column => column > RowReminderWidth ? column - RowReminderWidth : double.PositiveInfinity);

    public double InfoWrapWidth
    {
        get => GetValue(InfoWrapWidthProperty);
        set => SetValue(InfoWrapWidthProperty, value);
    }
}
