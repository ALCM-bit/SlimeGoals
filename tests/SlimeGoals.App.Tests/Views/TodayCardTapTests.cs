using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        var (window, view, page) = await ShowWithSteps(360);
        Click(window, Card(view, "Aula").GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Aula"));
        page.Details.Should().NotBeNull();

        // O botão de alternar não marca por conta própria: o comando marca uma vez, e o toque não desfaz o que ele fez.
        var row = Details(window).GetVisualDescendants().OfType<ToggleButton>()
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

    // Spec §4.7, "sobre a tela inteira": no celular a folha sobe da borda de baixo da tela, por cima da navegação
    // inferior, na largura toda; no desktop o fundo cobre também a barra lateral, que não recebe o toque.
    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_sheet_rises_from_the_bottom_edge_over_the_bottom_nav(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await ShowWithSteps(width);
        page.OpenDetailsCommand.Execute(page.Goals.Single());
        Settle(window);

        var sheet = RectIn(Details(window).GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("goal-details")), window);
        sheet.Left.Should().BeApproximately(0, 0.5);
        sheet.Right.Should().BeApproximately(window.Bounds.Width, 0.5);
        sheet.Bottom.Should().BeApproximately(window.Bounds.Height, 0.5);
        sheet.Height.Should().BeLessThanOrEqualTo(window.Bounds.Height * 0.85 + 0.5);
        var nav = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("bottom-nav"));
        nav.IsEffectivelyVisible.Should().BeTrue();
        RectIn(nav, window).Intersects(sheet).Should().BeTrue("a folha passa por cima da navegação inferior");
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Desktop_backdrop_covers_the_sidebar() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, _, page) = await ShowWithSteps(1100);
        page.OpenDetailsCommand.Execute(page.Goals.Single());
        Settle(window);

        var scrim = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("goal-details-scrim"));
        RectIn(scrim, window).Should().Be(new Rect(window.Bounds.Size));
        var box = RectIn(Details(window).GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("goal-details")), window);
        box.Width.Should().BeApproximately(600, 0.5);
        (box.Left + box.Right).Should().BeApproximately(window.Bounds.Width, 1, "a janela fica centrada na tela");

        // O toque sobre a barra lateral cai no fundo: fecha os detalhes, sem trocar de página.
        var sidebar = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("sidebar"));
        var shell = (ShellViewModel)window.GetVisualDescendants().OfType<ShellView>().Single().DataContext!;
        Click(window, sidebar);
        page.Details.Should().BeNull();
        shell.CurrentPage.Should().BeSameAs(page);
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Escape_closes_the_details_wherever_the_focus_is() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await ShowWithSteps(1100);
        Click(window, Card(view, "Aula").GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Aula"));
        page.Details.Should().NotBeNull();
        // Ao abrir, o foco vai para o ✕.
        AutomationProperties.GetName((Control)window.FocusManager!.GetFocusedElement()!).Should().Be("Fechar");

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Settle(window);
        page.Details.Should().BeNull();

        // Sem foco nenhum, a tecla nasce na própria janela, fora do shell; o Esc fecha do mesmo jeito.
        page.OpenDetailsCommand.Execute(page.Goals.Single());
        Settle(window);
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = window });
        Settle(window);
        page.Details.Should().BeNull();
        return true;
    }, TestContext.Current.CancellationToken);

    /// <summary>
    /// No Android, o Avalonia entrega a tecla Voltar (a dos 3 botões) como Esc e, logo depois, o pedido de voltar. Só o
    /// pedido pode fechar os detalhes: se o Esc fechasse antes, o pedido não acharia nada aberto e o app sairia da tela.
    /// </summary>
    [Theory]
    [InlineData(PhysicalKey.None)]
    [InlineData(PhysicalKey.BrowserBack)]
    public Task Android_back_key_closes_the_details_without_leaving_the_app(PhysicalKey key) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, page) = await ShowDetailsOnAndroid();

        window.KeyPress(Key.Escape, RawInputModifiers.None, key, null);
        Back(window).Should().BeTrue("o app trata o voltar enquanto os detalhes estão abertos");
        page.Details.Should().BeNull();

        Back(window).Should().BeFalse("em Hoje, sem nada aberto, o sistema leva o app ao segundo plano");
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Escape_of_a_keyboard_closes_the_details_on_android() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, page) = await ShowDetailsOnAndroid();

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Settle(window);
        page.Details.Should().BeNull();
        return true;
    }, TestContext.Current.CancellationToken);

    /// <summary>Os detalhes abertos num shell como o do Android, com o pedido de voltar do sistema.</summary>
    private static async Task<(Window Window, TodayPageViewModel Page)> ShowDetailsOnAndroid()
    {
        var (window, _, page) = await ShowWithSteps(360);
        window.Content = new ShellView(hasSystemBack: true) { DataContext = ((ShellView)window.Content!).DataContext };
        Settle(window);
        page.OpenDetailsCommand.Execute(page.Goals.Single());
        Settle(window);
        page.Details.Should().NotBeNull();
        return (window, page);
    }

    private static bool Back(Window window)
    {
        var back = new RoutedEventArgs(TopLevel.BackRequestedEvent);
        window.RaiseEvent(back);
        Settle(window);
        return back.Handled;
    }

    private static Task<(Window Window, TodayView View, TodayPageViewModel Page)> ShowWithSteps(double width) =>
        TodayViewHarness.Show(width, async c =>
            await c.GoalService.CreateAsync(NewDraft("Aula") with
            {
                Steps = [new GoalStep(Guid.NewGuid(), "Revisar"), new GoalStep(Guid.NewGuid(), "Exercícios")],
            }, TestContext.Current.CancellationToken), inShell: true);

    private static GoalDetailsView Details(Window window) =>
        window.GetVisualDescendants().OfType<GoalDetailsView>().Single(d => d.IsEffectivelyVisible);

    private static Rect RectIn(Visual control, Visual relativeTo) =>
        new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(relativeTo)!.Value);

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
