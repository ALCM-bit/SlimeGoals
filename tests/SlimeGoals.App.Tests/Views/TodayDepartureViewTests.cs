using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// A meta que muda de vista sai do Hoje com animação (spec Concluidas_no_Hoje_v1 §4, "A animação"): o cartão fica no
/// lugar durante a barra e a pausa, depois esmaece, sobe um pouco e diminui enquanto a altura dele se fecha, sem deixar
/// vão; o quadro de destino pulsa. O tempo das fases vem do view model (relógio falso do <see cref="TodayHarnessContext"/>).
/// </summary>
public sealed class TodayDepartureViewTests
{
    // As lambdas dos testes devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira
    // async void e uma asserção que falha nunca chega ao xUnit (o teste passa sempre).

    private static readonly TimeSpan UntilCollapse = TodayListMotion.BarFill + TodayListMotion.Hold;

    // Posição e tamanho dos cartões na main antes do CollapseDecorator (três metas abertas), no celular a 320, 360 e
    // 412 e no desktop a 1100: o decorator não pode mexer em 1 px. De um cartão ao seguinte, a altura e a margem.
    [Theory]
    [InlineData(320, 467, 290, 116, 10)]
    [InlineData(360, 470, 330, 116, 10)]
    [InlineData(412, 470, 382, 116, 10)]
    [InlineData(1100, 140, 734, 86, 14)]
    public Task Cards_keep_their_geometry(double width, double top, double cardWidth, double cardHeight, double margin) =>
        HeadlessFluent.Session.Dispatch(async () =>
        {
            var (_, view, _) = await TodayViewHarness.Show(width, ThreeOpen);
            var cards = Cards(view).Where(c => c.IsEffectivelyVisible).ToList();
            cards.Should().HaveCount(3);
            for (var i = 0; i < cards.Count; i++)
            {
                var card = RectIn(cards[i], view);
                card.Left.Should().BeApproximately(8, 0.5, $"cartão {i}");
                card.Top.Should().BeApproximately(top + i * (cardHeight + margin), 0.5, $"cartão {i}");
                card.Width.Should().BeApproximately(cardWidth, 0.5, $"cartão {i}");
                card.Height.Should().BeApproximately(cardHeight, 0.5, $"cartão {i}");
            }
            List(view).Bounds.Height.Should().BeApproximately(3 * (cardHeight + margin), 0.5);
            return true;
        }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360, 10)]
    [InlineData(1100, 14)]
    public Task Each_card_closes_with_its_bottom_margin(double width, double margin) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // A margem de baixo fica dentro do decorator: fechado, ele não deixa o vão da margem.
        var (_, view, _) = await TodayViewHarness.Show(width, ThreeOpen);
        foreach (var card in Cards(view).Where(c => c.IsEffectivelyVisible))
        {
            var decorator = card.GetVisualParent().Should().BeOfType<CollapseDecorator>().Subject;
            card.Margin.Bottom.Should().Be(margin);
            decorator.Bounds.Height.Should().BeApproximately(card.Bounds.Height + margin, 0.5);
            (decorator.Openness, decorator.Opacity, decorator.RenderTransform).Should().Be((1, 1, null));
        }
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Leaving_card_stays_visible_until_collapse(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(width, c => ThreeOpenWithMesaFirst(context = c));
        var mesaTop = RectIn(Card(view, "Mesa"), List(view)).Top;

        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Mesa"));
        Settle(window);
        // Barra e pausa: o cartão fica no lugar, inteiro.
        var mesa = Decorator(view, "Mesa");
        (Card(view, "Mesa").IsEffectivelyVisible, mesa.Classes.Contains("collapsing")).Should().Be((true, false));
        RectIn(Card(view, "Mesa"), List(view)).Top.Should().BeApproximately(mesaTop, 0.5);

        context.Time.Advance(UntilCollapse - TimeSpan.FromMilliseconds(1));
        Settle(window);
        (Card(view, "Mesa").IsEffectivelyVisible, Decorator(view, "Mesa").Classes.Contains("collapsing")).Should().Be((true, false));

        // Fechando: ainda à vista, esmaecendo e fechando a altura.
        context.Time.Advance(TimeSpan.FromMilliseconds(1));
        Settle(window);
        (Card(view, "Mesa").IsEffectivelyVisible, Decorator(view, "Mesa").Classes.Contains("collapsing")).Should().Be((true, true));

        // No fim, vai para a outra vista.
        context.Time.Advance(TodayListMotion.Collapse);
        Settle(window);
        Card(view, "Mesa").IsEffectivelyVisible.Should().BeFalse();
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(412)]
    [InlineData(1100)]
    public Task Collapsed_card_leaves_no_gap(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(width, c => ThreeOpenWithMesaFirst(context = c));
        // Medido dentro da lista: o que muda acima dela ao cumprir a meta (destaque, quadros) não entra na conta.
        var mesaTop = RectIn(Card(view, "Mesa"), List(view)).Top;
        var lerTop = RectIn(Card(view, "Ler"), List(view)).Top;
        lerTop.Should().BeGreaterThan(mesaTop);

        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Mesa"));
        context.Time.Advance(UntilCollapse);
        Settle(window);
        // O relógio das animações do headless não avança de forma confiável: tira as transições para ver o alvo.
        var mesa = Decorator(view, "Mesa");
        mesa.Transitions = null;
        Settle(window);

        mesa.Openness.Should().Be(0);
        mesa.Bounds.Height.Should().Be(0);
        Card(view, "Mesa").IsEffectivelyVisible.Should().BeTrue("ainda está saindo");
        RectIn(Card(view, "Ler"), List(view)).Top.Should().BeApproximately(mesaTop, 1, "o cartão de baixo sobe para o lugar dele");

        // No fim da partida, o cartão some sem o de baixo saltar.
        context.Time.Advance(TodayListMotion.Collapse);
        Settle(window);
        Card(view, "Mesa").IsEffectivelyVisible.Should().BeFalse();
        RectIn(Card(view, "Ler"), List(view)).Top.Should().BeApproximately(mesaTop, 1);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Card_rebuilt_mid_collapse_continues_where_it_stopped(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // Uma recarga (outra meta marcada, sincronização) 100 ms depois de o fechamento começar recria o cartão: ele
        // continua de onde parou, sem fechar de uma vez e sem os cartões de baixo saltarem.
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(width, c => ThreeOpenWithMesaFirst(context = c));
        var full = Decorator(view, "Mesa").Bounds.Height;
        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Mesa"));
        context.Time.Advance(UntilCollapse + TimeSpan.FromMilliseconds(100));

        context.Changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;
        Settle(window);

        var rebuilt = Decorator(view, "Mesa");
        rebuilt.Classes.Should().Contain("collapsing");
        // O resto da animação anda no relógio de verdade do headless: o cartão está no caminho, não fechado.
        rebuilt.Openness.Should().BeInRange(0.3, 0.95);
        rebuilt.Bounds.Height.Should().BeInRange(0.3 * full, 0.95 * full);
        rebuilt.Transitions!.Cast<TransitionBase>().Select(t => t.Duration).Should()
            .AllBeEquivalentTo(TodayListMotion.Collapse - TimeSpan.FromMilliseconds(100), "fecha no tempo que falta");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Collapsing_card_fades_lifts_and_shrinks(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(width, c => ThreeOpenWithMesaFirst(context = c));
        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Mesa"));
        context.Time.Advance(UntilCollapse);
        Settle(window);
        var mesa = Decorator(view, "Mesa");
        // As transições andam no tempo do fechamento.
        mesa.Transitions!.Cast<TransitionBase>().Select(t => (t.Property!.Name, t.Duration)).Should().BeEquivalentTo(
            [("Openness", TodayListMotion.Collapse), ("Opacity", TodayListMotion.Collapse), ("RenderTransform", TodayListMotion.Collapse)]);

        mesa.Transitions = null;
        Settle(window);

        mesa.Opacity.Should().Be(0);
        var matrix = mesa.RenderTransform!.Value;
        (matrix.M11, matrix.M22, matrix.M31, matrix.M32).Should().Be((0.96, 0.96, 0, -8));
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Arriving_card_grows_in(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // Desfeita de fora da tela (notificação, outro aparelho): a meta chega a "Em andamento", que está aberta.
        TodayHarnessContext context = null!;
        Goal mesa = null!;
        var (window, view, page) = await TodayViewHarness.Show(width, async c =>
        {
            context = c;
            mesa = await c.GoalService.CreateAsync(Completion("Mesa"), TestContext.Current.CancellationToken);
            await c.CheckinService.AdjustAsync(mesa.Id, 1, ct: TestContext.Current.CancellationToken);
            await c.GoalService.CreateAsync(NewDraft("Ler"), TestContext.Current.CancellationToken);
        });
        Card(view, "Mesa").IsEffectivelyVisible.Should().BeFalse();

        await context.CheckinService.AdjustAsync(mesa.Id, -1, ct: TestContext.Current.CancellationToken);
        context.Changes.NotifyChanged();
        Settle(window);
        await page.LoadCommand.ExecutionTask!;
        Settle(window);

        var arriving = Decorator(view, "Mesa");
        page.Goals.Single(g => g.Title == "Mesa").IsEntering.Should().BeTrue();
        // A transição anda no relógio de verdade do headless: confere-se que ainda está a caminho do aberto.
        arriving.Openness.Should().BeLessThan(1, "entra fechado e cresce");
        arriving.Opacity.Should().BeLessThan(1, "e esmaecido");
        Decorator(view, "Ler").Openness.Should().Be(1, "quem já estava na vista não anima");
        arriving.Transitions = null;
        (arriving.Openness, arriving.Opacity).Should().Be((1, 1));
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Destination_tile_pulses_when_the_departure_ends(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(width, c => ThreeOpenWithMesaFirst(context = c));
        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Mesa"));
        context.Time.Advance(UntilCollapse);
        Settle(window);
        Toggles(view).Select(t => t.Classes.Contains("pulsing")).Should().Equal(false, false);

        context.Time.Advance(TodayListMotion.Collapse);
        Settle(window);
        Toggles(view).Select(t => t.Classes.Contains("pulsing")).Should().Equal(false, true);

        context.Time.Advance(TodayListMotion.Pulse);
        Settle(window);
        Toggles(view).Select(t => t.Classes.Contains("pulsing")).Should().Equal(false, false);
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Second_pulse_replays_the_tile_animation() => HeadlessFluent.Session.Dispatch(async () =>
    {
        // Duas metas chegam a "Concluídas" com 100 ms de diferença: o ✓ pulsa de novo, do começo. A animação de estilo
        // anda no relógio de verdade do headless (o render timer); as esperas são curtas perto dos 400 ms do pulso.
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(360, async c =>
        {
            context = c;
            await c.GoalService.CreateAsync(Completion("Mesa"), TestContext.Current.CancellationToken);
            await c.GoalService.CreateAsync(Completion("Cama"), TestContext.Current.CancellationToken);
        });
        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Mesa"));
        context.Time.Advance(TimeSpan.FromMilliseconds(100));
        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Cama"));
        context.Time.Advance(TodayListMotion.Departure - TimeSpan.FromMilliseconds(100));
        Settle(window);
        var completed = Toggles(view)[1];
        completed.Classes.Should().Contain("pulsing");

        Tick();
        Thread.Sleep(120);
        Tick();
        Scale(completed).Should().BeGreaterThan(1, "o primeiro pulso cresce o quadro");

        context.Time.Advance(TimeSpan.FromMilliseconds(100));
        Settle(window);
        Tick();
        Scale(completed).Should().BeApproximately(1, 0.005, "o segundo pulso recomeça do começo");
        Thread.Sleep(120);
        Tick();
        Scale(completed).Should().BeGreaterThan(1);
        return true;
    }, TestContext.Current.CancellationToken);

    private static void Tick() => AvaloniaHeadlessPlatform.ForceRenderTimerTick();

    private static double Scale(Visual visual) => visual.RenderTransform?.Value.M11 ?? 1;

    private static async Task ThreeOpen(TodayHarnessContext c)
    {
        foreach (var name in new[] { "Ler", "Água", "Mesa" })
            await c.GoalService.CreateAsync(NewDraft(name), TestContext.Current.CancellationToken);
    }

    /// <summary>Mesa (de concluir) é a primeira criada: fica no alto da lista, com dois cartões embaixo.</summary>
    private static async Task ThreeOpenWithMesaFirst(TodayHarnessContext c)
    {
        await c.GoalService.CreateAsync(Completion("Mesa"), TestContext.Current.CancellationToken);
        c.Time.Advance(TimeSpan.FromMinutes(1));
        await c.GoalService.CreateAsync(NewDraft("Ler"), TestContext.Current.CancellationToken);
        c.Time.Advance(TimeSpan.FromMinutes(1));
        await c.GoalService.CreateAsync(NewDraft("Água"), TestContext.Current.CancellationToken);
    }

    private static List<Border> Cards(TodayView view) =>
        view.GetVisualDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("today-row") || (b.Classes.Contains("card") && b.Classes.Contains("today")))
            .ToList();

    private static Border Card(TodayView view, string title) =>
        Cards(view).Single(b => b.DataContext is TodayGoalViewModel g && g.Title == title);

    private static CollapseDecorator Decorator(TodayView view, string title) =>
        Card(view, title).GetVisualParent().Should().BeOfType<CollapseDecorator>().Subject;

    private static ItemsControl List(TodayView view) =>
        view.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.Classes.Contains("today-goals"));

    private static List<RadioButton> Toggles(TodayView view) =>
        view.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("stat-toggle")).ToList();

    private static Rect RectIn(Visual control, Visual relativeTo) =>
        new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(relativeTo)!.Value);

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

    private static GoalDraft Completion(string name) =>
        new(name, Recurrence.Daily, 1, "book", GoalColor.Purple, 120, new TimeOnly(9, 0), new TimeOnly(18, 0),
            WeekDays.Weekdays, null, null, Measure.Completion, null);
}
