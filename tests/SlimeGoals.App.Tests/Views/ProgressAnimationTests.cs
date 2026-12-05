using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.Views;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// A barra do Hoje enche e esvazia com animação ao marcar (spec Cores_barra_e_Pomodoro_v1 §3). O Hoje recria os
/// cartões a cada marcação, então a barra lembra o último valor de cada meta: a barra nova da mesma meta parte dele. Sem
/// valor anterior, ou com o mesmo valor (abrir a aba, trocar o filtro), ela aparece direto no valor certo.
/// </summary>
public sealed class ProgressAnimationTests
{
    private static HeadlessUnitTestSession Session => HeadlessFluent.Session;

    [Fact]
    public Task First_display_shows_the_value_at_once() => Session.Dispatch(() =>
    {
        var bar = Show(Guid.NewGuid(), 0.5);

        bar.Value.Should().Be(0.5);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Change_while_shown_animates_to_the_new_value() => Session.Dispatch(() =>
    {
        var bar = Show(Guid.NewGuid(), 0.5);

        ProgressAnimation.SetValue(bar, 0.8);

        ShouldBeAnimating(bar, from: 0.5, to: 0.8);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task New_bar_of_the_same_goal_animates_from_the_last_value() => Session.Dispatch(() =>
    {
        var goal = Guid.NewGuid();
        Show(goal, 0.2);

        var reloaded = Show(goal, 0.6);

        ShouldBeAnimating(reloaded, from: 0.2, to: 0.6);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Emptying_animates_too() => Session.Dispatch(() =>
    {
        var goal = Guid.NewGuid();
        Show(goal, 1);

        var reloaded = Show(goal, 0.5);

        reloaded.GetBaseValue(RangeBase.ValueProperty).Value.Should().Be(0.5);
        reloaded.Value.Should().BeGreaterThan(0.5).And.BeLessThanOrEqualTo(1);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task New_bar_with_the_same_value_does_not_animate() => Session.Dispatch(() =>
    {
        var goal = Guid.NewGuid();
        Show(goal, 0.4);

        Show(goal, 0.4).Value.Should().Be(0.4);
    }, TestContext.Current.CancellationToken);

    // A barra anda no toque e a recarga recria o cartão logo depois, ainda no meio da animação: a barra nova continua
    // dali, em vez de aparecer de uma vez no fim.
    [Fact]
    public Task New_bar_while_the_old_one_is_still_filling_keeps_filling() => Session.Dispatch(() =>
    {
        var goal = Guid.NewGuid();
        var tapped = Show(goal, 0.2);
        ProgressAnimation.SetValue(tapped, 0.6);

        var reloaded = Show(goal, 0.6);

        ShouldBeAnimating(reloaded, from: 0.2, to: 0.6);
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.3)]
    [InlineData(0.8)]
    public void The_resumed_curve_is_the_rest_of_the_original_one(double resumedAt)
    {
        var original = new CubicEaseOut();
        var resumed = new ResumedEasing(original, resumedAt);
        var start = original.Ease(resumedAt);

        foreach (var t in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
        {
            var progress = resumedAt + (t * (1 - resumedAt));
            (start + ((1 - start) * resumed.Ease(t))).Should().BeApproximately(original.Ease(progress), 1e-9);
        }
    }

    [Fact]
    public Task A_different_goal_does_not_inherit_the_last_value() => Session.Dispatch(() =>
    {
        Show(Guid.NewGuid(), 0.9);

        Show(Guid.NewGuid(), 0.1).Value.Should().Be(0.1);
    }, TestContext.Current.CancellationToken);

    /// <summary>
    /// O relógio das animações do headless não avança de forma confiável; o que se confere é a transição em curso: o
    /// valor de base já é o novo, e o que aparece ainda está no caminho a partir do antigo.
    /// </summary>
    private static void ShouldBeAnimating(ProgressBar bar, double from, double to)
    {
        bar.GetBaseValue(RangeBase.ValueProperty).Value.Should().Be(to);
        bar.Value.Should().BeGreaterThanOrEqualTo(from).And.BeLessThan(to);
    }

    private static ProgressBar Show(Guid goal, double value)
    {
        var bar = new ProgressBar { Minimum = 0, Maximum = 1 };
        ProgressAnimation.SetKey(bar, goal.ToString());
        ProgressAnimation.SetValue(bar, value);
        new Window { Width = 300, Height = 100, Content = bar }.Show();
        Dispatcher.UIThread.RunJobs();
        return bar;
    }
}
