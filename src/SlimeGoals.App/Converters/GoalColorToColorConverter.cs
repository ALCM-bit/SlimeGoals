using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Converters;

/// <summary><see cref="GoalColor"/> ↔ <see cref="Color"/> para a roda de cores; na volta, o alfa fica de fora.</summary>
public sealed class GoalColorToColorConverter : IValueConverter
{
    public static GoalColorToColorConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is GoalColor color ? GoalColorTones.ToAvalonia(color) : BindingOperations.DoNothing;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Color color ? GoalColorTones.FromAvalonia(color) : BindingOperations.DoNothing;
}
