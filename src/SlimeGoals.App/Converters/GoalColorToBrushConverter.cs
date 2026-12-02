using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Converters;

/// <summary>
/// <see cref="GoalColor"/> + parâmetro "Fg" (a cor) ou "Bg" (o fundo suave do mesmo matiz) → pincel
/// (spec Cores_barra_e_Pomodoro_v1 §5.1). Os tons saem de <see cref="GoalColorTones"/>.
/// </summary>
public sealed class GoalColorToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value, parameter) switch
    {
        (GoalColor color, "Fg") => GoalColorTones.Brush(color),
        (GoalColor color, "Bg") => GoalColorTones.Brush(GoalColorTones.Background(color)),
        _ => BindingOperations.DoNothing,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
