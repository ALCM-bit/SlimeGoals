using Avalonia.Data;
using Avalonia.Data.Converters;

namespace SlimeGoals.App.Views;

/// <summary>
/// Tamanho dos algarismos grandes do Pomodoro pela altura da página (spec Cores_barra_e_Pomodoro_v1 §4.2): numa tela alta
/// o relógio cresce, de <see cref="Min"/> a <see cref="Max"/>, em proporção à altura entre <see cref="FromHeight"/> e
/// <see cref="ToHeight"/>.
/// </summary>
public static class FocusClockSize
{
    public const double Min = 96;
    public const double Max = 192;
    public const double FromHeight = 640;
    public const double ToHeight = 1200;

    /// <summary>A altura disponível da página → o tamanho da fonte (e da linha), em pixels inteiros.</summary>
    public static double For(double availableHeight)
    {
        if (!double.IsFinite(availableHeight) || availableHeight <= FromHeight)
            return Min;
        var share = Math.Min(1, (availableHeight - FromHeight) / (ToHeight - FromHeight));
        return Math.Round(Min + (share * (Max - Min)));
    }

    public static IValueConverter Converter { get; } =
        new FuncValueConverter<object?, object>(v => v is double height ? For(height) : BindingOperations.DoNothing);
}
