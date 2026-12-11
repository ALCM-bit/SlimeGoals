using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.ViewModels;

namespace SlimeGoals.App.Views;

public partial class TodayView : UserControl
{
    public TodayView()
    {
        InitializeComponent();
        // Depois do AutoCompleteBox: o Enter que escolhe uma sugestão já pôs o texto no campo quando chega aqui.
        AddHandler(KeyDownEvent, OnTaskKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        // O ✎ e as sugestões ficam no TodayTimerTask, usado pelo cartão e pela linha; os eventos sobem até aqui.
        AddHandler(Button.ClickEvent, OnEditTaskClick);
        AddHandler(AutoCompleteBox.SelectionChangedEvent, OnTaskSelectionChanged);
        // A roda do mouse rola a linha de filtros de lado (o desktop não tem como arrastar com o dedo).
        TagStrip.PointerWheelChanged += OnTagStripWheel;
        TagStrip.ScrollChanged += (_, _) => UpdateTagStripHint();
        AddHandler(PointerPressedEvent, (_, _) => _pointerDown = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        // Depois do Click do botão solto (que roda na bolha, antes de chegar aqui).
        AddHandler(PointerReleasedEvent, OnPointerReleasedAfterClick, RoutingStrategies.Bubble, handledEventsToo: true);
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
        HeaderGrid.SizeChanged += (_, _) => FitNotificationCard();
        HeaderTools.SizeChanged += (_, _) => FitNotificationCard();
    }

    private TodayLayoutMode? _mode;

    /// <summary>
    /// Põe a forma do Hoje (<see cref="TodayLayout"/>) como classe do <c>PageRoot</c>, que os estilos da página usam, e
    /// ajusta as colunas e linhas das grades, que estilo nenhum troca. A janela decide o celular, como a classe <c>compact</c>.
    /// </summary>
    private void ApplyLayout(double width)
    {
        var mode = TodayLayout.For(TopLevel.GetTopLevel(this)?.ClientSize.Width ?? width, width);
        if (mode == _mode)
            return;
        _mode = mode;
        PageRoot.Classes.Set("phone", mode == TodayLayoutMode.Phone);
        PageRoot.Classes.Set("top", mode == TodayLayoutMode.Top);
        PageRoot.Classes.Set("side", mode == TodayLayoutMode.Side);
        PageGrid.ColumnDefinitions = new ColumnDefinitions(mode == TodayLayoutMode.Side ? "*,320" : "*");
        Summary.ColumnDefinitions = new ColumnDefinitions(mode == TodayLayoutMode.Top ? "2*,3*" : "*");
        // A linha de "Esta semana" só existe ao lado: vazia, ela ainda levaria o espaçamento entre linhas.
        Summary.RowDefinitions = new RowDefinitions(mode == TodayLayoutMode.Side ? "Auto,Auto,Auto" : "Auto,Auto");
        // O cartão da próxima notificação: no desktop, no grupo do sino, centrado com ele (decisão 18); no celular, no
        // começo da rolagem, na largura da página (decisão 25), porque o Hoje rola inteiro abaixo do título (decisão 14).
        // Um cartão só, que troca de pai.
        MoveTo(NotificationCard, mode == TodayLayoutMode.Phone ? NotificationSlot : HeaderTools);
        // A faixa de sincronização: no celular, no alto da rolagem, acima do cartão; no desktop, no alto da coluna da
        // lista (spec Abertura e sincronização §4). Também uma só, que troca de pai.
        MoveTo(SyncBandBox, mode == TodayLayoutMode.Phone ? SyncBandSlot : SyncBandMainSlot);
        FitNotificationCard();
    }

    /// <summary>
    /// O que o cabeçalho do desktop guarda para o título e a data, ao lado do sino e do cartão: "Hoje" e a data em até
    /// duas linhas ("Quarta-feira, 18 de" / "dezembro").
    /// </summary>
    private const double HeaderTitleMinWidth = 140;

    /// <summary>
    /// No desktop, o cartão da próxima notificação fica com a largura que pede (com o carrossel, a da posição mais
    /// larga, e a meta até o limite de hoje), mas nunca aperta o título e a data abaixo de
    /// <see cref="HeaderTitleMinWidth"/>: numa janela estreita (900 px com a barra lateral aberta), ele encolhe e a meta
    /// termina em reticências. A grade do cabeçalho mede a coluna Auto sem limite, então o limite vem daqui. No celular o
    /// cartão está na rolagem, na largura da página, e não tem limite.
    /// </summary>
    private void FitNotificationCard()
    {
        if (_mode is null or TodayLayoutMode.Phone || HeaderGrid.Bounds.Width <= 0)
        {
            NotificationCard.MaxWidth = double.PositiveInfinity;
            return;
        }
        var others = HeaderTools.Children.Where(c => c != NotificationCard && c.IsVisible)
            .Sum(c => c.Bounds.Width + c.Margin.Left + c.Margin.Right + HeaderTools.Spacing);
        NotificationCard.MaxWidth = Math.Max(0, HeaderGrid.Bounds.Width - HeaderGrid.ColumnSpacing - HeaderTitleMinWidth - others);
    }

    private static void MoveTo(Control control, Panel host)
    {
        if (control.Parent == host)
            return;
        (control.Parent as Panel)?.Children.Remove(control);
        host.Children.Add(control);
    }

    private void OnTagStripWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0 || sender is not ScrollViewer strip)
            return;
        var max = Math.Max(0, strip.Extent.Width - strip.Viewport.Width);
        if (max == 0)
            return; // nada rola: a roda segue para a página
        strip.Offset = strip.Offset.WithX(Math.Clamp(strip.Offset.X - e.Delta.Y * 48, 0, max));
        e.Handled = true;
    }

