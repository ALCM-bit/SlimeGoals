using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// O carrossel do cartão da próxima notificação (specs/Carrossel_de_notificacoes_v1.md §4): as setas nas bordas, o
/// "2 de 3" na linha do rótulo, as teclas ← e →, o deslizar do dedo e, no desktop, a largura fixa entre as posições.
/// Árvore de verdade, numa janela headless (<see cref="TodayViewHarness"/>), com cliques, teclas e toques de verdade.
/// </summary>
public sealed class TodayNotificationCarouselTests
{
    // As lambdas dos testes devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira
    // async void e uma asserção que falha nunca chega ao xUnit (o teste passa sempre).

    private const string Previous = "Ver notificação anterior";
    private const string Next = "Ver notificação seguinte";

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(900)]
    [InlineData(1100)]
    public Task Arrows_show_and_disable_at_the_ends(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, WithThreeReminders);
        page.NotificationPositionText.Should().Be("1 de 3", "o arranjo precisa de três metas com lembrete");
        var card = Card(view);
        var previous = Arrow(card, Previous);
        var next = Arrow(card, Next);
        (previous.IsEffectivelyVisible, next.IsEffectivelyVisible).Should().Be((true, true));
        (previous.IsEffectivelyEnabled, next.IsEffectivelyEnabled).Should().Be((false, true));
        ToolTip.GetTip(previous).Should().Be(Previous);
        ToolTip.GetTip(next).Should().Be(Next);
        CounterShouldSay(card, "1 de 3");

        // As setas nas bordas do cartão, com a mesma folga dos dois lados e na mesma altura; o alvo de toque de 44 px
        // dos outros botões ghost icon.
        var cardRect = RectIn(card, view);
        var previousRect = RectIn(previous, view);
        var nextRect = RectIn(next, view);
        (previousRect.Width, previousRect.Height, nextRect.Width, nextRect.Height).Should().Be((44, 44, 44, 44));
        (previousRect.Left - cardRect.Left).Should().BeApproximately(cardRect.Right - nextRect.Right, 0.5, "setas simétricas");
        previousRect.Left.Should().BeGreaterThan(cardRect.Left);
        nextRect.Right.Should().BeLessThan(cardRect.Right);
        nextRect.Center.Y.Should().BeApproximately(previousRect.Center.Y, 0.5);
        // O esboço da spec: em cima o sino sobre a ‹ e o "1 de 3" sobre a ›; embaixo as setas, com a mesma folga do
        // cartão em cima e embaixo.
        var bell = RectIn(card.GetVisualDescendants().OfType<Viewbox>().Single(v => v.IsEffectivelyVisible), view);
        var counter = RectIn(card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "1 de 3" && Shown(t, card)), view);
        bell.Center.X.Should().BeApproximately(previousRect.Center.X, 0.5, "o sino sobre a ‹");
        counter.Center.X.Should().BeApproximately(nextRect.Center.X, 0.5, "o \"1 de 3\" sobre a ›");
        previousRect.Top.Should().BeGreaterThan(Math.Max(bell.Bottom, counter.Bottom));
        (bell.Top - cardRect.Top).Should().BeApproximately(cardRect.Bottom - previousRect.Bottom, 0.5);
        NothingIsCut(card);

        Click(window, next);
        page.NotificationPositionText.Should().Be("2 de 3");
        CounterShouldSay(card, "2 de 3");
        (previous.IsEffectivelyEnabled, next.IsEffectivelyEnabled).Should().Be((true, true));

        Click(window, next);
        CounterShouldSay(card, "3 de 3");
        (previous.IsEffectivelyEnabled, next.IsEffectivelyEnabled).Should().Be((true, false));
        NothingIsCut(card);

        Click(window, previous);
        CounterShouldSay(card, "2 de 3");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Single_goal_shows_no_arrows_or_position(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, page) = await TodayViewHarness.Show(width, async c =>
            await c.GoalService.CreateAsync(NewDraft("Beber água", new TimeOnly(9, 0)), TestContext.Current.CancellationToken));
        page.HasNextNotification.Should().BeTrue();
        var card = Card(view);
        card.IsEffectivelyVisible.Should().BeTrue();
        card.Focusable.Should().BeFalse("sem posições para passar, o Tab não para no cartão");
        card.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Should().BeEmpty();
        VisibleTexts(card).Should().NotContain(t => t.EndsWith(" de 1", StringComparison.Ordinal));
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Arrow_keys_move_when_the_card_has_focus(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, WithThreeReminders);
        var card = Card(view);
        var content = (Control)card.Child!;
        var before = RectIn(content, view);
        card.Focusable.Should().BeTrue();
        card.Focus(NavigationMethod.Tab).Should().BeTrue();
        Settle(window);
        card.Classes.Should().Contain(":focus-visible");
        RectIn(content, view).Should().Be(before, "o anel de foco não mexe no conteúdo do cartão");

        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        Settle(window);
        page.NotificationPositionText.Should().Be("2 de 3");
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Settle(window);
        page.NotificationPositionText.Should().Be("1 de 3");
        // Na primeira posição, ← não dá a volta.
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Settle(window);
        page.NotificationPositionText.Should().Be("1 de 3");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Swipe_left_shows_the_next(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, WithThreeReminders);
        var card = Card(view);

        Swipe(window, card, -120);
        page.NotificationPositionText.Should().Be("2 de 3", "arrastar para a esquerda avança");
        Swipe(window, card, -120);
        page.NotificationPositionText.Should().Be("3 de 3");
        Swipe(window, card, 120);
        page.NotificationPositionText.Should().Be("2 de 3", "arrastar para a direita volta");
        // O toque curto não faz nada novo.
        Swipe(window, card, -10);
        page.NotificationPositionText.Should().Be("2 de 3");
        return true;
    }, TestContext.Current.CancellationToken);

    // No desktop largo (1100, o resumo ao lado) e no estreito (900, o resumo em cima e o cartão com o limite de largura).
    [Theory]
    [InlineData(900)]
    [InlineData(1100)]
    public Task Card_width_does_not_change_between_positions(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, WithThreeReminders);
        var card = Card(view);
        var widths = new List<double>();
        var nextLefts = new List<double>();
        for (var position = 1; position <= 3; position++)
        {
            page.NotificationPositionText.Should().Be($"{position} de 3");
            widths.Add(RectIn(card, view).Width);
            nextLefts.Add(RectIn(Arrow(card, Next), view).Left);
            NothingIsCut(card);
            page.ShowNextNotificationCommand.Execute(null);
            Settle(window);
        }
        widths.Distinct().Should().ContainSingle("o cartão tem a largura do item mais largo: {0}", string.Join(", ", widths));
        nextLefts.Distinct().Should().ContainSingle("a › não muda de lugar");
        return true;
    }, TestContext.Current.CancellationToken);

    // A janela mínima do desktop (900 px) com a barra lateral aberta: o cartão do item mais largo, ao lado do sino, não
    // aperta o título e a data, e tudo cabe no cabeçalho.
    [Fact]
    public Task Narrow_desktop_header_keeps_the_title_and_the_date() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, _, _) = await TodayViewHarness.Show(900, WithThreeReminders, inShell: true);
        var view = window.GetVisualDescendants().OfType<TodayView>().Single();
        view.FindControl<DockPanel>("PageRoot")!.Classes.Should().Contain("top");
        var card = Card(view);
        var header = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("today-header"));
        RectIn(card, view).Right.Should().BeLessThanOrEqualTo(RectIn(header, view).Right + 0.5, "o cartão cabe no cabeçalho");
        var title = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("page-title"));
        title.TextLayout.TextLines.Should().ContainSingle().Which.HasCollapsed.Should().BeFalse("\"Hoje\" inteiro");
        var date = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("today-date"));
        date.TextLayout.TextLines.Count.Should().BeLessThanOrEqualTo(2, "a data quebra em duas linhas, não letra por letra");
        NothingIsCut(card);
        return true;
    }, TestContext.Current.CancellationToken);

    // A janela padrão do desktop (1100 px com a barra lateral aberta: o Hoje na forma do topo) mostra a meta longa com o
    // limite de hoje (200 px), sem a pílula nem o cabeçalho passarem por cima de nada.
    [Fact]
    public Task Default_desktop_window_keeps_the_title_at_todays_limit() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, _, page) = await TodayViewHarness.Show(1100, WithThreeReminders, inShell: true);
        var view = window.GetVisualDescendants().OfType<TodayView>().Single();
        view.FindControl<DockPanel>("PageRoot")!.Classes.Should().Contain("top");
        page.ShowNextNotificationCommand.Execute(null);
        page.ShowNextNotificationCommand.Execute(null);
        Settle(window);
        page.NextNotificationTitle.Should().StartWith("Aula de inglês");

        var card = Card(view);
        var title = card.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Classes.Contains("next-notification-title") && t.IsEffectivelyVisible && Shown(t, card));
        // O título como seria hoje: só o MaxWidth de 200 do desktop o corta (com as reticências, um pouco antes).
        var alone = new TextBlock
        {
            Text = title.Text, FontSize = title.FontSize, FontWeight = title.FontWeight, FontFamily = title.FontFamily,
            TextTrimming = title.TextTrimming, MaxWidth = 200,
        };
        alone.Measure(Size.Infinity);
        alone.DesiredSize.Width.Should().BeGreaterThan(190);
        title.Bounds.Width.Should().BeApproximately(alone.DesiredSize.Width, 0.5, "a meta com o limite de hoje");
        var pill = card.GetVisualDescendants().OfType<Border>()
            .Single(b => b.Classes.Contains("next-notification-pill") && b.IsEffectivelyVisible && Shown(b, card));
        RectIn(title, view).Right.Should().BeLessThanOrEqualTo(RectIn(pill, view).Left, "a pílula não cobre a meta");
        var header = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("today-header"));
        RectIn(card, view).Right.Should().BeLessThanOrEqualTo(RectIn(header, view).Right + 0.5);
        var date = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("today-date"));
        RectIn(date, view).Right.Should().BeLessThanOrEqualTo(RectIn(Bell(view), view).Left, "a data não passa sob o sino");
        NothingIsCut(card);
        return true;
    }, TestContext.Current.CancellationToken);

    // Desligada, a seta guarda a caixa da outra, só mais apagada: as duas pontas do cartão ficam iguais.
    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Disabled_arrow_keeps_the_box_of_the_other(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(width, WithThreeReminders);
        var card = Card(view);
        var previous = Arrow(card, Previous);
        var next = Arrow(card, Next);
        previous.IsEffectivelyEnabled.Should().BeFalse();
        var box = Presenter(previous).Background.Should().BeAssignableTo<ISolidColorBrush>().Subject;
        var other = Presenter(next).Background.Should().BeAssignableTo<ISolidColorBrush>().Subject;
        box.Color.Should().Be(other.Color, "a mesma caixa nas duas setas");
        box.Color.A.Should().BeGreaterThan(0);
        previous.Opacity.Should().BeInRange(0.1, 0.9, "desligada, mais apagada");
        next.Opacity.Should().Be(1);
        return true;
    }, TestContext.Current.CancellationToken);

    // Enter na › com o foco nela: na última posição a seta desliga, e o foco fica no cartão, à vista.
    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Focus_stays_on_the_card_when_the_focused_arrow_disables(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, WithThreeReminders);
        var card = Card(view);
        var next = Arrow(card, Next);
        next.Focus(NavigationMethod.Tab).Should().BeTrue();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle(window);
        page.NotificationPositionText.Should().Be("2 de 3");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(next, "a seta ainda ligada fica com o foco");

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle(window);
        page.NotificationPositionText.Should().Be("3 de 3");
        next.IsEffectivelyEnabled.Should().BeFalse();
        window.FocusManager.GetFocusedElement().Should().BeSameAs(card, "o foco não sai do cartão");
        card.Classes.Should().Contain(":focus-visible");

        // E ← continua a voltar, com o foco no cartão.
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Settle(window);
        page.NotificationPositionText.Should().Be("2 de 3");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Paused_card_has_no_arrows(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, WithThreeReminders);
        page.ShowNextNotificationCommand.Execute(null);
        Settle(window);
        await page.TogglePauseCommand.ExecuteAsync(null);
        if (page.LoadCommand.ExecutionTask is { } load)
            await load;
        Settle(window);
        page.IsPaused.Should().BeTrue();

        var card = Card(view);
        VisibleTexts(card).Should().Contain("Lembretes pausados");
        card.Focusable.Should().BeFalse();
        card.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string)
            .Should().Equal("Retomar");
        VisibleTexts(card).Should().NotContain(t => t.EndsWith(" de 3", StringComparison.Ordinal));
        return true;
    }, TestContext.Current.CancellationToken);

    // Três metas com lembrete hoje (quarta, 12:00 no relógio falso), de títulos bem diferentes: a curta às 13:00, a
    // média às 13:15 e a longa às 13:30; o "em X" também muda de largura ("em 1 h", "em 1 h 15 min", "em 1 h 30 min").
    private static async Task WithThreeReminders(TodayHarnessContext c)
    {
        var ct = TestContext.Current.CancellationToken;
        await c.GoalService.CreateAsync(NewDraft("Ler", new TimeOnly(9, 0)), ct);
        await c.GoalService.CreateAsync(NewDraft("Beber água", new TimeOnly(9, 15)), ct);
        await c.GoalService.CreateAsync(NewDraft("Aula de inglês com a professora particular às terças", new TimeOnly(9, 30)), ct);
    }

    private static Border Card(TodayView view) =>
        view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("next-notification"));

    private static ContentPresenter Presenter(Button button) =>
        button.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");

    private static Button Bell(TodayView view) =>
        view.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("today-bell"));

    private static Button Arrow(Border card, string name) =>
        card.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);

    // Os textos à vista no cartão; a camada que só dá a largura (Opacity 0) não conta.
    private static List<string> VisibleTexts(Border card) =>
        [.. card.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && Shown(t, card)).Select(t => t.Text ?? "")];

    private static bool Shown(Visual visual, Visual card)
    {
        for (var v = visual; v is not null && v != card; v = v.GetVisualParent())
            if (v.Opacity == 0)
                return false;
        return true;
    }

    private static void CounterShouldSay(Border card, string text)
    {
        var counter = card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == text && t.IsEffectivelyVisible && Shown(t, card));
        var label = card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Próxima notificação");
        // Na linha do rótulo, à direita dele, com a mesma fonte.
        var counterRect = TextRectIn(counter, card);
        var labelRect = TextRectIn(label, card);
        counterRect.Center.Y.Should().BeApproximately(labelRect.Center.Y, 0.5);
        counterRect.Left.Should().BeGreaterThanOrEqualTo(labelRect.Right);
        (counter.FontSize, counter.FontWeight).Should().Be((label.FontSize, label.FontWeight));
    }

    // Nenhum texto à vista é cortado (cabe ou termina em reticências) e nada passa das bordas do cartão.
    private static void NothingIsCut(Border card)
    {
        var inner = new Rect(card.Bounds.Size).Deflate(card.BorderThickness).Deflate(card.Padding);
        foreach (var text in card.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && Shown(t, card)))
        {
            text.TextLayout.Width.Should().BeLessThanOrEqualTo(text.Bounds.Width + 0.5, $"\"{text.Text}\" não pode ser cortado");
            var rect = RectIn(text, card);
            rect.Left.Should().BeGreaterThanOrEqualTo(inner.Left - 0.5, $"\"{text.Text}\" dentro do cartão");
            rect.Right.Should().BeLessThanOrEqualTo(inner.Right + 0.5, $"\"{text.Text}\" dentro do cartão");
        }
        var label = card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Próxima notificação");
        label.TextLayout.TextLines.Should().ContainSingle().Which.HasCollapsed.Should().BeFalse("o rótulo cabe inteiro");
    }

    // Um arrasto de dedo de verdade, do centro do cartão, em passos de 10 px na horizontal.
    private static void Swipe(Window window, Border card, double dx)
    {
        var start = RectIn(card, window).Center;
        var touch = window.TouchBegin(start, RawInputModifiers.None);
        var steps = (int)Math.Abs(dx / 10);
        for (var i = 1; i <= steps; i++)
            window.TouchMove(touch, start + new Point(Math.Sign(dx) * 10 * i, 0), RawInputModifiers.None);
        window.TouchEnd(touch, start + new Point(dx, 0), RawInputModifiers.None);
        Settle(window);
    }

    // Um clique de verdade no centro do controle.
    private static void Click(Window window, Control target)
    {
        var center = RectIn(target, window).Center;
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

    // Onde o texto está de verdade: esticado numa linha mais alta, o TextBlock ocupa a altura toda e escreve no alto.
    private static Rect TextRectIn(TextBlock text, Visual relativeTo)
    {
        var rect = RectIn(text, relativeTo);
        var height = text.TextLayout.Height;
        return text.VerticalAlignment == VerticalAlignment.Center
            ? new Rect(rect.X, rect.Center.Y - height / 2, rect.Width, height)
            : rect.WithHeight(height);
    }

    private static Rect RectIn(Visual control, Visual relativeTo) =>
        new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(relativeTo)!.Value);

    private static GoalDraft NewDraft(string name, TimeOnly from) =>
        new(name, Recurrence.Daily, 3, "book", GoalColor.Purple, 120, from, new TimeOnly(18, 0), WeekDays.Weekdays, null, null);
}
