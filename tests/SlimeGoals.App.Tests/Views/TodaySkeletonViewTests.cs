using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Account;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Sync;
using SlimeGoals.Sync;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// O esqueleto da primeira exibição do Hoje e a faixa de sincronização, na tela (spec Abertura e sincronização §4). A
/// lógica fica no <see cref="TodayPageViewModel"/>; aqui, o que aparece em cada forma.
/// </summary>
public sealed class TodaySkeletonViewTests
{
    // As lambdas devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action) e uma asserção que falha se perde.

    [Theory]
    [InlineData(360)]
    [InlineData(900)]
    [InlineData(1440)]
    public Task Skeleton_covers_the_page_until_ready(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        var (window, view, page) = await TodayViewHarness.Show(width, WithReminder, account);
        var skeleton = Skeleton(view);
        var grid = view.FindControl<Grid>("PageGrid")!;
        var card = view.FindControl<Border>("NotificationCard")!;

        (skeleton.IsEffectivelyVisible, grid.IsEffectivelyVisible).Should().Be((true, false));
        // O cartão da próxima notificação de verdade fica escondido enquanto o esqueleto está na tela.
        IsSeen(card).Should().BeFalse();

        account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        await SettleUntil(window, () => !page.IsSkeleton);

        (skeleton.IsEffectivelyVisible, grid.IsEffectivelyVisible).Should().Be((false, true));
        page.ShowNotificationCard.Should().BeTrue();
        IsSeen(card).Should().BeTrue();
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(900)]
    [InlineData(1440)]
    public Task Header_keeps_its_place_when_the_data_arrives(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        var (window, view, page) = await TodayViewHarness.Show(width, WithReminder, account);
        var title = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("page-title"));
        var card = view.FindControl<Border>("NotificationCard")!;
        var during = (RectIn(title, view), RectIn(PageScroll(view), view).Top);
        // Escondido sem sair do layout: nem à vista, nem ao alcance do toque e do teclado, nem lido.
        (card.IsEnabled, card.IsHitTestVisible).Should().Be((false, false));
        AutomationProperties.GetAccessibilityView(card).Should().Be(AccessibilityView.Raw);

        account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        await SettleUntil(window, () => !page.IsSkeleton);

