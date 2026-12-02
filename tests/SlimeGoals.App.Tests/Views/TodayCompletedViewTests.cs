using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// Os quadros ▷ e ✓ do Hoje trocam a lista entre "Em andamento" e "Concluídas" (spec Concluidas_no_Hoje_v1 §4), no
/// celular e no desktop (apoio: <see cref="TodayViewHarness"/>).
/// </summary>
public sealed class TodayCompletedViewTests
{
    // As lambdas dos testes devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira
    // async void e uma asserção que falha nunca chega ao xUnit (o teste passa sempre).

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Tiles_switch_the_list(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, OneOpenAndOneMet);
        VisibleCards(view).Select(g => g.Title).Should().Equal("Ler");
        ListTitle(view).Should().Be(width < 720 ? "Metas de hoje" : "Suas metas de hoje");

        Click(window, Toggle(view, 1));
        page.ShowCompleted.Should().BeTrue();
        (Toggle(view, 0).IsChecked, Toggle(view, 1).IsChecked).Should().Be((false, true));
        VisibleCards(view).Select(g => g.Title).Should().Equal("Água");
        ListTitle(view).Should().Be("Concluídas hoje");

        Click(window, Toggle(view, 0));
        page.ShowCompleted.Should().BeFalse();
        (Toggle(view, 0).IsChecked, Toggle(view, 1).IsChecked).Should().Be((true, false));
        VisibleCards(view).Select(g => g.Title).Should().Equal("Ler");
        ListTitle(view).Should().Be(width < 720 ? "Metas de hoje" : "Suas metas de hoje");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Tiles_follow_the_view_model(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // Voltar ao Hoje reabre "Em andamento" pelo view model: o quadro marcado acompanha.
        var (window, view, page) = await TodayViewHarness.Show(width, OneOpenAndOneMet);
        page.ShowCompleted = true;
        Settle(window);
        (Toggle(view, 0).IsChecked, Toggle(view, 1).IsChecked).Should().Be((false, true));
        page.ShowCompleted = false;
        Settle(window);
        (Toggle(view, 0).IsChecked, Toggle(view, 1).IsChecked).Should().Be((true, false));
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Tiles_keep_their_names_for_screen_readers(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(width, OneOpenAndOneMet);
        (AutomationProperties.GetName(Toggle(view, 0)), AutomationProperties.GetName(Toggle(view, 1)))
            .Should().Be(("Em andamento", "Concluída"));
        (ToolTip.GetTip(Toggle(view, 0)), ToolTip.GetTip(Toggle(view, 1))).Should().Be(("Em andamento", "Concluída"));
        // Um nome só por quadro: o conteúdo não repete o nome do botão para o leitor de tela.
        foreach (var toggle in Toggles(view))
            toggle.GetVisualDescendants().OfType<Control>().Select(AutomationProperties.GetName)
                .Where(n => !string.IsNullOrEmpty(n)).Should().BeEmpty();
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Selected_tile_is_marked_without_hover(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, OneOpenAndOneMet);
        Toggles(view).Should().AllSatisfy(t => t.IsPointerOver.Should().BeFalse());
        ShouldBeMarked(view, selected: 0);

        page.ShowCompleted = true;
        Settle(window);
        Toggles(view).Should().AllSatisfy(t => t.IsPointerOver.Should().BeFalse());
        ShouldBeMarked(view, selected: 1);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Keyboard_focus_on_a_tile_is_visible(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, _) = await TodayViewHarness.Show(width, OneOpenAndOneMet);
        var toggle = Toggle(view, 1);
        toggle.Focusable.Should().BeTrue();
        FocusRing(toggle).IsVisible.Should().BeFalse();
        toggle.Focus(NavigationMethod.Tab).Should().BeTrue();
        Settle(window);
        FocusRing(toggle).IsVisible.Should().BeTrue();
        // O anel fica fora do quadro: não mexe no tamanho dele.
        var ring = new Rect(FocusRing(toggle).Bounds.Size).TransformToAABB(FocusRing(toggle).TransformToVisual(toggle)!.Value);
        (ring.Left < 0, ring.Top < 0, ring.Right > toggle.Bounds.Width, ring.Bottom > toggle.Bounds.Height)
            .Should().Be((true, true, true, true));
        return true;
    }, TestContext.Current.CancellationToken);

