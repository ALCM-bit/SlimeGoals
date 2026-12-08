using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// O toque no cartão de Hoje abre os detalhes da meta (specs/Descricao_e_etapas_v1.md §4.6), menos nos botões, no "+N"
/// das tags e nos painéis que já se abrem dentro do cartão. Árvore de verdade, numa janela headless
/// (<see cref="TodayViewHarness"/>), com cliques de verdade, que passam pelo teste de acerto como o toque.
/// </summary>
public sealed class TodayCardTapTests
{
    // As lambdas dos testes devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira
    // async void e uma asserção que falha nunca chega ao xUnit (o teste passa sempre).

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Tap_on_title_opens(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, async c =>
            await c.GoalService.CreateAsync(NewDraft("Beber água"), TestContext.Current.CancellationToken));
        var card = Card(view, "Beber água");
        var title = card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Beber água" && t.IsEffectivelyVisible);

        TodayCardTap.OpensDetails(title, card).Should().BeTrue();
        Click(window, title);
        page.Details.Should().NotBeNull();
        page.Details!.Card.Goal.Title.Should().Be("Beber água");
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Tap_on_plus_check_ellipsis_or_more_tags_does_not_open() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(360, async c =>
        {
            var ct = TestContext.Current.CancellationToken;
            await c.GoalService.CreateAsync(NewDraft("Água") with { Tags = ["Casa", "Saúde", "Rotina"] }, ct);
            await c.GoalService.CreateAsync(NewDraft("Ler") with { Target = 1, Measure = Measure.Completion }, ct);
            await c.GoalService.CreateAsync(NewDraft("Estudar") with { Target = 60, Measure = Measure.Duration, Unit = null }, ct);
        });

        // O desenho dentro de cada botão, como o dedo acerta: o "+", o "✓", o "⋯" e o texto do "+N". Procurados de novo a
        // cada vez: o clique grava, a página recarrega e os cartões são outros.
        var targets = new (string Goal, Func<Border, Control> Source)[]
        {
            ("Água", card => IconOf(ButtonNamed(card, "Adicionar 1"))),
            ("Ler", card => IconOf(ButtonNamed(card, "Feito"))),
            ("Estudar", card => IconOf(ButtonNamed(card, "Lançar tempo"))),
            ("Água", card => (Control)card.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("more-tags")).Content!),
        };
        foreach (var (goal, source) in targets)
        {
            var card = Card(view, goal);
            TodayCardTap.OpensDetails(source(card), card).Should().BeFalse();
        }

        // O "+N" por último: o balão que ele abre cobriria o próximo clique.
        foreach (var (goal, source) in targets)
        {
            Click(window, source(Card(view, goal)));
            page.Details.Should().BeNull($"o toque num botão do cartão de {goal} não abre os detalhes");
        }
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Tap_inside_panels_does_not_open() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(360, async c =>
            await c.GoalService.CreateAsync(NewDraft("Estudar") with { Target = 60, Measure = Measure.Duration, Unit = null },
                TestContext.Current.CancellationToken));
        page.OpenPanelCommand.Execute(page.Goals.Single());
        Settle(window);

        var card = Card(view, "Estudar");
        var panels = card.GetVisualDescendants().OfType<TodayGoalPanels>().Single(p => p.IsEffectivelyVisible);
        // O "h" ao lado do campo das horas: texto solto, fora de botão e de campo, mas dentro do painel.
        var unit = panels.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "h" && t.IsEffectivelyVisible);
        var field = panels.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible);

        TodayCardTap.OpensDetails(unit, card).Should().BeFalse();
        TodayCardTap.OpensDetails(field, card).Should().BeFalse();
        Click(window, unit);
        page.Details.Should().BeNull();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Tap_on_a_step_checks_it_once_and_the_backdrop_closes() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(360, async c =>
            await c.GoalService.CreateAsync(NewDraft("Aula") with
            {
                Steps = [new GoalStep(Guid.NewGuid(), "Revisar"), new GoalStep(Guid.NewGuid(), "Exercícios")],
            }, TestContext.Current.CancellationToken));
        Click(window, Card(view, "Aula").GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Aula"));
        page.Details.Should().NotBeNull();

        // O botão de alternar não marca por conta própria: o comando marca uma vez, e o toque não desfaz o que ele fez.
        var details = view.GetVisualDescendants().OfType<GoalDetailsView>().Single();
        var row = details.GetVisualDescendants().OfType<ToggleButton>()
            .Single(t => t.Classes.Contains("step-row") && AutomationProperties.GetName(t) == "Revisar");
        Click(window, row);
        page.Details!.Steps.Select(s => s.IsChecked).Should().Equal(true, false);
        page.Details.StepsCounter.Should().Be("1 de 2");
        row.IsChecked.Should().BeTrue();

        // O toque no fundo escurecido, acima da folha, fecha os detalhes.
        window.MouseDown(new Point(180, 20), MouseButton.Left);
        window.MouseUp(new Point(180, 20), MouseButton.Left);
        Settle(window);
        page.Details.Should().BeNull();
        return true;
    }, TestContext.Current.CancellationToken);

    private static Border Card(TodayView view, string title) =>
        view.GetVisualDescendants().OfType<Border>()
            .Where(b => (b.Classes.Contains("today-row") || (b.Classes.Contains("card") && b.Classes.Contains("today")))
                && b.IsEffectivelyVisible)
            .Single(b => ((TodayGoalViewModel)b.DataContext!).Goal.Title == title);

    private static Button ButtonNamed(Border card, string name) =>
        card.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name && b.IsEffectivelyVisible);

    private static Control IconOf(Button button) => button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();

    // Um clique de verdade no centro do controle: passa pelo teste de acerto, como o toque no celular.
    private static void Click(Window window, Control target)
    {
        var center = new Rect(target.Bounds.Size).TransformToAABB(target.TransformToVisual(window)!.Value).Center;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        window.MouseMove(new Point(-10, -10));
        Settle(window);
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    private static GoalDraft NewDraft(string name) =>
        new(name, Recurrence.Daily, 3, "book", GoalColor.Purple, 120, new TimeOnly(9, 0), new TimeOnly(18, 0),
            WeekDays.Weekdays, null, null);
}
