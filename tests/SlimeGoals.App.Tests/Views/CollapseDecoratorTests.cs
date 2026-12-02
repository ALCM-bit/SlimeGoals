using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// A caixa que fecha a altura do cartão que sai de uma vista do Hoje (spec Concluídas no Hoje §4, "A animação"): mede o
/// filho inteiro, com a margem dele, e ocupa a altura × <see cref="CollapseDecorator.Openness"/>, recortando o resto.
/// </summary>
public sealed class CollapseDecoratorTests
{
    // As lambdas devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira async void e uma
    // asserção que falha nunca chega ao xUnit (o teste passa sempre).

    // O filho tem 100 de altura e a margem de baixo do cartão (10): a caixa aberta ocupa 110.
    private const double ChildHeight = 100;
    private const double Margin = 10;

    [Theory]
    [InlineData(1, 110)]
    [InlineData(0.5, 55)]
    [InlineData(0, 0)]
    public Task Height_is_the_child_height_times_the_openness(double openness, double height) => HeadlessFluent.Session.Dispatch(() =>
    {
        var (decorator, _) = Make(openness);

        Layout(decorator, 300);

        decorator.DesiredSize.Height.Should().Be(height);
        decorator.Bounds.Height.Should().Be(height);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(1.5, 110)]
    [InlineData(-0.5, 0)]
    public Task Openness_outside_zero_to_one_is_clamped(double openness, double height) => HeadlessFluent.Session.Dispatch(() =>
    {
        var (decorator, _) = Make(openness);

        Layout(decorator, 300);

        decorator.Bounds.Height.Should().Be(height);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(1)]
    [InlineData(0.5)]
    [InlineData(0)]
    public Task Width_does_not_change(double openness) => HeadlessFluent.Session.Dispatch(() =>
    {
        var (decorator, child) = Make(openness);

        Layout(decorator, 300);

        (decorator.Bounds.Width, child.Bounds.Width).Should().Be((300, 300));
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Child_keeps_its_full_height_from_the_top_and_is_clipped() => HeadlessFluent.Session.Dispatch(() =>
    {
        var (decorator, child) = Make(0.5);

        Layout(decorator, 300);

        (child.Bounds.Top, child.Bounds.Height).Should().Be((0, ChildHeight));
        decorator.ClipToBounds.Should().BeTrue();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Hidden_child_takes_no_height() => HeadlessFluent.Session.Dispatch(() =>
    {
        var (decorator, child) = Make(1);
        child.IsVisible = false;

        Layout(decorator, 300);

        decorator.Bounds.Height.Should().Be(0);
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Openness_changes_with_the_collapse_transition() => HeadlessFluent.Session.Dispatch(() =>
    {
        var decorator = new CollapseDecorator();

        var transition = decorator.Transitions!.OfType<DoubleTransition>().Single(t => t.Property == CollapseDecorator.OpennessProperty);

        transition.Duration.Should().Be(TodayListMotion.Collapse);
        transition.Easing.Should().BeOfType<CubicEaseInOut>();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Change_while_shown_is_animated() => HeadlessFluent.Session.Dispatch(() =>
    {
        var (decorator, _) = Show(animateIn: false);
        decorator.Openness.Should().Be(1);

        decorator.Openness = 0;

        // O relógio das animações do headless não avança de forma confiável: confere-se a transição em curso, ainda
        // no valor de antes, e o alvo depois de tirar a transição.
        decorator.Openness.Should().Be(1);
        decorator.Transitions = null;
        decorator.Openness.Should().Be(0);
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Animate_in_starts_closed_and_opens() => HeadlessFluent.Session.Dispatch(() =>
    {
        var (decorator, _) = Show(animateIn: true);

        // A transição anda no relógio de verdade do headless: confere-se que ainda está a caminho do aberto.
        decorator.Openness.Should().BeLessThan(1, "entra fechada e cresce");
        decorator.Opacity.Should().BeLessThan(1, "e esmaecida");
        decorator.Transitions = null;
        (decorator.Openness, decorator.Opacity).Should().Be((1, 1));
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Without_animate_in_it_shows_open_at_once() => HeadlessFluent.Session.Dispatch(() =>
    {
        var (decorator, _) = Show(animateIn: false);

        (decorator.Openness, decorator.Opacity).Should().Be((1, 1));
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Showing_again_skips_a_transition_left_running() => HeadlessFluent.Session.Dispatch(() =>
    {
        // O cartão que terminou de sair some com a transição de volta ainda andando: ao reaparecer (na outra vista),
        // ele já está no valor final, sem crescer de novo.
        var (decorator, _) = Show(animateIn: false);
        decorator.Openness = 0;
        decorator.Opacity = 0;
        (decorator.Openness, decorator.Opacity).Should().Be((1, 1), "as transições acabaram de começar");

        decorator.IsVisible = false;

        (decorator.Openness, decorator.Opacity).Should().Be((0, 0));
        decorator.IsVisible = true;
        (decorator.Openness, decorator.Opacity).Should().Be((0, 0));
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Resumed_collapse_continues_where_it_stopped() => HeadlessFluent.Session.Dispatch(() =>
    {
        // Caixa recriada 100 ms depois de o fechamento começar: entra no ponto da curva em que a anterior estava e
        // fecha no tempo que falta, para chegar a 0 junto com o fim da partida.
        var elapsed = TimeSpan.FromMilliseconds(100);
        var decorator = new CollapseDecorator
        {
            CollapseElapsed = elapsed,
            Child = new Border { Height = ChildHeight, Margin = new Thickness(0, 0, 0, Margin) },
        };
        decorator.Styles.Add(new Style(x => x.OfType<CollapseDecorator>().Class("collapsing"))
        {
            Setters = { new Setter(CollapseDecorator.OpennessProperty, 0d), new Setter(Visual.OpacityProperty, 0d) },
        });
        decorator.Classes.Add("collapsing");
        var window = new Window { Width = 300, Height = 400, Content = new StackPanel { Children = { decorator } } };

        window.Show();

        var eased = 1 - new CubicEaseInOut().Ease(elapsed / TodayListMotion.Collapse);
        decorator.Openness.Should().BeApproximately(eased, 0.001, "parte do ponto da curva, sem fechar de uma vez");
        decorator.Opacity.Should().BeApproximately(eased, 0.001);
        decorator.Transitions!.Cast<TransitionBase>().Should().AllSatisfy(t => t.Duration.Should().Be(TodayListMotion.Collapse - elapsed));
        decorator.Transitions = null;
        (decorator.Openness, decorator.Opacity).Should().Be((0, 0));
        window.Close();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Tail_of_the_curve_ends_where_the_whole_curve_ends() => HeadlessFluent.Session.Dispatch(() =>
    {
        // A curva do que falta é o resto da CubicEaseInOut, reescalado: sem degrau no começo e no fim.
        var decorator = new CollapseDecorator { CollapseElapsed = TimeSpan.FromMilliseconds(100) };
        decorator.Styles.Add(new Style(x => x.OfType<CollapseDecorator>().Class("collapsing"))
        {
            Setters = { new Setter(CollapseDecorator.OpennessProperty, 0d) },
        });
        decorator.Classes.Add("collapsing");
        var window = new Window { Content = decorator };
        window.Show();

        var easing = decorator.Transitions!.Cast<TransitionBase>().First().Easing;
        (easing.Ease(0), easing.Ease(1)).Should().Be((0, 1));
        var whole = new CubicEaseInOut();
        var start = whole.Ease(100 / 350d);
        easing.Ease(0.5).Should().BeApproximately((whole.Ease((100 + 125) / 350d) - start) / (1 - start), 1e-9);
        window.Close();
        return true;
    }, TestContext.Current.CancellationToken);

    private static (CollapseDecorator Decorator, Border Child) Make(double openness)
    {
        var child = new Border { Height = ChildHeight, Margin = new Thickness(0, 0, 0, Margin) };
        var decorator = new CollapseDecorator { Child = child, Openness = openness };
        return (decorator, child);
    }

    private static void Layout(Control control, double width)
    {
        control.Measure(new Size(width, double.PositiveInfinity));
        control.Arrange(new Rect(0, 0, width, control.DesiredSize.Height));
    }

    private static (CollapseDecorator Decorator, Window Window) Show(bool animateIn)
    {
        var decorator = new CollapseDecorator
        {
            AnimateIn = animateIn,
            Child = new Border { Height = ChildHeight, Margin = new Thickness(0, 0, 0, Margin) },
        };
        var window = new Window { Width = 300, Height = 400, Content = new StackPanel { Children = { decorator } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (decorator, window);
    }
}