    private TodayTagFilterViewModel? _filter;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_filter is not null)
            _filter.RevealRequested -= OnRevealRequested;
        _filter = (DataContext as TodayPageViewModel)?.Filter;
        if (_filter is not null)
            _filter.RevealRequested += OnRevealRequested;
        if (IsLoaded)
            Watch(DataContext as TodayPageViewModel);
    }

    // A página acompanhada enquanto a View está carregada: o view model vive mais que ela (a View nasce de novo a cada
    // troca de aba), e a assinatura sai no Unloaded.
    private TodayPageViewModel? _page;
    // O esqueleto chegou à tela: a troca pelos dados esmaece. Sem ele, a página entra direto, com opacidade 1.
    private bool _skeletonDrawn;

    /// <summary>
    /// A primeira exibição de verdade (spec Abertura e sincronização §4): o Hoje começa a esperar o ciclo da abertura
    /// daqui. O esqueleto só entra depois do <see cref="TodayPageViewModel.Shown"/>: sem conta, ou com a conta parada,
    /// ele sai no ato e nunca é desenhado.
    /// </summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Watch(DataContext as TodayPageViewModel);
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        Watch(null);
        base.OnUnloaded(e);
    }

    private void Watch(TodayPageViewModel? page)
    {
        if (_page is not null)
            _page.PropertyChanged -= OnPagePropertyChanged;
        _page = page;
        if (page is null)
            return;
        page.PropertyChanged += OnPagePropertyChanged;
        page.Shown();
        _skeletonDrawn = Skeleton.IsVisible = page.IsSkeleton;
        ApplySyncBand();
    }

    private void OnPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TodayPageViewModel.IsSkeleton) && _page is { IsSkeleton: false })
        {
            LeaveSkeleton();
            ApplySyncBand();
        }
        else if (e.PropertyName == nameof(TodayPageViewModel.SyncBanner))
            ApplySyncBand();
    }

    /// <summary>
    /// Toque no cartão (celular) ou na linha (desktop): abre os detalhes da meta, menos nos botões, nos campos e nos
    /// painéis do cartão (<see cref="TodayCardTap"/>; spec Descricao_e_etapas_v1 §4.6).
    /// </summary>
    private void OnCardTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Border { DataContext: TodayGoalViewModel item } card || e.Source is not Visual source
            || DataContext is not TodayPageViewModel page || !TodayCardTap.OpensDetails(source, card))
            return;
        page.OpenDetailsCommand.Execute(item);
        e.Handled = true;
    }

    /// <summary>
    /// ← e → com o foco no cartão da próxima notificação (ou numa das setas dele) passam pelas posições, como as setas
    /// (spec Carrossel_de_notificacoes_v1 §4). Nas pontas a tecla não faz nada, mas fica com o cartão: não leva o foco
    /// para outro controle.
    /// </summary>
    private void OnNotificationCardKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || e.KeyModifiers != KeyModifiers.None
            || DataContext is not TodayPageViewModel { HasManyNotifications: true } page)
            return;
        var command = e.Key == Key.Left ? page.ShowPreviousNotificationCommand : page.ShowNextNotificationCommand;
        if (command.CanExecute(null))
            command.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// Enter ou espaço na seta que leva à ponta desliga a seta com o foco nela, e o foco sairia do cartão: ele volta para
    /// o cartão, do mesmo jeito que chegou à seta (pelo teclado, com o anel à vista; pelo toque, sem). O Click vem antes
    /// do comando, então a conferência espera ele rodar.
    /// </summary>
    private void OnNotificationArrowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { IsFocused: true } arrow)
            return;
        var method = arrow.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Pointer;
        Dispatcher.UIThread.Post(() =>
        {
            if (!arrow.IsEffectivelyEnabled)
                NotificationCard.Focus(method);
        });
    }

    // O deslize em andamento: o reconhecedor manda um evento a cada movimento do dedo, e o cartão passa uma posição só.
    private int? _notificationSwipe;

    /// <summary>
    /// Arrastar o dedo no cartão para a esquerda mostra a seguinte; para a direita, a anterior (spec §4). O reconhecedor
    /// só começa depois de 40 px na horizontal e não liga para o mouse: o toque curto e o clique nas setas ficam como estão.
    /// </summary>
    private void OnNotificationCardSwipe(object? sender, SwipeGestureEventArgs e)
    {
        if (e.Id == _notificationSwipe || e.SwipeDirection is not (SwipeDirection.Left or SwipeDirection.Right)
            || DataContext is not TodayPageViewModel { HasManyNotifications: true } page)
            return;
        _notificationSwipe = e.Id;
        var command = e.SwipeDirection == SwipeDirection.Left ? page.ShowNextNotificationCommand : page.ShowPreviousNotificationCommand;
        if (command.CanExecute(null))
            command.Execute(null);
        e.Handled = true;
    }

    /// <summary>Tira o esqueleto; se ele estava na tela, a página entra esmaecendo (<see cref="TodaySyncTiming.SkeletonFade"/>).</summary>
    private void LeaveSkeleton()
    {
        Skeleton.IsVisible = false;
        if (!_skeletonDrawn)
            return;
        _skeletonDrawn = false;
        PageGrid.Opacity = 0;
        PageGrid.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = TodaySyncTiming.SkeletonFade, Easing = new CubicEaseOut() },
        ];
        PageGrid.Opacity = 1;
    }

    // Tira a faixa fechada da árvore quando o fechamento acaba; um só, recomeçado a cada fechamento.
    private DispatcherTimer? _syncBandClosed;

    /// <summary>
    /// Abre a faixa com o texto e a cor da página, ou a fecha. Com o esqueleto na tela ela espera: entra junto com os
    /// dados, em todas as formas (no desktop ela fica no PageGrid, escondido). Fechando, ela guarda o texto e a cor que
    /// tinha: o view model volta a "Sincronizando…" ao esconder, e o aviso de falha mudaria no meio do fechamento. Fechada
    /// de todo, sai da árvore de acessibilidade (o texto recortado ainda seria lido).
    /// </summary>
    private void ApplySyncBand()
    {
        if (_page is null)
            return;
        if (_page is { HasSyncBanner: true, IsSkeleton: false })
        {
            _syncBandClosed?.Stop();
            SyncBandText.Text = _page.SyncBannerText;
            SyncBand.Classes.Set("failed", _page.IsSyncFailed);
            SyncBandBox.IsVisible = true;
            SyncBandBox.Classes.Set("shown", true);
            return;
        }
        if (!SyncBandBox.Classes.Contains("shown"))
            return;
        SyncBandBox.Classes.Set("shown", false);
        if (_syncBandClosed is null)
        {
            _syncBandClosed = new DispatcherTimer { Interval = TodayListMotion.Collapse };
            _syncBandClosed.Tick += (_, _) =>
            {
                _syncBandClosed.Stop();
                SyncBandBox.IsVisible = false;
            };
        }
        _syncBandClosed.Stop();
        _syncBandClosed.Start();
    }

    /// <summary>
    /// Deixa um dos chips pedidos à vista; se algum já está, a linha não se mexe. Espera o layout: os chips novos de uma
    /// recarga, ou o "Limpar" que acabou de aparecer, ainda não têm lugar quando o pedido chega.
    /// </summary>
    private void OnRevealRequested(object? sender, IReadOnlyList<TagChipViewModel> targets) => Dispatcher.UIThread.Post(() =>
    {
        var offset = TagStrip.Offset.X;
        var shown = TagChips.GetVisualDescendants().OfType<TagChip>().ToList();
        var bounds = new List<(double Left, double Right)>();
        foreach (var target in targets)
        {
            var chip = shown.FirstOrDefault(c => c.DataContext == target);
            if (chip?.TranslatePoint(default, TagStrip) is { } at)
                bounds.Add((at.X + offset, at.X + offset + chip.Bounds.Width));
        }
        var revealed = TagStripScroll.RevealAnyOffset(offset, TagStrip.Viewport.Width, bounds);
        if (revealed != offset)
            TagStrip.Offset = TagStrip.Offset.WithX(revealed);
    }, DispatcherPriority.Loaded);

    private void UpdateTagStripHint()
    {
        var more = TagStripScroll.CanScrollRight(TagStrip.Offset.X, TagStrip.Extent.Width, TagStrip.Viewport.Width);
        TagStripFade.IsVisible = TagStripMore.IsVisible = more;
    }

    private void OnTagStripMore(object? sender, RoutedEventArgs e) =>
        TagStrip.Offset = TagStrip.Offset.WithX(TagStripScroll.NextOffset(TagStrip.Offset.X, TagStrip.Extent.Width, TagStrip.Viewport.Width));

    private bool _pointerDown;
    private readonly List<Action> _afterRelease = [];

    /// <summary>
    /// Roda <paramref name="action"/> agora ou, com o dedo (ou o botão do mouse) ainda pressionado, só depois de soltar.
    /// Recarregar os cartões ou devolver o destaque no meio do toque tira o botão de baixo do dedo, e o toque se perde.
    /// </summary>
    private void AfterRelease(Action action)
    {
        if (_pointerDown)
            _afterRelease.Add(action);
        else
            action();
    }

    private void OnPointerReleasedAfterClick(object? sender, PointerReleasedEventArgs e)
    {
        _pointerDown = false;
        if (_afterRelease.Count == 0)
            return;
        var pending = _afterRelease.ToArray();
        _afterRelease.Clear();
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var action in pending)
                action();
        }, DispatcherPriority.Background);
    }

    private KeyboardWatch? _keyboard;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is { } topLevel && KeyboardWatch.Attach(topLevel) is { } keyboard)
        {
            _keyboard = keyboard;
            keyboard.Changed += OnKeyboardChanged;
            // A página nasce de novo a cada troca de aba: com o teclado já aberto, começa no modo dele.
            keyboard.Refresh();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _keyboard?.Dispose();
        _keyboard = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>
    /// Teclado do celular aberto: esconde o destaque e os blocos (classe <c>keyboard</c>) e rola até o campo em edição,
    /// que de outro modo ficaria atrás do teclado. Eles voltam também quando o teclado some sem animar, na volta do
    /// segundo plano (<see cref="KeyboardWatch"/>).
    /// </summary>
    private void OnKeyboardChanged(object? sender, EventArgs e)
    {
        if (sender is not KeyboardWatch keyboard)
            return;
        if (!keyboard.IsOpen)
        {
            // O teclado fecha no toque que tira o foco do campo (■, ⇄): o destaque só volta depois de soltar.
            AfterRelease(() => PageRoot.Classes.Set("keyboard", _keyboard?.IsOpen == true));
            return;
        }
        PageRoot.Classes.Set("keyboard", true);
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused)
            Dispatcher.UIThread.Post(() => focused.BringIntoView(), DispatcherPriority.Loaded);
    }

    /// <summary>O cartão e a página do campo da tarefa em que o evento nasceu, ou nada se veio de outro controle.</summary>
    private (TodayPageViewModel Page, TodayGoalViewModel Item)? TaskField(object? source) =>
        (source as Visual)?.FindAncestorOfType<AutoCompleteBox>(includeSelf: true) is { } box
        && box.Classes.Contains("timer-task") && box.DataContext is TodayGoalViewModel item
        && DataContext is TodayPageViewModel page
            ? (page, item)
            : null;

    /// <summary>
    /// Enter grava o nome (no modo de troca, confirma a troca); Esc desiste da troca ou da edição. Sair do campo não grava:
    /// o texto fica como rascunho, com o ✓ à vista (spec §7.1), e ■ e ⇄ usam o que foi digitado.
    /// </summary>
    private void OnTaskKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) || TaskField(e.Source) is not var (page, item))
            return;
        if (e.Key == Key.Escape)
        {
            if (item.IsSwitchingTask)
                page.CancelSwitchTaskCommand.Execute(item);
            else if (item.IsEditingTask)
                page.CancelEditTaskCommand.Execute(item);
            else
                return;
            e.Handled = true;
            return;
        }
        e.Handled = true;
        if (item.IsSwitchingTask)
            page.ConfirmSwitchTaskCommand.Execute(item);
        else
            page.SaveTaskCommand.Execute(item);
    }

    /// <summary>
    /// ✎ põe o foco no campo que aparece no lugar do nome. O Click roda antes do comando, então o foco espera o campo
    /// ficar visível; com o dedo ainda na tela, espera também soltar, porque o teclado que abre muda a página de lugar.
    /// </summary>
    private void OnEditTaskClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button button || !button.Classes.Contains("edit-task")
            || button.FindAncestorOfType<TodayTimerTask>() is not { } area)
            return;
        AfterRelease(() => Dispatcher.UIThread.Post(() =>
            area.GetVisualDescendants().OfType<AutoCompleteBox>().FirstOrDefault(b => b.Classes.Contains("timer-task"))?.Focus(),
            DispatcherPriority.Background));
    }

    /// <summary>
    /// Escolher uma sugestão na lista grava na hora, como o Enter. A escolha fecha a lista antes de mudar a seleção; com
    /// a lista aberta, a seleção mudou porque o texto digitado passou por uma sugestão ("Ler" a caminho de "Ler
    /// capítulo 2"), e gravar ali tiraria o foco no meio da digitação.
    /// </summary>
    private void OnTaskSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.Source is AutoCompleteBox { IsDropDownOpen: false } box && TaskField(box) is var (page, item))
            page.SaveTaskCommand.Execute(item);
    }
}
