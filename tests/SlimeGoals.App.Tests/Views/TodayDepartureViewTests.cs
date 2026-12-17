using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Diagnostics;
using Avalonia.Headless;
using Avalonia.Media;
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
    // 412 e no desktop a 1100: o decorator não pode mexer em 1 px. De um cartão ao seguinte, a altura e a margem. As
    // três metas com lembrete põem o carrossel, em duas linhas, no cartão da próxima notificação.
    [Theory]
    [InlineData(320, 491, 290, 116, 10)]
    [InlineData(360, 494, 330, 116, 10)]
    [InlineData(412, 494, 382, 116, 10)]
    [InlineData(1100, 164, 734, 86, 14)]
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
    public Task Reload_mid_collapse_keeps_the_card_closing(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // Uma recarga (outra meta marcada, sincronização) 100 ms depois de o fechamento começar não recria o cartão: a
        // mesma caixa segue fechando, sem reabrir nem recomeçar a curva, e os cartões de baixo não saltam. O resto da
        // animação anda no relógio de verdade do headless, que não dá para segurar; por isso o teste grava os valores
        // que a caixa assume e depois espera o tempo inteiro do fechamento, que só pode ter passado.
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(width, c => ThreeOpenWithMesaFirst(context = c));
        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Mesa"));
        context.Time.Advance(UntilCollapse + TimeSpan.FromMilliseconds(100));
        Settle(window);
        var leaving = Decorator(view, "Mesa");
        leaving.Classes.Should().Contain("collapsing");
        var shown = new List<double>();
        using var opennessTrail = CollapseDecorator.OpennessProperty.Changed.AddClassHandler<CollapseDecorator>((d, _) =>
        {
            if (d == leaving)
                shown.Add(d.Openness);
        });

        context.Changes.NotifyChanged();
        await page.LoadCommand.ExecutionTask!;
        Settle(window);

        Decorator(view, "Mesa").Should().BeSameAs(leaving, "a recarga não recria o cartão");
        leaving.Classes.Should().Contain("collapsing");
        shown.Should().BeInDescendingOrder("a caixa só fecha: a recarga não a reabre");
        leaving.Transitions!.Cast<TransitionBase>().Select(t => t.Duration).Should()
            .AllBeEquivalentTo(TodayListMotion.Collapse, "a curva do fechamento não recomeça");

        // O relógio da transição conta do primeiro tique que ela recebe; depois do fechamento inteiro, terminou.
        Tick();
        Thread.Sleep(TodayListMotion.Collapse);
        Tick();
        Settle(window);
        leaving.Openness.Should().Be(0, "a animação corre na vista e fecha o cartão");
        leaving.Bounds.Height.Should().Be(0);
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
    public Task Card_that_left_and_comes_back_grows_in(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // A meta concluída aqui saiu para "Concluídas"; desfeita de fora da tela (notificação, outro aparelho), ela volta
        // a "Em andamento", que está aberta. A caixa é a mesma de antes, já carregada: entra fechada e cresce de novo.
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(width, c => ThreeOpenWithMesaFirst(context = c));
        var mesa = page.Goals.Single(g => g.Title == "Mesa");
        await page.CompleteCommand.ExecuteAsync(mesa);
        context.Time.Advance(TodayListMotion.Departure);
        Settle(window);
        var box = Decorator(view, "Mesa");
        box.IsEffectivelyVisible.Should().BeFalse("terminou de sair");
        var shown = new List<double>();
        using var opennessTrail = CollapseDecorator.OpennessProperty.Changed.AddClassHandler<CollapseDecorator>((d, _) =>
        {
            if (d == box)
                shown.Add(d.Openness);
        });

        await context.CheckinService.AdjustAsync(mesa.Goal.Id, -1, ct: TestContext.Current.CancellationToken);
        context.Changes.NotifyChanged();
        Settle(window);
        await page.LoadCommand.ExecutionTask!;
        Settle(window);

        Decorator(view, "Mesa").Should().BeSameAs(box);
        box.IsEffectivelyVisible.Should().BeTrue();
        shown.Should().NotBeEmpty("o cartão que volta anima a altura");
        shown[0].Should().Be(0, "entra fechado");
        Tick();
        Thread.Sleep(TodayListMotion.Collapse);
        Tick();
        Settle(window);
        (box.Openness, box.Opacity).Should().Be((1, 1), "e termina aberto");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Arriving_card_grows_in(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // Desfeita de fora da tela (notificação, outro aparelho): a meta chega a "Em andamento", que está aberta. A
        // transição anda no relógio de verdade do headless, que não dá para segurar: numa máquina lenta ela já terminou
        // quando o teste olha. Por isso ele grava os valores que o cartão assume (o primeiro sai antes de qualquer tique
        // do relógio) e depois espera o tempo inteiro da entrada, que só pode ter passado.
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
        var shown = new Dictionary<CollapseDecorator, List<double>>();
        var faded = new Dictionary<CollapseDecorator, List<double>>();
        var others = new Dictionary<CollapseDecorator, List<double>>();
        using var opennessTrail = CollapseDecorator.OpennessProperty.Changed.AddClassHandler<CollapseDecorator>((d, _) =>
        {
            Record(shown, d, d.Openness);
            Record(others, d, d.Openness, "Ler");
        });
        using var opacityTrail = Visual.OpacityProperty.Changed.AddClassHandler<CollapseDecorator>(
            (d, _) => Record(faded, d, d.Opacity));

        await context.CheckinService.AdjustAsync(mesa.Id, -1, ct: TestContext.Current.CancellationToken);
        context.Changes.NotifyChanged();
        Settle(window);
        await page.LoadCommand.ExecutionTask!;
        Settle(window);

        var arriving = Decorator(view, "Mesa");
        page.Goals.Single(g => g.Title == "Mesa").IsEntering.Should().BeTrue();
        var opened = shown.GetValueOrDefault(arriving, []);
        opened.Should().NotBeEmpty("o cartão que chega anima a altura");
        opened[0].Should().Be(0, "entra fechado");
        opened.Should().BeInAscendingOrder("e só cresce");
        var opacities = faded.GetValueOrDefault(arriving, []);
        opacities.Should().NotBeEmpty("o cartão que chega anima a opacidade");
        opacities[0].Should().Be(0, "entra esmaecido");
        opacities.Should().BeInAscendingOrder("e só clareia");
        arriving.Transitions!.Cast<TransitionBase>().Select(t => (t.Property!.Name, t.Duration)).Should().BeEquivalentTo(
            [("Openness", TodayListMotion.Collapse), ("Opacity", TodayListMotion.Collapse), ("RenderTransform", TodayListMotion.Collapse)],
            "cresce no tempo do fechamento");
        others.Should().BeEmpty("quem já estava na vista não anima");

        // O relógio da transição conta do primeiro tique que ela recebe; depois da entrada inteira, terminou.
        Tick();
        Thread.Sleep(TodayListMotion.Collapse);
        Tick();
        Settle(window);
        (arriving.Openness, arriving.Opacity).Should().Be((1, 1), "a animação corre na vista e abre o cartão");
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
        // anda no relógio de verdade do headless, que não dá para segurar (o render timer também tica sozinho a 60 Hz
        // dentro do Settle), e o teste não lê o meio do pulso. Um pulso começou se, depois do gatilho, uma animação
        // escreveu a escala (um tique no meio do caminho) ou se ela tem o valor da animação logo depois de um tique: o
        // primeiro tique de uma animação nova é o instante zero dela. E esperar o pulso inteiro só pode passar do tempo.
        TodayHarnessContext context = null!;
        var (window, view, page) = await TodayViewHarness.Show(360, async c =>
        {
            context = c;
            await c.GoalService.CreateAsync(Completion("Mesa"), TestContext.Current.CancellationToken);
            await c.GoalService.CreateAsync(Completion("Cama"), TestContext.Current.CancellationToken);
        });
        var completed = Toggles(view)[1];
        var writes = 0;
        using var scaleTrail = ScaleTransform.ScaleXProperty.Changed.AddClassHandler<ScaleTransform>((scale, e) =>
        {
            if (e.Priority == BindingPriority.Animation && completed.RenderTransform is TransformGroup group
                && group.Children.Contains(scale))
                writes++;
        });
        bool Started(int writesBefore)
        {
            Tick();
            return writes > writesBefore || Pulsing(completed);
        }

        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Mesa"));
        context.Time.Advance(TimeSpan.FromMilliseconds(100));
        await page.CompleteCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Cama"));
        var first = writes;
        context.Time.Advance(TodayListMotion.Departure - TimeSpan.FromMilliseconds(100));
        Settle(window);
        completed.Classes.Should().Contain("pulsing");
        Started(first).Should().BeTrue("o primeiro pulso anima o quadro");
        EndPulse();
        Pulsing(completed).Should().BeFalse("no relógio de verdade o primeiro pulso já terminou");
        completed.Classes.Should().Contain("pulsing", "no relógio do view model ele ainda não acabou");

        var second = writes;
        context.Time.Advance(TimeSpan.FromMilliseconds(100));
        Settle(window);
        Started(second).Should().BeTrue("o segundo pulso recomeça a animação");
        return true;
    }, TestContext.Current.CancellationToken);

    private static void Tick() => AvaloniaHeadlessPlatform.ForceRenderTimerTick();

    /// <summary>
    /// Leva até o fim um pulso que já recebeu o primeiro tique: o relógio da animação conta a partir dele, e a animação
    /// que chega ao fim tira o valor dela num trabalho do dispatcher.
    /// </summary>
    private static void EndPulse()
    {
        Thread.Sleep(TodayListMotion.Pulse);
        Tick();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Record(
        Dictionary<CollapseDecorator, List<double>> trail, CollapseDecorator decorator, double value, string title = "Mesa")
    {
        // Antes de entrar na árvore o cartão ainda não aparece; o estilo já fechado dele ali não conta.
        if (decorator.DataContext is not TodayGoalViewModel g || g.Title != title || !decorator.IsAttachedToVisualTree())
            return;
        if (!trail.TryGetValue(decorator, out var values))
            trail[decorator] = values = [];
        if (values.Count == 0 || values[^1] != value)
            values.Add(value);
    }

    /// <summary>
    /// Há uma animação de estilo escrevendo a escala do quadro agora: o valor dela tem a prioridade de animação. Quando
    /// a animação termina, o valor sai e a escala volta à base.
    /// </summary>
    private static bool Pulsing(Visual visual) =>
        visual.RenderTransform is TransformGroup group && group.Children.OfType<ScaleTransform>()
            .Any(scale => scale.GetDiagnostic(ScaleTransform.ScaleXProperty).Priority == BindingPriority.Animation);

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
