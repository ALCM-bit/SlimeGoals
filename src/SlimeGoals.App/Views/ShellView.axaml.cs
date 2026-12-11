using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia;
using Avalonia.Threading;
using SlimeGoals.App.ViewModels;

namespace SlimeGoals.App.Views;

public partial class ShellView : UserControl
{
    /// <summary>Abaixo desta largura o shell usa o layout estreito (classe <c>compact</c>, estilos em Controls.axaml).</summary>
    public const double CompactBreakpoint = 720;

    private readonly bool _hasSystemBack;

    public ShellView() : this(Application.Current?.ApplicationLifetime is IActivityApplicationLifetime) { }

    /// <param name="hasSystemBack">O sistema tem o botão ou gesto Voltar (Android), que chega como pedido de voltar.</param>
    public ShellView(bool hasSystemBack)
    {
        _hasSystemBack = hasSystemBack;
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            Classes.Set("compact", e.NewSize.Width < CompactBreakpoint);
            FitDetails(e.NewSize.Height);
        };
        // Android: a página volta inteira depois de mudar com o app em segundo plano.
        LayoutUpdated += (_, _) => _layoutRepair.OnLayoutUpdated(this);
    }

    private readonly StaleLayoutRepair _layoutRepair = new();

    private TopLevel? _topLevel;
    private bool _backSubscribed;
    private KeyboardWatch? _keyboard;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        // Esc fecha os detalhes da meta com o foco onde estiver, até sem foco nenhum (aí a tecla vai à janela).
        _topLevel?.AddHandler(KeyDownEvent, OnTopLevelKeyDown);
        // Voltar ao app no desktop: a janela ganha o foco. No Android, quem avisa é a MainActivity, que sabe se a volta
        // foi da pessoa ou da tela acendendo.
        if (_topLevel is Window window)
            window.Activated += OnAppResumed;
        // Só no Android: no desktop Alt+Left / botão Voltar do mouse descartariam o formulário em edição.
        if (_topLevel is not null && _hasSystemBack)
        {
            _topLevel.BackRequested += OnBackRequested;
            _backSubscribed = true;
            _keyboard = KeyboardWatch.Attach(_topLevel);
            if (_keyboard is not null)
            {
                _keyboard.Changed += OnKeyboardChanged;
                _keyboard.Refresh();
            }
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is Window window)
            window.Activated -= OnAppResumed;
        _topLevel?.RemoveHandler(KeyDownEvent, OnTopLevelKeyDown);
        if (_topLevel is not null && _backSubscribed)
            _topLevel.BackRequested -= OnBackRequested;
        _backSubscribed = false;
        _keyboard?.Dispose();
        _keyboard = null;
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>
    /// Teclado virtual (Android): o teclado cobre a janela sem redimensioná-la, então o ScrollViewer ainda "enxerga"
    /// a área sob ele. Reserva embaixo a altura ocupada e, depois do novo layout, traz o campo em foco para a vista.
    /// A reserva vai na margem do conteúdo, não no Padding do shell: o Avalonia põe ali as áreas das barras do
    /// sistema, e um valor local apagaria essas margens de vez. Ela sai também quando o teclado some sem animar, na
    /// volta do segundo plano (<see cref="KeyboardWatch"/>).
    /// </summary>
    private void OnKeyboardChanged(object? sender, EventArgs e)
    {
        if (sender is not KeyboardWatch keyboard)
            return;
        Root.Margin = new Thickness(0, 0, 0, keyboard.Height);
        if (!keyboard.IsOpen)
            return;
        DispatcherTimer.RunOnce(
            () => (_topLevel?.FocusManager?.GetFocusedElement() as Control)?.BringIntoView(),
            TimeSpan.FromMilliseconds(250));
    }

    /// <summary>
    /// A folha do layout estreito vai até 85% da altura; a janela do largo, até a altura toda, com a margem dela
    /// (specs/Descricao_e_etapas_v1.md §4.7).
    /// </summary>
    private void FitDetails(double height) =>
        DetailsView.MaxHeight = Classes.Contains("compact") && height > 0 ? height * 0.85 : double.PositiveInfinity;

    private ShellViewModel? _shell;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _shell?.PropertyChanged -= OnShellPropertyChanged;
        _shell = DataContext as ShellViewModel;
        _shell?.PropertyChanged += OnShellPropertyChanged;
    }

    // Os detalhes abriram: o foco vai para o ✕, e o Tab começa dentro deles, não na página por baixo.
    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.DetailsPage) && _shell?.DetailsPage is not null)
            Dispatcher.UIThread.Post(DetailsView.FocusClose, DispatcherPriority.Loaded);
    }

    /// <summary>O toque no fundo escurecido fecha os detalhes.</summary>
    private void OnScrimTapped(object? sender, TappedEventArgs e) => e.Handled = _shell?.CloseDetails() == true;

    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.Handled)
            return;
        // No Android, o Avalonia entrega a tecla Voltar como Esc e, em seguida, o pedido de voltar. Se ela já fechasse os
        // detalhes, o pedido não acharia nada aberto e o sistema tiraria o app da tela. O Esc de um teclado segue valendo.
        if (_hasSystemBack && e.PhysicalKey != PhysicalKey.Escape)
            return;
        e.Handled = _shell?.CloseDetails() == true;
    }

    private void OnAppResumed(object? sender, EventArgs e) => (DataContext as ShellViewModel)?.Resume();

    /// <summary>Voltar do Android: o shell consome quando há algo a fechar; em Hoje o sistema segue o padrão.</summary>
    private void OnBackRequested(object? sender, RoutedEventArgs e) =>
        e.Handled = (DataContext as ShellViewModel)?.GoBack() == true;
}
