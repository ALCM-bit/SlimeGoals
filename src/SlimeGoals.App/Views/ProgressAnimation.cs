using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using SlimeGoals.App.ViewModels;

namespace SlimeGoals.App.Views;

/// <summary>
/// Barra que enche e esvazia com animação ao marcar (spec Cores_barra_e_Pomodoro_v1 §3). Use <c>Value</c> no lugar do
/// <c>Value</c> da barra e <c>Key</c> com o id da meta. O Hoje recria os cartões a cada marcação, então a última animação
/// de cada meta fica guardada por chave: a barra nova da mesma meta parte do ponto em que a antiga estava e, se a antiga
/// ainda ia para o mesmo valor, termina o caminho dela no tempo que faltava. Sem nada guardado, ou com o mesmo valor já
/// mostrado (abrir a aba, trocar o filtro), a barra aparece direto no valor certo.
/// </summary>
public static class ProgressAnimation
{
    /// <summary>O mesmo tempo que o Hoje espera a barra antes de tirar a meta da vista (<see cref="TodayListMotion.BarFill"/>).</summary>
    public static readonly TimeSpan Duration = TodayListMotion.BarFill;

    public static readonly AttachedProperty<double> ValueProperty =
        AvaloniaProperty.RegisterAttached<ProgressBar, double>("Value", typeof(ProgressAnimation));

    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<ProgressBar, string?>("Key", typeof(ProgressAnimation));

    private static readonly Easing Curve = new CubicEaseOut();

    /// <summary>A barra está numa animação retomada (tempo e curva próprios): a próxima mudança volta à transição normal.</summary>
    private static readonly AttachedProperty<bool> ResumedProperty =
        AvaloniaProperty.RegisterAttached<ProgressBar, bool>("Resumed", typeof(ProgressAnimation));

    private static readonly Dictionary<string, Motion> LastShown = [];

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
    /// <paramref name="fresh"/>: a barra acabou de entrar na tela ou trocou de meta, e parte da última animação dessa meta.
    /// Fora da tela não há o que animar: o valor vai direto.
    /// </summary>
    private static void Show(ProgressBar bar, bool fresh)
    {
        if (!bar.IsSet(ValueProperty))
            return;
        var target = GetValue(bar);
        var key = GetKey(bar);
        var now = Stopwatch.GetTimestamp();
        if (TopLevel.GetTopLevel(bar) is null)
        {
            bar.Transitions = null;
            bar.Value = target;
            return;
        }
        Motion? last = key is not null && LastShown.TryGetValue(key, out var found) ? found : null;
        var from = last?.ValueAt(now) ?? target;
        if (fresh)
        {
            bar.Transitions = null;
            bar.Value = from;
            if (last is not null && last.To == target && last.Progress(now) is > 0 and < 1 and var done)
            {
                // A barra antiga ainda ia para cá: a nova termina o mesmo caminho, sem recomeçar a curva.
                bar.Transitions = [Transition(Duration * (1 - done), new ResumedEasing(Curve, done))];
                bar.SetValue(ResumedProperty, true);
                bar.Value = target;
                return;
            }
            bar.Transitions = [Transition(Duration, Curve)];
            bar.SetValue(ResumedProperty, false);
        }
        else if (bar.GetValue(ResumedProperty))
        {
            bar.Transitions = [Transition(Duration, Curve)];
            bar.SetValue(ResumedProperty, false);
        }
        bar.Value = target;
        if (key is not null)
            LastShown[key] = new Motion(from, target, now);
    }

    private static DoubleTransition Transition(TimeSpan duration, Easing easing) =>
        new() { Property = RangeBase.ValueProperty, Duration = duration, Easing = easing };

    /// <summary>A última animação de uma meta: de onde, para onde e quando começou (marca do <see cref="Stopwatch"/>).</summary>
    private sealed record Motion(double From, double To, long StartedAt)
    {
        /// <summary>Fração do tempo da animação já corrida, de 0 a 1; parada (sem caminho) conta como terminada.</summary>
        public double Progress(long now) =>
            From == To ? 1 : Math.Clamp(Stopwatch.GetElapsedTime(StartedAt, now) / Duration, 0, 1);

        /// <summary>O valor que a barra mostrava neste instante.</summary>
        public double ValueAt(long now) => From + ((To - From) * Curve.Ease(Progress(now)));
    }
}
