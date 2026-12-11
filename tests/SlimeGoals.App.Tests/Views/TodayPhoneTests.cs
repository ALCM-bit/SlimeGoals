using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;
using Path = Avalonia.Controls.Shapes.Path;

namespace SlimeGoals.App.Tests.Views;

/// <summary>O Hoje com a forma do celular, numa janela headless (apoio: <see cref="TodayViewHarness"/>).</summary>
public sealed class TodayPhoneTests
{
    // As lambdas dos testes devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira
    // async void e uma asserção que falha nunca chega ao xUnit (o teste passa sempre).

    [Fact]
    public Task The_harness_shows_the_phone_shape_at_360() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(360);
        view.FindControl<DockPanel>("PageRoot")!.Classes.Should().Contain("phone");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_tiles_show_icon_and_number_without_labels(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(width);
        var tiles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("stat") && b.IsEffectivelyVisible).ToList();
        tiles.Should().HaveCount(3);
        view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Classes.Contains("stat-label"))
            .Should().BeEmpty();
        // O nome fica no botão em volta do quadro (▷ e ✓, que trocam a vista) ou dentro dele (a sequência).
        tiles.Select(t => t.GetLogicalParent<RadioButton>() is { } toggle ? AutomationProperties.GetName(toggle)
                : t.GetVisualDescendants().OfType<Control>().Select(AutomationProperties.GetName).FirstOrDefault(n => !string.IsNullOrEmpty(n)))
            .Should().Equal("Em andamento", "Concluída", "Sequência: 0 dias");
        tiles.Select(t => t.Bounds.Height).Distinct().Should().ContainSingle();
        tiles.Select(t => t.Bounds.Width).Distinct().Should().ContainSingle();
        foreach (var tile in tiles)
            ContentShouldBeCentered(tile);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_tiles_fit_and_center_two_digit_counts(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, page) = await TodayViewHarness.Show(width, async c =>
        {
            for (var i = 0; i < 12; i++)
            {
                // 12 metas com 1 de 3 (em andamento) e 12 com 3 de 3 (concluídas): dois dígitos nos dois blocos.
                var open = await c.GoalService.CreateAsync(NewDraft($"Andamento {i}"), TestContext.Current.CancellationToken);
                await c.CheckinService.AdjustAsync(open.Id, 1, ct: TestContext.Current.CancellationToken);
                var done = await c.GoalService.CreateAsync(NewDraft($"Feita {i}"), TestContext.Current.CancellationToken);
                await c.CheckinService.AdjustAsync(done.Id, 3, ct: TestContext.Current.CancellationToken);
            }
        });
        page.InProgress.Should().BeGreaterThanOrEqualTo(10);
        page.Completed.Should().BeGreaterThanOrEqualTo(10);
        var tiles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("stat") && b.IsEffectivelyVisible).ToList();
        tiles.Should().HaveCount(3);
        foreach (var tile in tiles)
            ContentShouldBeCentered(tile);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_tiles_fit_and_center_three_digit_counts(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // 100 metas em andamento: três dígitos no primeiro bloco (uma sequência de 100 dias tem a mesma largura).
        var (_, view, page) = await TodayViewHarness.Show(width, async c =>
        {
            for (var i = 0; i < 100; i++)
            {
                var open = await c.GoalService.CreateAsync(NewDraft($"Andamento {i}"), TestContext.Current.CancellationToken);
                await c.CheckinService.AdjustAsync(open.Id, 1, ct: TestContext.Current.CancellationToken);
            }
        });
        page.InProgress.Should().BeGreaterThanOrEqualTo(100);
        var tiles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("stat") && b.IsEffectivelyVisible).ToList();
        foreach (var tile in tiles)
            ContentShouldBeCentered(tile);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_card_shows_the_first_tag_and_a_more_button(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, _) = await TodayViewHarness.Show(width, async c =>
        {
            var draft = NewDraft("Beber água") with { Tags = ["Casa", "Hidratação", "Hábitos", "Manhã", "Rotina", "Saúde"] };
            await c.GoalService.CreateAsync(draft, TestContext.Current.CancellationToken);
        });
        var card = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("card") && b.Classes.Contains("today"));
        var chip = card.GetVisualDescendants().OfType<TagChip>().Where(c => c.IsEffectivelyVisible).Should().ContainSingle().Subject;
        var more = card.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("more-tags"));
        (more.IsEffectivelyVisible, ((TextBlock)more.Content!).Text).Should().Be((true, "+5"));

        // Na mesma linha, centrados na vertical, e dentro da largura do cartão.
        var chipRect = new Rect(chip.Bounds.Size).TransformToAABB(chip.TransformToVisual(card)!.Value);
        var moreText = (TextBlock)more.Content!;
        var moreRect = new Rect(moreText.Bounds.Size).TransformToAABB(moreText.TransformToVisual(card)!.Value);
        (chipRect.Center.Y - moreRect.Center.Y).Should().BeApproximately(0, 1);
        chipRect.Right.Should().BeLessThan(moreRect.Left);
        moreRect.Right.Should().BeLessThanOrEqualTo(card.Bounds.Width);

        // O balão traz as seis tags e abre dentro da janela.
        more.Flyout!.ShowAt(more);
        Dispatcher.UIThread.RunJobs();
        var presenter = TopLevel.GetTopLevel(more)!.GetVisualDescendants().OfType<FlyoutPresenter>().FirstOrDefault()
            ?? OverlayLayer.GetOverlayLayer(more)!.GetVisualDescendants().OfType<FlyoutPresenter>().Single();
        presenter.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => t is "Casa" or "Hidratação" or "Hábitos" or "Manhã" or "Rotina" or "Saúde")
            .Should().HaveCount(6);
        var rect = new Rect(presenter.Bounds.Size).TransformToAABB(presenter.TransformToVisual(window)!.Value);
        rect.Width.Should().BeGreaterThan(0);
        rect.Left.Should().BeGreaterThanOrEqualTo(-0.5);
        rect.Right.Should().BeLessThanOrEqualTo(window.Bounds.Width + 0.5);
        more.Flyout.Hide();
        return true;
    }, TestContext.Current.CancellationToken);

    // ===== Cabeçalho do celular (decisão 25): o sino à direita do título e o cartão da próxima notificação abaixo =====

    private const string LongTitle = "Beber água com limão e gengibre antes do almoço todos os dias";

    [Fact]
    public Task Phone_header_has_the_bell_beside_the_title_and_the_card_below_full_width() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, page) = await TodayViewHarness.Show(360, WithReminderToday("Beber água"));
        page.HasReminderToday.Should().BeTrue("o arranjo precisa de um lembrete hoje");
        var header = Header(view);
        var title = Title(view);
        var bell = Bell(view);
        bell.IsEffectivelyVisible.Should().BeTrue();
        var titleRect = RectIn(title, view);
        var bellRect = RectIn(bell, view);
        bellRect.Left.Should().BeGreaterThan(titleRect.Right, "o sino fica à direita do título");
        bellRect.Center.Y.Should().BeApproximately(titleRect.Center.Y, 1, "o sino fica na mesma faixa do título");

        var card = Card(view);
        card.IsEffectivelyVisible.Should().BeTrue();
        var cardRect = RectIn(card, view);
        cardRect.Top.Should().BeGreaterThan(titleRect.Bottom, "o cartão fica abaixo do título");
        cardRect.Top.Should().BeGreaterThanOrEqualTo(bellRect.Bottom, "o cartão não passa sob o sino");
        var headerRect = RectIn(header, view);
        cardRect.Width.Should().BeApproximately(headerRect.Width, 1, "o cartão ocupa a largura da página");
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Phone_has_no_pause_button_nor_pause_strip() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(360, WithReminderToday("Beber água"));
        view.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Content as string == "Pausar lembretes").Should().BeEmpty();

        await Toggle(window, page);
        page.IsPaused.Should().BeTrue();
        var card = Card(view);
        view.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && t.Text == "Lembretes pausados" && !card.IsVisualAncestorOf(t))
            .Should().BeEmpty("a pausa aparece só no cartão da próxima notificação");
        card.IsEffectivelyVisible.Should().BeTrue();
        card.GetVisualDescendants().OfType<TextBlock>().Should().Contain(t => t.IsEffectivelyVisible && t.Text == "Lembretes pausados");
        card.GetVisualDescendants().OfType<Button>().Should().Contain(b => b.IsEffectivelyVisible && b.Content as string == "Retomar");
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Phone_bell_pauses_and_resumes_with_one_tap() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(360, WithReminderToday("Beber água"));
        var bell = Bell(view);
        bell.IsEffectivelyVisible.Should().BeTrue();

        await Tap(window, page, bell);
        page.IsPaused.Should().BeTrue();
        await Tap(window, page, Bell(view));
        page.IsPaused.Should().BeFalse();
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(412)]
    public Task Phone_bell_and_card_line_up_with_the_hero_and_keep_the_rhythm(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(width, WithReminderToday("Beber água"));
        var title = RectIn(Title(view), view);
        var bell = RectIn(BellGlyph(view), view);
        var card = RectIn(Card(view), view);
        var hero = RectIn(Hero(view), view);
        var tiles = RectIn(Tiles(view), view);

        // O desenho do sino (e não a caixa do botão, que tem padding) encosta na borda direita do conteúdo, como o
        // título encosta na esquerda.
        bell.Center.Y.Should().BeApproximately(title.Center.Y, 1, "o sino centrado na altura do título");
        bell.Right.Should().BeApproximately(hero.Right, 1, "o sino encosta na borda direita do conteúdo");
        card.Left.Should().BeApproximately(hero.Left, 1, "o cartão alinha com o destaque à esquerda");
        card.Right.Should().BeApproximately(hero.Right, 1, "o cartão alinha com o destaque à direita");

        // O ritmo da página: título → cartão, cartão → destaque e destaque → blocos com o mesmo espaço.
        var rhythm = tiles.Top - hero.Bottom;
        (card.Top - title.Bottom).Should().BeApproximately(rhythm, 1, "título → cartão");
        (hero.Top - card.Bottom).Should().BeApproximately(rhythm, 1, "cartão → destaque");
        return true;
    }, TestContext.Current.CancellationToken);

    // O cartão da próxima notificação começa onde começa o conteúdo do destaque: o desenho do sino do cartão na mesma
    // reta do texto do destaque. Vale sem e com .compact (no app, o celular é sempre compacto: destaque com padding 16).
    [Theory]
    [InlineData(320, false)]
    [InlineData(360, false)]
    [InlineData(412, false)]
    [InlineData(320, true)]
    [InlineData(360, true)]
    [InlineData(412, true)]
    public Task Phone_card_glyph_lines_up_with_the_hero_content(double width, bool compact) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, _) = await TodayViewHarness.Show(width, WithReminderToday("Beber água", new TimeOnly(13, 15)));
        if (compact)
            MakeCompact(window);
        var hero = Hero(view);
        var heroContentLeft = RectIn(hero, view).Left + hero.BorderThickness.Left + hero.Padding.Left;
        var card = Card(view);
        var glyph = card.GetVisualDescendants().OfType<Viewbox>().Single(v => v.IsEffectivelyVisible);
        RectIn(glyph, view).Left.Should().BeApproximately(heroContentLeft, 1, "o sino do cartão na reta do texto do destaque");
        RectIn(card, view).Right.Should().BeApproximately(RectIn(hero, view).Right, 1);

        // No app (compacto), "Próxima notificação" cabe inteiro mesmo a 320 com a pílula "em 1 h 15 min".
        if (compact)
        {
            var label = card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Próxima notificação");
            var natural = new TextBlock { Text = label.Text, FontSize = label.FontSize, FontWeight = label.FontWeight, FontFamily = label.FontFamily };
            natural.Measure(Size.Infinity);
            label.Bounds.Width.Should().BeGreaterThanOrEqualTo(natural.DesiredSize.Width - 0.5, "o rótulo não é cortado");
        }
        return true;
    }, TestContext.Current.CancellationToken);

    // O "+N" é o único caminho para as outras tags no celular: alvo de toque de 44×44, sem crescer a linha das tags nem
    // o cartão, e com o texto onde estava (ao lado do chip, centrado com ele).
    [Theory]
    [InlineData(320, false)]
    [InlineData(360, false)]
    [InlineData(360, true)]
    public Task Phone_more_tags_is_a_44px_target_without_growing_the_card(double width, bool compact) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, _) = await TodayViewHarness.Show(width, async c =>
        {
            await c.GoalService.CreateAsync(NewDraft("Meta A") with { Tags = ["Casa", "Saúde", "Rotina"] }, TestContext.Current.CancellationToken);
            await c.GoalService.CreateAsync(NewDraft("Meta B") with { Tags = ["Casa"] }, TestContext.Current.CancellationToken);
        });
        if (compact)
            MakeCompact(window);
        Border GoalCard(string title) => view.GetVisualDescendants().OfType<Border>()
            .Single(b => b.Classes.Contains("card") && b.Classes.Contains("today") && b.DataContext is TodayGoalViewModel { Title: var t } && t == title);
        var withMore = GoalCard("Meta A");
        var single = GoalCard("Meta B");
        var tags = withMore.GetVisualDescendants().OfType<TodayGoalTags>().Single();
        var singleTags = single.GetVisualDescendants().OfType<TodayGoalTags>().Single();
        var chip = tags.GetVisualDescendants().OfType<TagChip>().Single(c => c.IsEffectivelyVisible);
        var more = tags.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("more-tags"));
        var text = more.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("more-tags"));

        more.Bounds.Width.Should().BeGreaterThanOrEqualTo(44);
        more.Bounds.Height.Should().BeGreaterThanOrEqualTo(44);
        tags.Bounds.Height.Should().Be(chip.Bounds.Height, "a linha das tags fica da altura do chip");
        tags.Bounds.Height.Should().Be(singleTags.Bounds.Height);
        withMore.Bounds.Height.Should().Be(single.Bounds.Height, "o \"+N\" não cresce o cartão");

        var chipRect = RectIn(chip, withMore);
        var textRect = RectIn(text, withMore);
        textRect.Center.Y.Should().BeApproximately(chipRect.Center.Y, 1, "o \"+N\" centrado com o chip");
        (textRect.Left - chipRect.Right).Should().BeApproximately(14, 1, "o \"+N\" onde estava: 8 de espaço e 6 de padding");

        // O toque nas bordas do alvo, fora do desenho do "+N", chega ao botão. O teste de toque usa o último quadro
        // desenhado, então desenha um com a forma atual.
        window.CaptureRenderedFrame();
        var center = RectIn(text, window).Center;
        foreach (var offset in new[] { new Point(0, -21), new Point(0, 21), new Point(-21, 0), new Point(21, 0) })
        {
            var hit = window.InputHitTest(center + offset) as Visual;
            hit.Should().NotBeNull();
            (hit == more || hit!.GetVisualAncestors().Contains(more)).Should().BeTrue($"o toque em {offset} chega ao \"+N\"");
        }
        return true;
    }, TestContext.Current.CancellationToken);

    // A chama da sequência tem tokens próprios: não depende da paleta de metas, que a PR das cores personalizadas
    // reduz (GoalAmberFg sai do tema).
    [Fact]
    public Task Streak_flame_uses_its_own_tokens() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(360);
        var tile = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("stat-icon") && b.Classes.Contains("streak"));
        var path = tile.GetVisualDescendants().OfType<Path>().Single(p => p.Classes.Contains("stat-icon-path"));
        view.TryFindResource("StreakFlameFg", out var fg).Should().BeTrue();
        view.TryFindResource("StreakFlameBg", out var bg).Should().BeTrue();
        path.Stroke.Should().NotBeNull().And.BeSameAs(fg);
        tile.Background.Should().NotBeNull().And.BeSameAs(bg);
        ((ISolidColorBrush)fg!).Color.Should().Be(Color.Parse("#E8B86D"));
        ((ISolidColorBrush)bg!).Color.Should().Be(Color.Parse("#382E1A"));
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Phone_without_a_next_notification_leaves_no_gap_above_the_hero() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, page) = await TodayViewHarness.Show(360);
        (page.ShowReminders, page.ShowNotificationCard).Should().Be((true, false));
        Card(view).IsEffectivelyVisible.Should().BeFalse();
        Bell(view).IsEffectivelyVisible.Should().BeTrue();

        var title = RectIn(Title(view), view);
        var hero = RectIn(Hero(view), view);
        var tiles = RectIn(Tiles(view), view);
        (hero.Top - title.Bottom).Should().BeApproximately(tiles.Top - hero.Bottom, 1, "sem o cartão, o título → destaque segue o ritmo");
        return true;
    }, TestContext.Current.CancellationToken);

    // A 320 px, com a pílula mais larga ("em 1 h 15 min", lembrete às 13:15) e com "Retomar" (pausa).
    [Theory]
    [InlineData(320, false, 9)]
    [InlineData(320, false, 13)]
    [InlineData(320, true, 9)]
    [InlineData(360, true, 9)]
    [InlineData(412, false, 9)]
    public Task Phone_card_centers_its_content_and_trims_a_long_title(double width, bool paused, int fromHour) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var from = fromHour == 13 ? new TimeOnly(13, 15) : new TimeOnly(9, 0);
        var (window, view, page) = await TodayViewHarness.Show(width, WithReminderToday(LongTitle, from));
        page.HasNextNotificationIn.Should().BeTrue("o arranjo precisa do \"em X\" de um lembrete hoje");
        if (fromHour == 13)
            page.NextNotificationIn.Should().Be("em 1 h 15 min");
        if (paused)
            await Toggle(window, page);
        var card = Card(view);
        var inner = new Rect(card.Bounds.Size).Deflate(card.BorderThickness).Deflate(card.Padding);
        var icon = card.GetVisualDescendants().OfType<Viewbox>().First(v => v.IsEffectivelyVisible);
        // O texto: a linha do rótulo e, embaixo, a meta e o quando (na grade do cartão, duas linhas).
        var label = card.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("next-notification-label"));
        var text = card.GetVisualDescendants().OfType<StackPanel>().First(s => s.IsEffectivelyVisible);
        var pill = card.GetVisualDescendants().OfType<Control>()
            .Single(c => c.Classes.Contains("next-notification-pill") && c.IsEffectivelyVisible);
        var iconRect = RectIn(icon, card);
        var textRect = RectIn(label, card).Union(RectIn(text, card));
        var pillRect = RectIn(pill, card);

        textRect.Center.Y.Should().BeApproximately(iconRect.Center.Y, 1, "texto e ícone centrados");
        pillRect.Center.Y.Should().BeApproximately(iconRect.Center.Y, 1, "pílula e ícone centrados");
        pillRect.Left.Should().BeGreaterThanOrEqualTo(textRect.Right - 0.5, "a pílula não fica sob o texto");
        pillRect.Right.Should().BeLessThanOrEqualTo(inner.Right + 0.5, "a pílula fica inteira dentro do cartão");
        pillRect.Left.Should().BeGreaterThanOrEqualTo(inner.Left);
        RectIn(card, view).Right.Should().BeApproximately(RectIn(Hero(view), view).Right, 1);
        // Nenhum texto do cartão é cortado: cabe, termina em reticências ou quebra linha.
        foreach (var line in label.GetVisualChildren().Concat(text.GetVisualChildren()).OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
            line.TextLayout.Width.Should().BeLessThanOrEqualTo(line.Bounds.Width + 0.5, $"\"{line.Text}\" não pode ser cortado");

        if (!paused)
        {
            var title = card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == LongTitle);
            var titleRect = RectIn(title, card);
            titleRect.Right.Should().BeLessThanOrEqualTo(pillRect.Left + 0.5, "o título encolhe antes da pílula");
            title.TextLayout.TextLines.Should().ContainSingle().Which.HasCollapsed.Should().BeTrue("o título longo termina em reticências");
            // O MaxWidth de 200 do desktop não limita o celular: o título usa a largura que sobra no cartão.
            titleRect.Right.Should().BeApproximately(textRect.Right, 1);
            if (width >= 412)
                titleRect.Width.Should().BeGreaterThan(200);
        }
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Phone_keyboard_hides_the_notification_card_with_the_hero() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, _) = await TodayViewHarness.Show(360, WithReminderToday("Beber água"));
        Card(view).IsEffectivelyVisible.Should().BeTrue();

        view.FindControl<DockPanel>("PageRoot")!.Classes.Add("keyboard");
        Settle(window);

        (Hero(view).IsEffectivelyVisible, Tiles(view).IsEffectivelyVisible, Card(view).IsEffectivelyVisible)
            .Should().Be((false, false, false));
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Desktop_keeps_the_bell_and_the_card_beside_the_title() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(1100, WithReminderToday("Beber água"));
        var title = RectIn(Title(view), view);
        var bell = RectIn(Bell(view), view);
        var card = RectIn(Card(view), view);
        (bell.Left > title.Right, card.Left > bell.Right).Should().Be((true, true));
        card.Top.Should().BeLessThan(title.Bottom, "no desktop o cartão fica na linha do título");
        Header(view).IsVisualAncestorOf(Card(view)).Should().BeTrue("no desktop o cartão fica no cabeçalho");
        Header(view).GetVisualDescendants().OfType<Border>()
            .Single(b => b.Classes.Contains("today-header-sep")).IsEffectivelyVisible.Should().BeTrue();
        return true;
    }, TestContext.Current.CancellationToken);

    // O Hoje rola inteiro abaixo do título (decisão 14): no celular o cartão é o primeiro item da rolagem, não um
    // pedaço fixo do cabeçalho.
    [Fact]
    public Task Phone_card_scrolls_with_the_page() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(360, WithReminderToday("Beber água"));
        PageScroll(view).IsVisualAncestorOf(Card(view)).Should().BeTrue();
        Header(view).IsVisualAncestorOf(Card(view)).Should().BeFalse();
        return true;
    }, TestContext.Current.CancellationToken);

    // O cartão troca de pai com a forma (code-behind): celular → topo → celular, e a pausa continua a mudá-lo.
    [Fact]
    public Task Card_follows_the_shape_when_the_window_resizes() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(360, WithReminderToday("Beber água"));
        var root = view.FindControl<DockPanel>("PageRoot")!;
        ShouldBeBelowTheTitle();

        window.Width = 900;
        Settle(window);
        root.Classes.Should().Contain("top");
        ShouldBeBesideTheBell();
        await Toggle(window, page);
        page.IsPaused.Should().BeTrue();
        ShouldBeBesideTheBell();
        ShouldSay("Lembretes pausados", "Retomar");

        window.Width = 360;
        Settle(window);
        root.Classes.Should().Contain("phone");
        ShouldBeBelowTheTitle();
        ShouldSay("Lembretes pausados", "Retomar");
        await Toggle(window, page);
        page.IsPaused.Should().BeFalse();
        ShouldBeBelowTheTitle();
        ShouldSay("Beber água", null);
        return true;

        void ShouldBeBelowTheTitle()
        {
            var card = Card(view);
            card.IsEffectivelyVisible.Should().BeTrue();
            PageScroll(view).IsVisualAncestorOf(card).Should().BeTrue("no celular o cartão rola com a página");
            var rect = RectIn(card, view);
            var hero = RectIn(Hero(view), view);
            (rect.Left, rect.Right).Should().Be((hero.Left, hero.Right));
            rect.Top.Should().BeGreaterThan(RectIn(Title(view), view).Bottom);
            rect.Bottom.Should().BeLessThan(hero.Top);
        }

        void ShouldBeBesideTheBell()
        {
            var card = Card(view);
            card.IsEffectivelyVisible.Should().BeTrue();
            Header(view).IsVisualAncestorOf(card).Should().BeTrue("no desktop o cartão volta ao cabeçalho");
            var rect = RectIn(card, view);
            rect.Left.Should().BeGreaterThan(RectIn(Bell(view), view).Right);
            rect.Top.Should().BeLessThan(RectIn(Title(view), view).Bottom);
        }

        void ShouldSay(string text, string? button)
        {
            var card = Card(view);
            card.GetVisualDescendants().OfType<TextBlock>().Should().Contain(t => t.IsEffectivelyVisible && t.Text == text);
            var buttons = card.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string);
            if (button is null)
                buttons.Should().BeEmpty();
            else
                buttons.Should().Equal(button);
        }
    }, TestContext.Current.CancellationToken);

    // Uma meta com lembrete a cada 2 h de from (09:00 se não dito) às 18:00 (quarta, 12:00 no relógio falso): o próximo
    // é hoje.
    private static Func<TodayHarnessContext, Task> WithReminderToday(string title, TimeOnly? from = null) => async c =>
        await c.GoalService.CreateAsync(NewDraft(title) with { ActiveFrom = from ?? new TimeOnly(9, 0) },
            TestContext.Current.CancellationToken);

    private static Grid Header(TodayView view) =>
        view.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("today-header"));

    private static TextBlock Title(TodayView view) =>
        view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("page-title"));

    private static Button Bell(TodayView view) =>
        view.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("today-bell"));

    private static Viewbox BellGlyph(TodayView view) => Bell(view).GetVisualDescendants().OfType<Viewbox>().Single();

    private static ScrollViewer PageScroll(TodayView view) =>
        view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Classes.Contains("page"));

    private static Border Card(TodayView view) =>
        view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("next-notification"));

    private static Border Hero(TodayView view) =>
        view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("hero"));

    private static UniformGrid Tiles(TodayView view) =>
        view.GetVisualDescendants().OfType<UniformGrid>().Single(g => g.Classes.Contains("tiles"));

    private static Rect RectIn(Visual control, Visual relativeTo) =>
        new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(relativeTo)!.Value);

    // O ShellView põe .compact abaixo do breakpoint; o harness não tem o Shell, então a janela faz o papel dele.
    private static void MakeCompact(Window window)
    {
        window.Classes.Add("compact");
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

    // O toque no botão: o comando, e espera a pausa gravar e a página recarregar.
    private static async Task Tap(Window window, TodayPageViewModel page, Button button)
    {
        button.Command.Should().NotBeNull();
        button.Command!.CanExecute(button.CommandParameter).Should().BeTrue();
        button.Command.Execute(button.CommandParameter);
        await WaitForReload(window, page);
    }

    private static async Task Toggle(Window window, TodayPageViewModel page)
    {
        await page.TogglePauseCommand.ExecuteAsync(null);
        await WaitForReload(window, page);
    }

    private static async Task WaitForReload(Window window, TodayPageViewModel page)
    {
        if (page.TogglePauseCommand.ExecutionTask is { } toggle)
            await toggle;
        if (page.LoadCommand.ExecutionTask is { } load)
            await load;
        Settle(window);
    }

    private static GoalDraft NewDraft(string name) =>
        new(name, Recurrence.Daily, 3, "book", GoalColor.Purple, 120, new TimeOnly(9, 0), new TimeOnly(18, 0),
            WeekDays.Weekdays, null, null);

    // O ícone e o número (a grade stat-wide, já com a escala do Viewbox) cabem na área útil do bloco, sem corte, e
    // ficam centrados nela.
    private static void ContentShouldBeCentered(Border tile)
    {
        var grid = tile.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("stat-wide"));
        // Os filhos (colunas Auto) mostram a extensão real do conteúdo mesmo quando a grade é cortada.
        var rect = grid.GetVisualChildren().OfType<Control>()
            .Select(c => new Rect(c.Bounds.Size).TransformToAABB(c.TransformToVisual(tile)!.Value))
            .Aggregate((a, b) => a.Union(b));
        var left = tile.Padding.Left + tile.BorderThickness.Left;
        var right = tile.Bounds.Width - tile.Padding.Right - tile.BorderThickness.Right;
        rect.Left.Should().BeGreaterThanOrEqualTo(left - 0.5, "o conteúdo não pode ser cortado");
        rect.Right.Should().BeLessThanOrEqualTo(right + 0.5, "o conteúdo não pode ser cortado");
        (rect.Left - left).Should().BeApproximately(right - rect.Right, 1, "o conteúdo fica centrado no bloco");
    }
}