    // Medidas dos quadros na main (antes de virarem botões): posição na página, tamanho e o conteúdo (ícone e número)
    // dentro do quadro. Celular a 320, 360 e 412 com e sem a classe compact do shell; desktop a 1100.
    [Theory]
    [InlineData(320, false, 8, 278, 89, 56, 17, 13, 55, 29.68)]
    [InlineData(360, false, 8, 278, 102, 60, 19, 13, 63, 34)]
    [InlineData(412, false, 8, 278, 119, 60, 28, 13, 63, 34)]
    [InlineData(320, true, 0, 245, 95, 56, 16, 11, 63, 34)]
    [InlineData(360, true, 0, 245, 108, 56, 23, 11, 63, 34)]
    [InlineData(412, true, 0, 245, 125, 56, 31, 11, 63, 34)]
    [InlineData(1100, false, 758, 265, 154, 56, 45, 11, 63, 34)]
    public Task Tiles_keep_their_geometry(double width, bool compact, double left, double top, double tileWidth, double tileHeight,
        double contentLeft, double contentTop, double contentWidth, double contentHeight) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, _) = await TodayViewHarness.Show(width);
        if (compact)
        {
            window.Classes.Add("compact");
            Settle(window);
        }
        var tiles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("stat") && b.IsEffectivelyVisible).ToList();
        tiles.Should().HaveCount(width < 720 ? 3 : 2);
        for (var i = 0; i < tiles.Count; i++)
        {
            var tile = RectIn(tiles[i], view);
            // De um quadro ao seguinte: a largura dele e o espaço da grade (12).
            tile.Left.Should().BeApproximately(left + i * (tileWidth + 12), 0.5, $"quadro {i}");
            tile.Top.Should().BeApproximately(top, 0.5, $"quadro {i}");
            tile.Width.Should().BeApproximately(tileWidth, 0.5, $"quadro {i}");
            tile.Height.Should().BeApproximately(tileHeight, 0.5, $"quadro {i}");
            var grid = tiles[i].GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("stat-wide"));
            var content = grid.GetVisualChildren().OfType<Control>().Select(c => RectIn(c, tiles[i])).Aggregate((a, b) => a.Union(b));
            content.Left.Should().BeApproximately(contentLeft, 0.5, $"conteúdo do quadro {i}");
            content.Top.Should().BeApproximately(contentTop, 0.5, $"conteúdo do quadro {i}");
            content.Width.Should().BeApproximately(contentWidth, 0.5, $"conteúdo do quadro {i}");
            content.Height.Should().BeApproximately(contentHeight, 0.5, $"conteúdo do quadro {i}");
        }
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Streak_tile_is_not_a_toggle(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(width, OneOpenAndOneMet);
        var streak = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("stat") && b.Classes.Contains("streak"));
        streak.IsEffectivelyVisible.Should().BeTrue();
        streak.GetVisualAncestors().TakeWhile(a => a is not UniformGrid).OfType<ToggleButton>().Should().BeEmpty();
        streak.GetSelfAndVisualDescendants().OfType<InputElement>().Where(e => e.Focusable).Should().BeEmpty();
        Toggles(view).Should().HaveCount(2);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Empty_view_message_shows_in_place_of_the_list(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // Só uma meta, cumprida: "Em andamento" fica vazia; "Concluídas" tem a meta.
        var (window, view, _) = await TodayViewHarness.Show(width, async c =>
        {
            var goal = await c.GoalService.CreateAsync(NewDraft("Água"), TestContext.Current.CancellationToken);
            await c.CheckinService.AdjustAsync(goal.Id, 3, ct: TestContext.Current.CancellationToken);
        });
        VisibleCards(view).Should().BeEmpty();
        ViewEmptyText(view).Should().Be("Tudo feito por hoje.");
        FilterEmptyIsVisible(view).Should().BeFalse();

        Click(window, Toggle(view, 1));
        VisibleCards(view).Select(g => g.Title).Should().Equal("Água");
        ViewEmptyText(view).Should().BeNull();

        // Sem meta cumprida, "Concluídas" fica vazia.
        window.Close();
        var (window2, view2, page2) = await TodayViewHarness.Show(width, async c =>
            await c.GoalService.CreateAsync(NewDraft("Ler"), TestContext.Current.CancellationToken));
        Click(window2, Toggle(view2, 1));
        VisibleCards(view2).Should().BeEmpty();
        ViewEmptyText(view2).Should().Be("Nenhuma meta concluída hoje ainda.");
        page2.ShowCompleted.Should().BeTrue();
        window2.Close();
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Timer_band_shows_when_its_card_is_in_the_other_view(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // O cronômetro ligado em "Concluídas" deixa o cartão lá (revisão final #1); em "Em andamento", a faixa do
        // cronômetro aparece no lugar dele, com Parar e Descartar.
        var (window, view, page) = await TodayViewHarness.Show(width, async c =>
        {
            var goal = await c.GoalService.CreateAsync(NewDraft("Estudar") with { Target = 60, Measure = Measure.Duration, Unit = null },
                TestContext.Current.CancellationToken);
            await c.CheckinService.AdjustAsync(goal.Id, 60, ct: TestContext.Current.CancellationToken);
            await c.GoalService.CreateAsync(NewDraft("Ler"), TestContext.Current.CancellationToken);
        });
        Click(window, Toggle(view, 1));
        await page.StartTimerCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Estudar"));
        Settle(window);
        VisibleCards(view).Select(g => g.Title).Should().Equal("Estudar");
        TimerBand(view).Should().BeNull();

        Click(window, Toggle(view, 0));
        VisibleCards(view).Select(g => g.Title).Should().Equal("Ler");
        TimerBand(view).Should().NotBeNull();
        TimerBand(view)!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)
            .Should().Contain("Cronômetro rodando em \"Estudar\" · 0:00:00");
        TimerBand(view)!.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content)
            .Should().Equal("Parar", "Descartar");

        Click(window, Toggle(view, 1));
        TimerBand(view).Should().BeNull();
        return true;
    }, TestContext.Current.CancellationToken);

    /// <summary>A faixa do cronômetro sem cartão à vista, se aparece.</summary>
    private static Border? TimerBand(TodayView view) =>
        view.GetVisualDescendants().OfType<Border>().SingleOrDefault(b => b.Classes.Contains("inline-panel") && b.IsEffectivelyVisible
            && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.StartsWith("Cronômetro", StringComparison.Ordinal) == true));

    private static async Task OneOpenAndOneMet(TodayHarnessContext c)
    {
        var open = await c.GoalService.CreateAsync(NewDraft("Ler"), TestContext.Current.CancellationToken);
        await c.CheckinService.AdjustAsync(open.Id, 1, ct: TestContext.Current.CancellationToken);
        var met = await c.GoalService.CreateAsync(NewDraft("Água"), TestContext.Current.CancellationToken);
        await c.CheckinService.AdjustAsync(met.Id, 3, ct: TestContext.Current.CancellationToken);
    }

    private static List<RadioButton> Toggles(TodayView view) =>
        view.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("stat-toggle")).ToList();

    private static RadioButton Toggle(TodayView view, int index) => Toggles(view)[index];

    private static Border TileOf(RadioButton toggle) =>
        toggle.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("stat"));

    private static Border FocusRing(RadioButton toggle) =>
        toggle.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_FocusRing");

    private static void ShouldBeMarked(TodayView view, int selected)
    {
        var on = TileOf(Toggle(view, selected));
        var off = TileOf(Toggle(view, 1 - selected));
        Color(on.Background).Should().NotBe(Color(off.Background), "o fundo do quadro aberto muda");
        Color(on.BorderBrush).Should().NotBe(Color(off.BorderBrush), "a borda do quadro aberto muda");
        Color(on.Background).Should().Be(Resource("Selected"));
        Color(on.BorderBrush).Should().Be(Resource("PrimarySoft"));
        // O quadro sem a vista continua como era: o fundo e a borda dos blocos.
        Color(off.Background).Should().Be(Resource("Tile"));
        Color(off.BorderBrush).Should().Be(Resource("Border"));

        Color? Resource(string key) =>
            on.TryFindResource(key, on.ActualThemeVariant, out var value) ? ((ISolidColorBrush)value!).Color : null;
    }

    private static Color? Color(IBrush? brush) => (brush as ISolidColorBrush)?.Color;

    private static IEnumerable<TodayGoalViewModel> VisibleCards(TodayView view) =>
        view.GetVisualDescendants().OfType<Border>()
            .Where(b => (b.Classes.Contains("today-row") || (b.Classes.Contains("card") && b.Classes.Contains("today"))) && b.IsEffectivelyVisible)
            .Select(b => (TodayGoalViewModel)b.DataContext!);

    private static string? ListTitle(TodayView view) =>
        view.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("today-list-header"))
            .GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("section-title") && t.IsEffectivelyVisible).Text;

    private static string? ViewEmptyText(TodayView view) =>
        view.GetVisualDescendants().OfType<TextBlock>()
            .SingleOrDefault(t => t.Classes.Contains("today-view-empty") && t.IsEffectivelyVisible)?.Text;

    private static bool FilterEmptyIsVisible(TodayView view) =>
        view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Nenhuma meta de hoje com essas tags." && t.IsEffectivelyVisible);

    private static Rect RectIn(Visual control, Visual relativeTo) =>
        new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(relativeTo)!.Value);

    // Um clique de verdade no centro do quadro: passa pelo teste de acerto, como o toque no celular.
    private static void Click(Window window, Control target)
    {
        var center = RectIn(target, window).Center;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        // Tira o ponteiro de cima, para o teste não depender do hover.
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
