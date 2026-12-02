using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using SlimeGoals.App.ViewModels;

namespace SlimeGoals.App.Views;

/// <summary>
/// Barra que enche e esvazia com animação ao marcar (spec Cores_barra_e_Pomodoro_v1 §3). Use <c>Value</c> no lugar do
/// <c>Value</c> da barra e <c>Key</c> com o id da meta. O Hoje recria os cartões a cada marcação, então o último valor
/// mostrado fica guardado por chave: a barra nova da mesma meta anima a partir dele. Sem valor guardado, ou com o mesmo
/// valor (abrir a aba, trocar o filtro), a barra aparece direto no valor certo.
/// </summary>
public static class ProgressAnimation
{
    /// <summary>O mesmo tempo que o Hoje espera a barra antes de tirar a meta da vista (<see cref="TodayListMotion.BarFill"/>).</summary>
    public static readonly TimeSpan Duration = TodayListMotion.BarFill;

    public static readonly AttachedProperty<double> ValueProperty =
        AvaloniaProperty.RegisterAttached<ProgressBar, double>("Value", typeof(ProgressAnimation));

    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<ProgressBar, string?>("Key", typeof(ProgressAnimation));

    private static readonly Dictionary<string, double> LastShown = [];

    static ProgressAnimation()
    {
        ValueProperty.Changed.AddClassHandler<ProgressBar>((bar, _) => Show(bar, fresh: false));
        KeyProperty.Changed.AddClassHandler<ProgressBar>((bar, _) => Show(bar, fresh: true));
        Control.LoadedEvent.AddClassHandler<ProgressBar>((bar, _) => Show(bar, fresh: true));
    }

    public static double GetValue(ProgressBar bar) => bar.GetValue(ValueProperty);

    public static void SetValue(ProgressBar bar, double value) => bar.SetValue(ValueProperty, value);

    public static string? GetKey(ProgressBar bar) => bar.GetValue(KeyProperty);

    public static void SetKey(ProgressBar bar, string? value) => bar.SetValue(KeyProperty, value);

    /// <summary>
    /// <paramref name="fresh"/>: a barra acabou de entrar na tela ou trocou de meta, e parte do último valor dessa meta.
    /// Fora da tela não há o que animar: o valor vai direto.
    /// </summary>
    private static void Show(ProgressBar bar, bool fresh)
    {
        if (!bar.IsSet(ValueProperty))
            return;
        var target = GetValue(bar);
        var key = GetKey(bar);
        if (TopLevel.GetTopLevel(bar) is null)
        {
            bar.Transitions = null;
            bar.Value = target;
            return;
        }
        if (fresh)
        {
            bar.Transitions = null;
            bar.Value = key is not null && LastShown.TryGetValue(key, out var last) ? last : target;
            bar.Transitions = [new DoubleTransition { Property = RangeBase.ValueProperty, Duration = Duration, Easing = new CubicEaseOut() }];
        }
        bar.Value = target;
        if (key is not null)
            LastShown[key] = target;
    }
}