        // O cabeçalho guardou a altura do cartão: título, data e o começo da página não pulam.
        (RectIn(title, view), RectIn(PageScroll(view), view).Top).Should().Be(during);
        (IsSeen(card), card.IsEnabled, card.IsHitTestVisible).Should().Be((true, true, true));
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360, 1)]
    [InlineData(900, 1)]
    [InlineData(1440, 2)]
    public Task Skeleton_follows_the_layout(double width, int columns) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        var (_, view, _) = await TodayViewHarness.Show(width, account: account);
        var layout = SkeletonLayout(view);

        layout.ColumnDefinitions.Count.Should().Be(columns);
        if (columns == 2)
        {
            layout.Children.OfType<Control>().Single(c => Grid.GetColumn(c) == 1).Bounds.Width.Should().Be(320);
            // A coluna da direita do esqueleto é a mesma do resumo de verdade: mesma largura e mesma borda esquerda.
            var pageGrid = view.FindControl<Grid>("PageGrid")!;
            pageGrid.ColumnDefinitions.Select(c => c.Width).Should().Equal(layout.ColumnDefinitions.Select(c => c.Width));
            layout.ColumnSpacing.Should().Be(pageGrid.ColumnSpacing);
        }
        // Os blocos ocupam a largura da página, como os de verdade (que, na forma do topo, passam dela em 1 px pelo
        // arredondamento das colunas 2*,3*).
        var blocks = Blocks(view);
        blocks.Should().NotBeEmpty();
        var content = RectIn((Visual)view.FindControl<ScrollViewer>("PageScroll")!.Content!, view);
        blocks.Min(b => RectIn(b, view).Left).Should().BeApproximately(content.Left, 1);
        blocks.Max(b => RectIn(b, view).Right).Should().BeApproximately(content.Right, 1);
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Phone_skeleton_draws_the_notification_card() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        var (_, phone, _) = await TodayViewHarness.Show(360, account: account);
        Blocks(phone).Should().Contain(b => b.Classes.Contains("sk-notification"));

        var (_, wide, _) = await TodayViewHarness.Show(1440, account: new FakeSyncAccount { Activity = SyncActivity.Running });
        // No desktop o cartão fica no cabeçalho, de verdade, e o esqueleto não tem bloco para ele.
        Blocks(wide).Should().NotContain(b => b.Classes.Contains("sk-notification"));
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Sync_band_shows_text_and_failed_state() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        TodayHarnessContext? context = null;
        var (window, view, page) = await TodayViewHarness.Show(360, c =>
        {
            context = c;
            return Task.CompletedTask;
        }, account);
        var band = Band(view);
        var text = BandText(view);
        AutomationProperties.GetLiveSetting(text).Should().Be(AutomationLiveSetting.Polite);
        IsOpen(view).Should().BeFalse();

        // Passado o limite da abertura com o ciclo rodando: os dados do aparelho e a faixa.
        context!.Time.Advance(TodaySyncTiming.OpeningLimit);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Syncing);
        IsOpen(view).Should().BeTrue();
        text.Text.Should().Be("Sincronizando…");
        band.Classes.Should().NotContain("failed");
        Spinner(view).IsEffectivelyVisible.Should().BeTrue();

        account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Failed);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Failed);
        IsOpen(view).Should().BeTrue();
        band.Classes.Should().Contain("failed");
        text.Text.Should().Be("Não deu para sincronizar agora");
        Spinner(view).IsEffectivelyVisible.Should().BeFalse();

        // O aviso some fechando a altura, sem voltar a dizer "Sincronizando…" enquanto fecha.
        context.Time.Advance(TodaySyncTiming.FailureNotice);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Hidden);
        IsOpen(view).Should().BeFalse();
        band.Classes.Should().Contain("failed");
        text.Text.Should().Be("Não deu para sincronizar agora");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1440)]
    public Task Sync_band_waits_for_the_skeleton_to_leave(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // O limite da abertura vence antes da primeira leitura: a faixa já é "Sincronizando…", mas o esqueleto fica.
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        TodayHarnessContext? context = null;
        var (window, view, page) = await TodayViewHarness.Show(width, c =>
        {
            context = c;
            return Task.CompletedTask;
        }, account, load: false);
        context!.Time.Advance(TodaySyncTiming.OpeningLimit);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Syncing);
        page.IsSkeleton.Should().BeTrue();
        IsOpen(view).Should().BeFalse();
        // No desktop a faixa fica no PageGrid, escondido: IsOpen é falso de qualquer jeito. A caixa em si é que não abre.
        IsShown(view).Should().BeFalse();

        // A faixa entra junto com os dados, quando o esqueleto sai.
        await page.LoadCommand.ExecuteAsync(null);
        await SettleUntil(window, () => !page.IsSkeleton);
        IsShown(view).Should().BeTrue();
        BandText(view).Text.Should().Be("Sincronizando…");
        if (width < 1000)
            IsOpen(view).Should().BeTrue();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Sync_band_closes_once_after_reopening() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        TodayHarnessContext? context = null;
        var (window, view, page) = await TodayViewHarness.Show(360, c =>
        {
            context = c;
            return Task.CompletedTask;
        }, account);
        var box = Band(view).FindAncestorOfType<CollapseDecorator>()!;
        context!.Time.Advance(TodaySyncTiming.OpeningLimit);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Syncing);

        // Fecha; antes de o fechamento acabar, a volta ao app com um ciclo longo a reabre, e ele termina logo.
        account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Hidden);
        var firstClose = DateTime.UtcNow;
        await Wait(window, TimeSpan.FromMilliseconds(150));
        page.AppReturned();
        account.RaiseActivity(SyncActivity.Running);
        Dispatcher.UIThread.RunJobs();
        context.Time.Advance(TodaySyncTiming.ReturnThreshold);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Syncing);
        account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Hidden);
        var secondClose = DateTime.UtcNow;

        // Passado o fim do primeiro fechamento, o segundo ainda corre: a faixa continua na árvore até ele acabar.
        await Wait(window, firstClose + TodayListMotion.Collapse + TimeSpan.FromMilliseconds(50) - DateTime.UtcNow);
        if (DateTime.UtcNow < secondClose + TodayListMotion.Collapse)
            box.IsVisible.Should().BeTrue();
        await Wait(window, secondClose + TodayListMotion.Collapse + TimeSpan.FromMilliseconds(150) - DateTime.UtcNow);
        box.IsVisible.Should().BeFalse();
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(900)]
    [InlineData(1440)]
    public Task Sync_band_sits_at_the_top_of_the_list(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        TodayHarnessContext? context = null;
        var (window, view, page) = await TodayViewHarness.Show(width, async c =>
        {
            context = c;
            await WithReminder(c);
        }, account);
        context!.Time.Advance(TodaySyncTiming.OpeningLimit);
        await SettleUntil(window, () => page.SyncBanner == TodaySyncBanner.Syncing);
        // A faixa abre a altura numa transição de relógio de verdade: mede depois de ela terminar.
        await SettleTransitions(window);
        var band = Band(view);
        var card = view.FindControl<Border>("NotificationCard")!;
        IsSeen(card).Should().BeTrue();

        if (width < 720)
        {
            // Celular: no alto da rolagem, acima do cartão da próxima notificação.
            RectIn(band, view).Bottom.Should().BeLessThanOrEqualTo(RectIn(card, view).Top);
            band.GetVisualAncestors().OfType<StackPanel>().Should().NotContain(s => s.Classes.Contains("today-main"));
        }
        else
        {
            // Desktop: no alto da coluna da lista, antes das outras faixas e do título.
            var main = band.GetVisualAncestors().OfType<StackPanel>().Should()
                .Contain(s => s.Classes.Contains("today-main")).Which;
            var title = main.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("today-list-header"));
            RectIn(band, view).Bottom.Should().BeLessThanOrEqualTo(RectIn(title, view).Top);
            RectIn(band, view).Top.Should().BeApproximately(RectIn(main, view).Top, 0.5);
        }
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Skeleton_is_named_for_screen_readers() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        var (_, view, _) = await TodayViewHarness.Show(360, account: account);
        AutomationProperties.GetName(Skeleton(view)).Should().Be("Carregando");
        Blocks(view).Should().AllSatisfy(b => AutomationProperties.GetAccessibilityView(b).Should().Be(AccessibilityView.Raw));
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360)]
    [InlineData(1440)]
    public Task Without_account_page_shows_at_full_opacity(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, page) = await TodayViewHarness.Show(width, WithReminder);
        var grid = view.FindControl<Grid>("PageGrid")!;

        page.IsSkeleton.Should().BeFalse();
        Skeleton(view).IsEffectivelyVisible.Should().BeFalse();
        (grid.IsEffectivelyVisible, grid.Opacity).Should().Be((true, 1d));
        // Nenhum esmaecimento: o esqueleto nunca chegou a ser desenhado.
        (grid.Transitions ?? []).Should().BeEmpty();
        IsSeen(view.FindControl<Border>("NotificationCard")!).Should().BeTrue();
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Page_fades_in_when_the_skeleton_was_drawn() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var account = new FakeSyncAccount { Activity = SyncActivity.Running };
        var (window, view, page) = await TodayViewHarness.Show(360, account: account);
        var grid = view.FindControl<Grid>("PageGrid")!;

        account.RaiseActivity(SyncActivity.Idle, SyncCycleResult.Done);
        await SettleUntil(window, () => !page.IsSkeleton);

        // A página entra pela opacidade, de 0 a 1, no tempo do esmaecimento.
        var fade = (grid.Transitions ?? []).OfType<DoubleTransition>().Should().ContainSingle().Subject;
        (fade.Property, fade.Duration).Should().Be((Visual.OpacityProperty, TodaySyncTiming.SkeletonFade));
        grid.GetBaseValue(Visual.OpacityProperty).GetValueOrDefault().Should().Be(1);
        return true;
    }, TestContext.Current.CancellationToken);

    /// <summary>À vista de fato: visível e sem opacidade zero (no desktop, o cartão guarda o lugar no esqueleto).</summary>
    private static bool IsSeen(Visual control) => control.IsEffectivelyVisible && control.Opacity > 0;

    private static ScrollViewer PageScroll(TodayView view) => view.FindControl<ScrollViewer>("PageScroll")!;

    /// <summary>Deixa o relógio de verdade andar <paramref name="time"/>, com a interface rodando.</summary>
    private static async Task Wait(Window window, TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static TodaySkeleton Skeleton(TodayView view) => view.GetVisualDescendants().OfType<TodaySkeleton>().Single();

    /// <summary>A grade da forma à vista no esqueleto (celular, topo ou lado).</summary>
    private static Grid SkeletonLayout(TodayView view) =>
        Skeleton(view).GetVisualDescendants().OfType<Grid>()
            .Single(g => g.IsEffectivelyVisible && g.Classes.Contains("sk-layout"));

    private static List<Border> Blocks(TodayView view) =>
        Skeleton(view).GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("sk") && b.IsEffectivelyVisible)
            .ToList();

    private static Border Band(TodayView view) =>
        view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("sync-band"));

    private static TextBlock BandText(TodayView view) =>
        Band(view).GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("sync-band-text"));

    private static Control Spinner(TodayView view) =>
        Band(view).GetVisualDescendants().OfType<Control>().Single(c => c.Classes.Contains("sync-spinner"));

    /// <summary>A caixa da faixa foi aberta (classe "shown"), esteja ou não à vista: no desktop o pai fica escondido.</summary>
    private static bool IsShown(TodayView view) =>
        Band(view).FindAncestorOfType<CollapseDecorator>()!.Classes.Contains("shown");

    /// <summary>
    /// A faixa está à vista e indo para aberta: a altura para onde ela vai (sem a transição em curso) é 1. Dentro de um
    /// pai escondido (o PageGrid do desktop no esqueleto), ela não está aberta para quem olha.
    /// </summary>
    private static bool IsOpen(TodayView view) =>
        Band(view).FindAncestorOfType<CollapseDecorator>() is { IsEffectivelyVisible: true } box
        && box.GetBaseValue(CollapseDecorator.OpennessProperty).GetValueOrDefault() == 1;

    private static async Task WithReminder(TodayHarnessContext c) =>
        await c.GoalService.CreateAsync(new GoalDraft("Ler", Recurrence.Daily, 3, "book", GoalColor.Purple, 120,
            new TimeOnly(9, 0), new TimeOnly(18, 0), WeekDays.Weekdays, null, null), TestContext.Current.CancellationToken);

    /// <summary>Deixa a releitura assíncrona e o layout andarem até <paramref name="done"/>.</summary>
    private static async Task SettleUntil(Window window, Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        done().Should().BeTrue();
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    /// <summary>Espera, no relógio de verdade, as transições de altura (<see cref="TodayListMotion.Collapse"/>) terminarem.</summary>
    private static async Task SettleTransitions(Window window)
    {
        var until = DateTime.UtcNow + TodayListMotion.Collapse + TimeSpan.FromMilliseconds(150);
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    private static Rect RectIn(Visual control, Visual relativeTo) =>
        new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(relativeTo)!.Value);
}
