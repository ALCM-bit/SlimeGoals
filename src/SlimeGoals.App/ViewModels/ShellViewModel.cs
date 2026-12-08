using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SlimeGoals.App.Hosting;
using SlimeGoals.Core.Diagnostics;
using SlimeGoals.Core.Services;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Raiz da navegação. Só conhece a lista de páginas e a página atual;
/// a forma visual (barra lateral ou inferior) fica a cargo de cada View.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly IAppLifetime? _lifetime;

    private readonly PlatformCapabilities _capabilities;

    private readonly AppSettings? _settings;

    /// <param name="navigator">Pedidos de troca de página feitos por dentro das páginas.</param>
    /// <param name="settings">Onde fica guardado se a barra lateral está recolhida; sem ele, ela começa aberta.</param>
    public ShellViewModel(IEnumerable<PageViewModel> pages, IAppLifetime? lifetime = null,
        PlatformCapabilities? capabilities = null, PageNavigator? navigator = null, AppSettings? settings = null)
    {
        _lifetime = lifetime;
        _settings = settings;
        _capabilities = capabilities ?? PlatformCapabilities.Desktop;
        Pages = pages.ToList();
        if (Pages.Count == 0)
            throw new ArgumentException("O shell precisa de ao menos uma página.", nameof(pages));
        _currentPage = Pages[0];
        _currentPage.Activate();
        navigator?.Requested += Show;
        // Os detalhes da meta abertos no Hoje ficam sobre a tela inteira, na camada do shell (DetailsPage).
        foreach (var today in Pages.OfType<TodayPageViewModel>())
            today.PropertyChanged += OnTodayPropertyChanged;
        SidebarLoad = LoadSidebarAsync();
    }

    /// <summary>Vai para a primeira página do tipo pedido; um tipo que o shell não tem não muda nada.</summary>
    private void Show(Type type)
    {
        if (Pages.FirstOrDefault(type.IsInstanceOfType) is { } page)
            CurrentPage = page;
    }

    public IReadOnlyList<PageViewModel> Pages { get; }

    private PageViewModel _currentPage;

    /// <summary>
    /// Página atual. Ignora null: o ListBox pode desmarcar o item (Ctrl+clique) e o binding
    /// TwoWay tentaria apagar a página. Notifica mesmo assim para a View voltar à seleção válida.
    /// </summary>
    public PageViewModel CurrentPage
    {
        get => _currentPage;
        set
        {
            if (value is null)
            {
                OnPropertyChanged();
                return;
            }
            var left = _currentPage;
            if (!SetProperty(ref _currentPage, value))
                return;
            left.Deactivate();
            value.Activate();
            OnPropertyChanged(nameof(DetailsPage));
        }
    }

    /// <summary>
    /// A página Hoje, se ela é a atual e tem os detalhes de uma meta abertos (specs/Descricao_e_etapas_v1.md §4.7): o
    /// shell os mostra sobre a tela inteira, com a barra lateral ou a navegação inferior por baixo do fundo escurecido.
    /// </summary>
    public TodayPageViewModel? DetailsPage => CurrentPage is TodayPageViewModel { Details: not null } today ? today : null;

    private void OnTodayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TodayPageViewModel.Details) && ReferenceEquals(sender, CurrentPage))
            OnPropertyChanged(nameof(DetailsPage));
    }

    /// <summary>Esc, ✕ e o toque no fundo fecham os detalhes abertos; sem eles, nada muda.</summary>
    public bool CloseDetails()
    {
        if (DetailsPage is not { } today)
            return false;
        today.CloseDetailsCommand.Execute(null);
        return true;
    }

    /// <summary>"Sair" só aparece onde a plataforma permite encerrar o app.</summary>
    public bool ShowQuit => _capabilities.Quit;

    /// <summary>
    /// Botão Voltar do sistema: a página atual trata primeiro (fecha o editor de meta ou recua
    /// no texto/lista de licenças das Configurações); senão volta para Hoje.
    /// Devolve falso em Hoje, para o sistema tratar (segundo plano).
    /// </summary>
    public bool GoBack()
    {
        if (CurrentPage.TryGoBack())
            return true;
        if (!ReferenceEquals(CurrentPage, Pages[0]))
        {
            CurrentPage = Pages[0];
            return true;
        }
        return false;
    }

    /// <summary>O app voltou ao primeiro plano: avisa só a página aberta.</summary>
    public void Resume() => CurrentPage.Resume();

    /// <summary>O app voltou de verdade (ver <see cref="PageViewModel.AppReturned"/>): avisa só a página aberta.</summary>
    public void AppReturned() => CurrentPage.AppReturned();

    /// <summary>Barra lateral do desktop só com os ícones (decisão 23). O celular, com a navegação inferior, ignora.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SidebarToggleText))]
    public partial bool IsSidebarCollapsed { get; set; }

    /// <summary>Dica e nome, para leitores de tela, do botão que recolhe ou abre a barra.</summary>
    public string SidebarToggleText => IsSidebarCollapsed ? "Abrir menu" : "Recolher menu";

    /// <summary>Leitura da escolha guardada, começada no construtor (os testes esperam por ela).</summary>
    public Task SidebarLoad { get; }

    /// <summary>Última gravação da escolha (os testes esperam por ela).</summary>
    public Task LastSidebarSave { get; private set; } = Task.CompletedTask;

    /// <summary>A pessoa já trocou a barra: a leitura que chegar depois não desfaz a troca.</summary>
    private bool _sidebarToggled;

    private async Task LoadSidebarAsync()
    {
        if (_settings is null)
            return;
        try
        {
            var collapsed = await _settings.GetSidebarCollapsedAsync();
            if (!_sidebarToggled)
                IsSidebarCollapsed = collapsed;
        }
        catch (Exception e)
        {
            Trace.TraceError($"Falha ao ler a barra lateral; ela fica aberta: {TraceText.Of(e)}");
        }
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        _sidebarToggled = true;
        IsSidebarCollapsed = !IsSidebarCollapsed;
        LastSidebarSave = SaveSidebarAsync(IsSidebarCollapsed);
    }

    private async Task SaveSidebarAsync(bool collapsed)
    {
        if (_settings is null)
            return;
        try
        {
            await _settings.SetSidebarCollapsedAsync(collapsed);
        }
        catch (Exception e)
        {
            // A escolha vale nesta sessão mesmo sem gravar: é só uma preferência de forma
            Trace.TraceError($"Falha ao gravar a barra lateral: {TraceText.Of(e)}");
        }
    }

    [RelayCommand]
    private void Navigate(PageViewModel page) => CurrentPage = page;

    /// <summary>"Sair": encerra o processo (fechar a janela só a oculta). Sem lifetime, fica desabilitado.</summary>
    [RelayCommand(CanExecute = nameof(CanQuit))]
    private void Quit() => _lifetime?.Quit();

    private bool CanQuit() => _lifetime is not null;
}
