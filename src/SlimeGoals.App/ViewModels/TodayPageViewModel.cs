using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SlimeGoals.App.Account;
using SlimeGoals.App.Goals;
using SlimeGoals.App.Hosting;
using SlimeGoals.Core.Diagnostics;
using SlimeGoals.Core;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Sync;
using SlimeGoals.Core.Validation;
using SlimeGoals.Sync;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Tela Hoje (spec §7): resumo da semana, cartões das metas de hoje com controles por medida
/// e os próximos lembretes do dia. Cada ação chama um serviço do Core e recarrega o instantâneo;
/// escritas de fora da tela (notificação, virada do dia) chegam pelo <see cref="DataChangeNotifier"/>.
/// </summary>
public sealed partial class TodayPageViewModel(ProgressService progress, CheckinService checkins, TimerService timers,
    GoalService goals, TimeProvider time, ReminderService reminders, DataChangeNotifier changes,
    ReminderPause? pause = null, ReportService? reports = null, PlatformCapabilities? capabilities = null,
    IReminderPermissions? permissions = null, FocusService? focus = null, PageNavigator? navigator = null,
    ISyncAccount? account = null, TagService? tags = null, StepCheckService? steps = null) : PageViewModel
{
    private readonly bool _reminders = (capabilities ?? PlatformCapabilities.Desktop).Reminders;

    private bool _subscribed;
    // Escritas da própria página em andamento (RunCoreAsync): o aviso delas não pede recarga, porque a página recarrega
    // logo depois. Um aviso que chega nesse meio-tempo fica anotado em _missedChange, para não se perder.
    private int _ownWrites;
    private int _missedChange;
    private int _loadVersion;
    private int _syncWarningVersion;
    private ITimer? _ticker;
    private ITimer? _minuteTicker;
    private IReadOnlyList<UpcomingReminder> _upcoming = [];
    /// <summary>A meta da posição mostrada no carrossel; nulo é a primeira (a mais próxima).</summary>
    private Guid? _shownNotificationGoal;
    /// <summary>A lista ordenada que o cartão mostra agora; as setas andam nela, não numa lista refeita no clique.</summary>
    private List<UpcomingReminder> _shownList = [];
    private SynchronizationContext? _ui;
    private ActiveTimer? _activeTimer;
    private ActiveTimer? _offscreenTimer;
    private string _offscreenTitle = "";

    // Partida entre as vistas: guardada pelo id da meta, porque cada carga recria os cartões.
    private readonly Dictionary<Guid, bool> _views = [];
    private readonly Dictionary<Guid, Departure> _departures = [];
    private Countdown? _entering;
    private Countdown? _inProgressPulse;
    private Countdown? _completedPulse;
    // A primeira carga depois de voltar à página só registra as vistas: o que mudou fora dela não anima.
    private bool _settleNextLoad;

    public override string Title => "Hoje";

    public override string IconKey => "NavToday";

    public ObservableCollection<TodayGoalViewModel> Goals { get; } = [];

    /// <summary>Filtro por tags: muda só quais cartões aparecem; hero, contadores e slime contam <see cref="Goals"/> inteiro.</summary>
    public TodayTagFilterViewModel Filter { get; } = new();

    /// <summary>
    /// Lembretes pausados: o sino do cabeçalho aparece cortado, o cartão da próxima notificação diz "Lembretes pausados"
    /// e os próximos somem (decisões 21 e 25).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseButtonText), nameof(CanPause), nameof(ShowNotificationCard))]
    public partial bool IsPaused { get; set; }

    public string PauseButtonText => IsPaused ? "Retomar lembretes" : "Pausar lembretes";

    /// <summary>A pausa pode começar agora: há lembretes e a pausa, e ela não está em curso.</summary>
    public bool CanPause => _reminders && pause is not null && !IsPaused;

    /// <summary>A hora do próximo lembrete nos cartões e a pausa só existem onde a plataforma tem lembretes.</summary>
    public bool ShowReminders => _reminders;

    /// <summary>Aviso do topo quando faltam permissões dos lembretes (Android); nulo se tudo certo ou sem a porta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPermissionWarning))]
    public partial string? PermissionWarning { get; set; }

    public bool HasPermissionWarning => PermissionWarning is not null;

    /// <summary>Botão "Permitir": pede as notificações; se elas já estão liberadas, os alarmes exatos.</summary>
    [RelayCommand]
    private void RequestPermission()
    {
        if (permissions is null)
            return;
        if (!permissions.Get().Notifications)
            permissions.RequestNotifications();
        else
            permissions.RequestExactAlarms();
    }

    private void RefreshPermissions()
    {
        var status = _reminders ? permissions?.Get() : null;
        PermissionWarning = status switch
        {
            null => null,
            { Notifications: false } => "Os lembretes estão desligados: permita as notificações do SlimeGoals.",
            { ExactAlarms: false } => "Os lembretes podem atrasar alguns minutos: permita alarmes exatos.",
            _ => null,
        };
    }

    [ObservableProperty] public partial int WeekPercent { get; set; }
    [ObservableProperty] public partial int InProgress { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompletedLabel))]
    public partial int Completed { get; set; }

    /// <summary>Rótulo do bloco das concluídas no desktop: "Concluída" com 0 ou 1, "Concluídas" com mais.</summary>
    public string CompletedLabel => Completed > 1 ? "Concluídas" : "Concluída";

    /// <summary>Data de hoje por extenso, abaixo do título no desktop: "Quinta-feira, 27 de novembro".</summary>
    [ObservableProperty] public partial string DateText { get; set; } = "";

    /// <summary>
    /// Cartão "Próxima notificação" do desktop: o próximo lembrete entre todas as metas. Quando os de hoje acabam, mostra
    /// o seguinte, de amanhã ou de outro dia (decisão 19).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNextNotification), nameof(ShowNotificationCard))]
    public partial string? NextNotificationTitle { get; set; }

    /// <summary>Quando: "Hoje às 11:34", "Amanhã às 08:00", "Sábado às 08:00" ou "11 de novembro às 08:00".</summary>
    [ObservableProperty] public partial string? NextNotificationWhen { get; set; }

    /// <summary>Quanto falta ("em 11 min"), atualizado a cada minuto; só para um lembrete de hoje.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNextNotificationIn))]
    public partial string? NextNotificationIn { get; set; }

    /// <summary>"2 de 4": a posição no carrossel. Nulo com uma meta só ou com a pausa.</summary>
    [ObservableProperty] public partial string? NotificationPositionText { get; set; }

    /// <summary>Mais de uma meta com próximo disparo e sem pausa: o contador e as setas aparecem.</summary>
    [ObservableProperty] public partial bool HasManyNotifications { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowPreviousNotificationCommand))]
    public partial bool CanShowPreviousNotification { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowNextNotificationCommand))]
    public partial bool CanShowNextNotification { get; set; }

    /// <summary>Uma posição por meta, em ordem de horário; a View usa para medir a largura do cartão.</summary>
    [ObservableProperty] public partial IReadOnlyList<NotificationItem> Notifications { get; set; } = [];

    /// <summary>
    /// O "em X" de cada posição de hoje, sem repetir, na ordem do carrossel: a View reserva a largura da pílula pela
    /// mais larga delas. Trocada só quando algum texto muda.
    /// </summary>
    [ObservableProperty] public partial IReadOnlyList<string> NotificationInTexts { get; set; } = [];

    public bool HasNextNotification => NextNotificationTitle is not null;

    public bool HasNextNotificationIn => NextNotificationIn is not null;

    /// <summary>
    /// O cartão da próxima notificação, ao lado do sino no desktop e abaixo do título no celular: com a próxima
    /// notificação ou, com a pausa, "Lembretes pausados" e "Retomar" (decisões 21 e 25).
    /// </summary>
    public bool ShowNotificationCard => HasNextNotification || IsPaused;

    /// <summary>A bolinha do sino: ainda há lembrete hoje.</summary>
    [ObservableProperty] public partial bool HasReminderToday { get; set; }
    /// <summary>Tile "Sequência": maior sequência atual entre as metas ativas, com o título da meta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StreakTip))]
    public partial int StreakValue { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StreakTip))]
    public partial string StreakUnit { get; set; } = "dias";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StreakTip))]
    public partial string? StreakGoal { get; set; }

    /// <summary>Dica do tile "Sequência" (o celular mostra só o número): "Sequência: 3 dias, Água".</summary>
    public string StreakTip => $"Sequência: {StreakValue} {StreakUnit}" + (StreakGoal is null ? "" : $", {StreakGoal}");

    /// <summary>"Esta semana" do painel lateral do desktop: metas com progresso por dia, como nos Relatórios.</summary>
    public ObservableCollection<TodayWeekBarViewModel> WeekBars { get; } = [];
    [ObservableProperty] public partial bool HasWeekBars { get; set; }
    [ObservableProperty] public partial string? ErrorMessage { get; set; }

    /// <summary>
    /// Cronômetro sem cartão à vista: meta fora da lista de hoje (ex.: dia inativo), cartão na outra vista ou escondido
    /// pelo filtro de tags. Faixa com Parar/Descartar.
    /// </summary>
    [ObservableProperty] public partial bool HasOffscreenTimer { get; set; }
    [ObservableProperty] public partial bool IsOffscreenTimerRunning { get; set; }
    [ObservableProperty] public partial string? OffscreenTimerText { get; set; }

    /// <summary>
    /// Faixa da sessão de Pomodoro: enquanto ela existe (rodando, pausada, à espera do toque ou do destino do tempo), o ▶
    /// dos cartões fica desligado e a faixa leva à aba Tempo (spec Pomodoro §4.1).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFocusBand))]
    public partial string? FocusBandText { get; set; }

    public bool HasFocusBand => FocusBandText is not null;

    /// <summary>Aviso de sincronização parada (<see cref="SyncStaleWarning"/>); nulo se tudo certo ou sem conta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSyncWarning))]
    public partial string? SyncWarning { get; set; }

    public bool HasSyncWarning => SyncWarning is not null;

    /// <summary>Botão "Abrir" do aviso: vai para as configurações, no grupo de sincronização.</summary>
    [RelayCommand]
    private void OpenSync() => navigator?.ShowSettings(SettingsSection.Sync);

    private async Task RefreshSyncWarningAsync()
    {
        if (account is null)
            return;
        // Uma leitura mais antiga que termina depois de uma mais nova (sem token, ela nem pode ser cancelada) não vale.
        var version = ++_syncWarningVersion;
        string? warning;
        try
        {
            var status = await account.GetStatusAsync();
            warning = SyncStaleWarning.TextFor(status, time.GetUtcNow());
        }
        catch (Exception)
        {
            // O aviso é só um complemento: se a conta não responde, a tela Hoje segue sem ele. Nada escapa daqui, para
            // a carga da tela e o disparo sem espera (StatusChanged) não falharem por causa dele.
            warning = null;
        }
        if (version == _syncWarningVersion)
            SyncWarning = warning;
    }

    [RelayCommand]
    private void OpenTimePage() => navigator?.Show<TimePageViewModel>();

    /// <summary>Pose e frase do slime, conforme o progresso de hoje e a pausa dos lembretes.</summary>
    [ObservableProperty] public partial MascotState Mascot { get; set; } = MascotState.For(0, 0, false);

    /// <summary>Slime e balão só aparecem depois da primeira carga bem-sucedida (evita piscar a pose errada).</summary>
    [ObservableProperty] public partial bool HasMascot { get; set; }

    /// <summary>Verdadeiro ao fim da primeira leitura (com ou sem erro); antes disso a página não mostra o aviso de vazio.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(ViewEmptyMessage), nameof(HasViewEmptyMessage))]
    public partial bool HasLoaded { get; private set; }

    /// <summary>
    /// A primeira exibição do Hoje mostra o esqueleto no lugar dos dados (spec Abertura e sincronização §4). Ele sai uma
    /// vez só, quando a página já foi exibida, tem a primeira leitura e não espera mais o ciclo da abertura; recargas,
    /// troca de vista e novas exibições não o trazem de volta.
    /// </summary>
    [ObservableProperty] public partial bool IsSkeleton { get; private set; } = true;

    /// <summary>A faixa de sincronização no alto da lista: escondida, "Sincronizando…" ou o aviso de falha.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSyncBanner), nameof(IsSyncFailed), nameof(SyncBannerText))]
    public partial TodaySyncBanner SyncBanner { get; private set; }

    public bool HasSyncBanner => SyncBanner != TodaySyncBanner.Hidden;

    public bool IsSyncFailed => SyncBanner == TodaySyncBanner.Failed;

    /// <summary>Escondida, a faixa guarda o texto de "Sincronizando…": a View fecha a altura sem trocar o texto.</summary>
    public string SyncBannerText => IsSyncFailed ? "Não deu para sincronizar agora" : "Sincronizando…";

    // A primeira exibição já aconteceu; as seguintes (cada Loaded da View) não contam.
    private bool _shown;
    // O esqueleto segura a tela pelo ciclo da abertura, até ele terminar (e os dados serem relidos) ou o limite vencer.
    private bool _openingWait;
    // A sequência de ciclos em curso é a da abertura ou a da volta ao app: o fim dela decide a faixa. Ciclos de fundo
    // não mexem nela.
    private bool _followingSequence;
    private Countdown? _openingLimit;
    // Um dono por temporizador da faixa: o limiar da volta ao app e o tempo do aviso de falha.
    private Countdown? _returnThreshold;
    private Countdown? _failureNotice;
    // O começo da sequência em curso e o fim da última (instante e resultado), para medir a volta ao app.
    private DateTimeOffset? _sequenceStart;
    private (DateTimeOffset At, SyncCycleResult? Result)? _lastEnd;
    // Até quando uma sequência que comece é a da volta ao app; nulo fora da janela da volta.
    private DateTimeOffset? _returnDeadline;
    // A última leitura que terminou sem ser substituída, e a primeira que vale para tirar o esqueleto: depois do ciclo
    // da abertura, só uma leitura começada depois dele mostra os dados (nunca os de antes).
    private int _completedVersion;
    private int _freshFrom;

    /// <summary>
    /// A página ficou de fato visível na janela; a View chama a cada Loaded, mas só a primeira conta. Com a conta
    /// iniciando ou num ciclo, espera por ele até <see cref="TodaySyncTiming.OpeningLimit"/>.
    /// </summary>
    public void Shown()
    {
        if (_shown)
            return;
        _shown = true;
        // A assinatura do ActivityChanged já existe: o ShellViewModel ativa o Hoje (e a primeira leitura) no construtor,
        // antes de existir qualquer View que chame este método.
        if (account is not null && account.Activity != SyncActivity.Idle)
        {
            _openingWait = _followingSequence = true;
            (_openingLimit = NewCountdown(OpeningLimitReached)).Start(TodaySyncTiming.OpeningLimit);
        }
        LeaveSkeleton();
    }

    /// <summary>
    /// No limite, mostra os dados do aparelho; com um ciclo rodando, com a faixa. A conta ainda iniciando (o cofre
    /// esperando o chaveiro, por exemplo) não está sincronizando: a faixa só vem se um ciclo começar depois.
    /// </summary>
    private void OpeningLimitReached()
    {
        _openingLimit = null;
        _openingWait = false;
        if (account is { Activity: SyncActivity.Running })
            ShowBanner(TodaySyncBanner.Syncing);
        LeaveSkeleton();
    }

    /// <summary>
    /// O app voltou de verdade (spec Abertura e sincronização §4, "Voltar ao app"). Com um ciclo rodando, ele é o da volta;
    /// sem ciclo, uma falha que acabou de acontecer vira o aviso, e senão a sequência que começar em
    /// <see cref="TodaySyncTiming.ReturnWindow"/> é a da volta. No esqueleto, a abertura ainda cuida da faixa.
    /// </summary>
    public override void AppReturned()
    {
        if (IsSkeleton || account is null)
            return;
        _returnDeadline = null;
        var now = time.GetUtcNow();
        if (account.Activity == SyncActivity.Running)
            FollowReturn(now - (_sequenceStart ?? now));
        else if (_lastEnd is { Result: SyncCycleResult.Failed } end && now - end.At < TodaySyncTiming.ReturnWindow)
            ShowBanner(TodaySyncBanner.Failed);
        else
            _returnDeadline = now + TodaySyncTiming.ReturnWindow;
    }

    /// <summary>
    /// A sequência em curso passa a ser a da volta: a faixa aparece quando ela passar de
    /// <see cref="TodaySyncTiming.ReturnThreshold"/>, contado do começo dela. O aviso de falha na tela não some mais pelo
    /// tempo: a faixa segue o fim desta sequência.
    /// </summary>
    private void FollowReturn(TimeSpan elapsed)
    {
        _followingSequence = true;
        _failureNotice?.Stop();
        if (elapsed >= TodaySyncTiming.ReturnThreshold)
            ShowBanner(TodaySyncBanner.Syncing);
        else
            (_returnThreshold ??= NewCountdown(ReturnThresholdReached)).Start(TodaySyncTiming.ReturnThreshold - elapsed);
    }

    private void ReturnThresholdReached()
    {
        if (_followingSequence && account is { Activity: SyncActivity.Running })
            ShowBanner(TodaySyncBanner.Syncing);
    }

    /// <summary>A conta mudou de atividade (já na thread da interface): mede as sequências e acompanha a da abertura ou da volta.</summary>
    private void OnActivityChanged(SyncActivityChange change)
    {
        var now = time.GetUtcNow();
        if (change.Activity == SyncActivity.Running)
        {
            _sequenceStart ??= now;
            // A abertura passou do limite com a conta ainda iniciando: o ciclo dela começa agora, já atrasado.
            if (_followingSequence && !_openingWait)
                ShowBanner(TodaySyncBanner.Syncing);
            else if (!_followingSequence && now < _returnDeadline)
            {
                _returnDeadline = null;
                FollowReturn(TimeSpan.Zero);
            }
            return;
        }
        if (change.Activity != SyncActivity.Idle)
            return;
        _sequenceStart = null;
        _lastEnd = (now, change.Result);
        if (!_followingSequence)
            return;
        _followingSequence = false;
        _returnThreshold?.Stop();
        if (_openingWait)
            _ = EndOpeningWaitAsync(change.Result);
        else
            ShowBanner(BannerAfter(change.Result));
    }

    /// <summary>O ciclo da abertura terminou dentro do limite: relê o banco e só então mostra os dados, já os do ciclo.</summary>
    private async Task EndOpeningWaitAsync(SyncCycleResult? result)
    {
        _openingLimit?.Stop();
        _openingLimit = null;
        // Uma leitura mais antiga que termine agora não tira o esqueleto; se outra substituir esta releitura, vale ela.
        _freshFrom = _loadVersion + 1;
        try
        {
            await LoadCommand.ExecuteAsync(null);
        }
        catch (OperationCanceledException)
        {
            // Releitura cancelada: ela já conta como terminada, e o esqueleto sai abaixo, sem prender a tela.
        }
        _openingWait = false;
        ShowBanner(BannerAfter(result));
        LeaveSkeleton();
    }

    /// <summary>O fim da sequência acompanhada: o aviso, se ela falhou; senão, a faixa some.</summary>
    private static TodaySyncBanner BannerAfter(SyncCycleResult? result) =>
        result == SyncCycleResult.Failed ? TodaySyncBanner.Failed : TodaySyncBanner.Hidden;

    /// <summary>
    /// Troca a faixa. O aviso de falha some sozinho depois de <see cref="TodaySyncTiming.FailureNotice"/>; qualquer outra
    /// faixa cancela esse tempo, para ele não esconder o que veio depois.
    /// </summary>
    private void ShowBanner(TodaySyncBanner banner)
    {
        SyncBanner = banner;
        if (banner == TodaySyncBanner.Failed)
            (_failureNotice ??= NewCountdown(() => SyncBanner = TodaySyncBanner.Hidden)).Start(TodaySyncTiming.FailureNotice);
        else
            _failureNotice?.Stop();
    }

    private void LeaveSkeleton()
    {
        if (IsSkeleton && _shown && HasLoaded && !_openingWait && _completedVersion >= _freshFrom)
            IsSkeleton = false;
    }

    public bool IsEmpty => HasLoaded && Goals.Count == 0;
    public string EmptyMessage => "Nenhuma meta para hoje. Crie uma em Metas.";

    /// <summary>
    /// A vista aberta da lista: false, "Em andamento"; true, "Concluídas" (spec Concluídas no Hoje). Quem repassa a vista
    /// ao filtro; a página sempre abre em "Em andamento".
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInProgressView), nameof(ListTitle), nameof(ListTitleWide), nameof(ViewEmptyMessage),
        nameof(HasViewEmptyMessage))]
    public partial bool ShowCompleted { get; set; }

    partial void OnShowCompletedChanged(bool value)
    {
        EndMotion();
        Filter.ShowCompleted = value;
    }

    /// <summary>O inverso de <see cref="ShowCompleted"/>, para dois RadioButtons ligados nos dois sentidos.</summary>
    public bool IsInProgressView
    {
        get => !ShowCompleted;
        set => ShowCompleted = !value;
    }

    public string ListTitle => ShowCompleted ? "Concluídas hoje" : "Metas de hoje";

    public string ListTitleWide => ShowCompleted ? "Concluídas hoje" : "Suas metas de hoje";

    /// <summary>
    /// Aviso da vista aberta sem cartões, com o dia tendo metas. Com tags selecionadas e a vista vazia vale o aviso do
    /// filtro, não este.
    /// </summary>
    public string? ViewEmptyMessage => !HasLoaded || Goals.Count == 0 || Filter.HasSelection || Goals.Any(g => g.ShowsInCompleted == ShowCompleted)
        ? null
        : ShowCompleted ? "Nenhuma meta concluída hoje ainda." : "Tudo feito por hoje.";

    public bool HasViewEmptyMessage => ViewEmptyMessage is not null;

    /// <summary>O quadro ▷ pulsa uma vez: uma meta acabou de chegar a "Em andamento".</summary>
    [ObservableProperty] public partial bool IsInProgressTilePulsing { get; private set; }

    /// <summary>O quadro ✓ pulsa uma vez: uma meta acabou de chegar a "Concluídas".</summary>
    [ObservableProperty] public partial bool IsCompletedTilePulsing { get; private set; }

    private void RefreshViewEmpty()
    {
        OnPropertyChanged(nameof(ViewEmptyMessage));
        OnPropertyChanged(nameof(HasViewEmptyMessage));
    }

    /// <summary>Ao voltar para a tela, a lista abre em "Em andamento".</summary>
    public override void Activate()
    {
        _shownNotificationGoal = null;
        ShowCompleted = false;
        _settleNextLoad = true;
        LoadCommand.Execute(null);
        // O editor sobrevive à ida a Configurações › Tags: na volta, cores, nomes e exclusões de lá já aparecem nos chips.
        Editor?.Tags.ReloadCommand.Execute(null);
    }

    /// <summary>Fora do Hoje, o "em X min" do cartão para; a recarga do <see cref="Activate"/> o põe de volta.</summary>
    public override void Deactivate()
    {
        Details = null;
        _minuteTicker?.Dispose();
        _minuteTicker = null;
        EndMotion();
    }

    /// <summary>Arquiva as vencidas e monta o instantâneo. Se houver cargas sobrepostas, vale a última.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAsync()
    {
        // O tique do cronômetro precisa voltar à thread da interface (bindings do Avalonia).
        _ui ??= SynchronizationContext.Current;
        if (!_subscribed)
        {
            // Assina uma vez (a página vive com o app); pode chegar de qualquer thread, recarrega na da interface.
            _subscribed = true;
            changes.Changed += (_, _) =>
            {
                if (Volatile.Read(ref _ownWrites) > 0)
                {
                    Volatile.Write(ref _missedChange, 1);
                    return;
                }
                OnUi(() =>
                {
                    LoadCommand.Execute(null);
                    // Mudança de fora (sincronização, outro processo) com o editor aberto: tag excluída sai da seleção.
                    Editor?.Tags.ReloadCommand.Execute(null);
                });
            };
            Filter.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TodayTagFilterViewModel.HasSelection))
                    RefreshViewEmpty();
            };
            // Seleção, vista ou recarga mudaram o que está à vista: a faixa do cronômetro acompanha.
            Filter.Applied += (_, _) => RefreshOffscreenTimer();
            if (account is not null)
            {
                account.StatusChanged += (_, _) => OnUi(() => _ = RefreshSyncWarningAsync());
                account.ActivityChanged += (_, change) => OnUi(() => OnActivityChanged(change));
            }
        }
        var version = ++_loadVersion;
        ErrorMessage = null;
        RefreshPermissions();
        DateText = LongDate(TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone));
        try
        {
            await goals.ArchiveExpiredAsync();
            var snapshot = await progress.GetTodayAsync();
            var todayCheckins = await checkins.TodayAsync();
            var session = focus is null ? null : await focus.GetAsync();
            var tagColors = await LoadTagColorsAsync();
            var checkedToday = steps is null
                ? new Dictionary<Guid, IReadOnlySet<Guid>>()
                : await steps.CheckedTodayAsync(snapshot.Goals.Select(g => g.Goal).ToList());
            if (version != _loadVersion)
                return;

            StopTicker();
            // O texto do campo da tarefa sobrevive à recarga (sincronização, outro processo) enquanto for o mesmo cronômetro.
            var typing = Goals.FirstOrDefault(g => g.HasTaskDraft);
            var taskDraft = typing is null ? null : new TaskDraft(typing.TaskInput, typing.IsSwitchingTask);
            var typingEdits = typing?.IsEditingTask ?? false;
            // A lista aberta e o editor de um trecho também sobrevivem à recarga, se o registro ainda existir.
            var openChunks = Goals.Where(g => g.IsChunksOpen).Select(g => g.Goal.Id).ToHashSet();
            var chunkDraft = Goals.SelectMany(g => g.Chunks).FirstOrDefault(c => c.IsEditing);
            var chunkInputs = chunkDraft is null ? default
                : (chunkDraft.HoursInput, chunkDraft.MinutesInput, chunkDraft.SecondsInput, chunkDraft.NoteInput, chunkDraft.Error);
            var shownBefore = Goals.Where(g => g.IsShown).Select(g => g.Goal.Id).ToHashSet();
            var previous = Goals.ToDictionary(g => g.Goal.Id);
            var cards = new List<TodayGoalViewModel>();
            // Em cada vista, a ordem de criação (spec §4): cumprir uma meta não a manda para o fim da lista, e o cartão sai
            // da vista do lugar em que estava. A meta que continua na lista fica com o mesmo cartão, só com os valores
            // novos: a tela não refaz o template dele.
            foreach (var item in snapshot.Goals.OrderBy(g => g.Goal.CreatedAt))
            {
                var records = todayCheckins.Where(c => c.GoalId == item.Goal.Id).ToList();
                var steps = checkedToday.GetValueOrDefault(item.Goal.Id);
                var keepTyping = typing is not null && typing.Goal.Id == item.Goal.Id
                    && snapshot.Timer is { StoppedAt: null } ticking && ticking.GoalId == item.Goal.Id
                    && (taskDraft!.IsSwitching || typingEdits || TodayGoalViewModel.NormalizeTask(taskDraft.Input) != ticking.Task);
                if (previous.Remove(item.Goal.Id, out var card))
                    card.Update(item, snapshot.Timer, records, tagColors, steps, keepTyping ? taskDraft : null);
                else
                    card = new TodayGoalViewModel(item, snapshot.Timer, time, records, tagColors, steps);
                card.CanStartTimer = snapshot.Timer is null && session is null;
                card.IsChunksOpen = card.HasChunks && openChunks.Contains(card.Goal.Id);
                // A lista de trechos que não mudou continua com o editor aberto; numa lista nova, ele abre de novo.
                if (chunkDraft is not null && card.Chunks.FirstOrDefault(c => c.CheckinId == chunkDraft.CheckinId) is { } same
                    && same != chunkDraft)
                {
                    same.OpenEditor();
                    (same.HoursInput, same.MinutesInput, same.SecondsInput, same.NoteInput, same.Error) = chunkInputs;
                }
                cards.Add(card);
            }
            Reconcile(Goals, cards);
            RefreshDetails();
            var arriving = TrackViews(shownBefore, animate: !_settleNextLoad);
            _settleNextLoad = false;
            _activeTimer = snapshot.Timer;
            _offscreenTitle = snapshot.TimerGoal?.Title ?? "meta removida";
            Filter.Refresh(Goals);
            Enter(arriving.Where(g => g.IsShown).ToList());
            RefreshViewEmpty();
            var running = Goals.FirstOrDefault(g => g.IsTimerRunning);
            FocusBandText = session switch
            {
                null => null,
                // Terminada sem meta: não anda mais, só espera o destino dos trechos guardados.
                { FinishedAt: not null } => "Pomodoro concluído. Escolha o destino do tempo na aba Tempo.",
                _ => "Sessão de Pomodoro em andamento.",
            };
            WeekPercent = snapshot.Week.Percent;
            CountViews();
            if (snapshot.Timer is { StoppedAt: null })
                _ticker = time.CreateTimer(_ => OnUi(Tick), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            if (running is not null)
                await LoadTaskSuggestionsAsync(running, version);
            await LoadStreakAsync(version);
            await LoadWeekBarsAsync(version);
            await LoadUpcomingAsync(version);
            if (version == _loadVersion)
            {
                Mascot = MascotState.For(Goals.Count, Goals.Count(g => g.IsMet), IsPaused);
                HasMascot = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ErrorMessage = "Não foi possível carregar o dia.";
        }
        finally
        {
            // Leitura substituída por outra mais nova não conta: a página ainda não tem a resposta final.
            if (version == _loadVersion)
            {
                _completedVersion = version;
                HasLoaded = true;
                LeaveSkeleton();
            }
            OnPropertyChanged(nameof(IsEmpty));
        }
        // Por último: o aviso é só um complemento e não atrasa os cartões das metas.
        await RefreshSyncWarningAsync();
    }

    /// <summary>
    /// Deixa <paramref name="list"/> igual a <paramref name="wanted"/> mexendo só no que mudou: tira os cartões que
    /// saíram, põe os novos e move os que trocaram de lugar. Um cartão que fica no mesmo lugar não gera aviso de coleção.
    /// </summary>
    private static void Reconcile(ObservableCollection<TodayGoalViewModel> list, List<TodayGoalViewModel> wanted)
    {
        var keep = wanted.ToHashSet();
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(list[i]))
                list.RemoveAt(i);
        }
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < list.Count && ReferenceEquals(list[i], wanted[i]))
                continue;
            var at = list.IndexOf(wanted[i]);
            if (at >= 0)
                list.Move(at, i);
            else
                list.Insert(i, wanted[i]);
        }
    }

    /// <summary>Sem as cores, as tags dos cartões ficam em Purple: o filtro não derruba a tela.</summary>
    private async Task<IReadOnlyDictionary<string, GoalColor>?> LoadTagColorsAsync()
    {
        if (tags is null)
            return null;
        try
        {
            return await tags.ColorsAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Trace.TraceWarning($"Cores das tags indisponíveis: {TraceText.Types(e)}");
            return null;
        }
    }

    /// <summary>Sem sugestões se a leitura falhar: o campo continua aceitando texto livre.</summary>
    private async Task LoadTaskSuggestionsAsync(TodayGoalViewModel running, int version)
    {
        try
        {
            var suggestions = await timers.TaskSuggestionsAsync(running.Goal.Id);
            if (version == _loadVersion)
                running.TaskSuggestions = suggestions;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Trace.TraceWarning($"Sugestões de tarefa indisponíveis: {TraceText.Types(e)}");
        }
    }

    /// <summary>Falha aqui só zera o tile: o resto da tela Hoje continua valendo.</summary>
    private async Task LoadStreakAsync(int version)
    {
        StreakHighlight? highlight = null;
        try
        {
            if (reports is not null)
                highlight = await reports.GetTopStreakAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao carregar a sequência: {TraceText.Of(ex)}");
        }
        if (version != _loadVersion)
            return;

        StreakValue = highlight?.Length ?? 0;
        StreakGoal = highlight?.Goal.Title;
        var one = StreakValue == 1;
        StreakUnit = highlight?.Goal.Recurrence == Recurrence.Weekly ? (one ? "semana" : "semanas") : (one ? "dia" : "dias");
    }

    /// <summary>Altura da maior barra da semana, em px.</summary>
    private const double WeekBarMaxHeight = 80;

    /// <summary>Falha aqui só tira o gráfico da semana: o resto da tela Hoje continua valendo.</summary>
    private async Task LoadWeekBarsAsync(int version)
    {
        WeekReport? report = null;
        try
        {
            if (reports is not null)
                report = await reports.GetWeekAsync(DateOnly.FromDateTime(time.GetLocalNow().DateTime));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao carregar a semana: {TraceText.Of(ex)}");
        }
        if (version != _loadVersion)
            return;

        WeekBars.Clear();
        if (report is not null)
        {
            var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
            var max = Math.Max(1, report.Days.Max(d => d.Goals.Count));
            foreach (var day in report.Days)
                WeekBars.Add(new TodayWeekBarViewModel(ReportsPageViewModel.WeekLabels[((int)day.Day.DayOfWeek + 6) % 7],
                    Math.Max(4, (double)day.Goals.Count / max * WeekBarMaxHeight), day.Day == today));
        }
        HasWeekBars = WeekBars.Count > 0;
    }

    /// <summary>Hora do próximo lembrete em cada cartão. Falha aqui só tira as horas: o resto da tela Hoje continua valendo.</summary>
    private async Task LoadUpcomingAsync(int version)
    {
        if (!_reminders)
            return;
        IReadOnlyList<UpcomingReminder> upcoming;
        var paused = false;
        try
        {
            paused = pause is not null && (await pause.GetAsync()).IsPaused;
            upcoming = paused ? [] : await reminders.UpcomingAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao carregar os próximos lembretes: {TraceText.Of(ex)}");
            upcoming = [];
        }
        if (version != _loadVersion)
            return;

        IsPaused = paused;
        if (paused)
            _shownNotificationGoal = null;
        _upcoming = upcoming;
        UpdateNextNotification();
        // Um só enquanto o Hoje está aberto (o Deactivate o para): o "em X min" anda mesmo sem recarga.
        _minuteTicker ??= time.CreateTimer(_ => OnUi(UpdateNextNotification), null,
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        // A hora na linha da meta é só a de hoje; a lista traz também os próximos dias, para o cartão.
        var today = Today();
        var next = upcoming.Where(u => DateOnly.FromDateTime(Local(u.At)) == today).ToDictionary(u => u.Goal.Id,
            u => Local(u.At).ToString("HH:mm", CultureInfo.InvariantCulture));
        foreach (var card in Goals)
            card.NextReminder = next.GetValueOrDefault(card.Goal.Id);
    }

    /// <summary>Pausa ou retoma; a recarga chega pelo <see cref="DataChangeNotifier"/>.</summary>
    [RelayCommand(CanExecute = nameof(HasPause))]
    private async Task TogglePauseAsync()
    {
        if (pause is null)
            return;
        ErrorMessage = null;
        try
        {
            if (IsPaused)
                await pause.ResumeAsync();
            else
                await pause.PauseAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao pausar/retomar os lembretes: {TraceText.Of(ex)}");
            ErrorMessage = "Não foi possível alterar a pausa dos lembretes.";
        }
    }

    private bool HasPause() => pause is not null;

    [RelayCommand]
    private Task CompleteAsync(TodayGoalViewModel? item) => AdjustAsync(item, 1);

    [RelayCommand]
    private Task UncompleteAsync(TodayGoalViewModel? item) => AdjustAsync(item, -1);

    [RelayCommand]
    private Task IncrementAsync(TodayGoalViewModel? item) => AdjustAsync(item, 1);

    [RelayCommand]
    private Task DecrementAsync(TodayGoalViewModel? item) => AdjustAsync(item, -1);

    [RelayCommand]
    private static void OpenPanel(TodayGoalViewModel? item) => item?.ResetPanel(open: true);

    [RelayCommand]
    private static void CancelPanel(TodayGoalViewModel? item) => item?.ResetPanel(open: false);

    [RelayCommand]
    private Task ConfirmPanelAsync(TodayGoalViewModel? item)
    {
        if (item is null)
            return Task.CompletedTask;
        if (DurationFields.RangeError(item.PanelMinutesInput) is { } rangeError)
        {
            item.PanelError = rangeError;
            return Task.CompletedTask;
        }
        if (item.PanelAmount() is not { } amount)
        {
            item.PanelError = "Informe um valor.";
            return Task.CompletedTask;
        }
        return AdjustAsync(item, amount, item.PanelNote, panel: true);
    }

    [RelayCommand]
    private Task StartTimerAsync(TodayGoalViewModel? item) => RunAsync(item, id => timers.StartAsync(id));

    [RelayCommand]
    private Task StopTimerAsync(TodayGoalViewModel? item) => RunAsync(item, async _ =>
    {
        // ■ tocado com o campo em edição: o nome digitado vale para o trecho que para (e vira a nota do painel).
        await SaveTypedTaskAsync(item!);
        await timers.StopAsync();
    });

    [RelayCommand]
    private Task RegisterTimerAsync(TodayGoalViewModel? item)
    {
        if (item is null)
            return Task.CompletedTask;
        if (DurationFields.RangeError(item.StoppedMinutesInput, item.StoppedSecondsInput) is { } rangeError)
        {
            item.PanelError = rangeError;
            return Task.CompletedTask;
        }
        if (item.StoppedAmount() is not { } value)
        {
            item.PanelError = "Informe um valor.";
            return Task.CompletedTask;
        }
        return RunAsync(item, _ => timers.RegisterAsync(value, item.PanelNote), panel: true);
    }

    /// <summary>✓, Enter ou sugestão escolhida: grava o nome digitado e fecha a edição. Sem mudança, só fecha.</summary>
    [RelayCommand]
    private Task SaveTaskAsync(TodayGoalViewModel? item)
    {
        if (item is not { IsTimerRunning: true, IsSwitchingTask: false })
            return Task.CompletedTask;
        if (TodayGoalViewModel.NormalizeTask(item.TaskInput) == item.TimerTask)
        {
            item.IsEditingTask = false;
            item.TaskInput = item.TimerTask;
            return Task.CompletedTask;
        }
        // Fecha só se gravou: se falhar, o texto digitado continua no campo depois da recarga.
        return RunAsync(item, async _ =>
        {
            await timers.SetTaskAsync(item.TaskInput);
            item.IsEditingTask = false;
        });
    }

    /// <summary>✎: o nome gravado volta a ser um campo, preenchido com ele.</summary>
    [RelayCommand]
    private static void BeginEditTask(TodayGoalViewModel? item)
    {
        if (item is not { ShowsTaskLabel: true })
            return;
        item.TaskInput = item.TimerTask;
        item.IsEditingTask = true;
    }

    /// <summary>✕ ou Esc: desiste da edição e volta ao nome gravado.</summary>
    [RelayCommand]
    private static void CancelEditTask(TodayGoalViewModel? item)
    {
        if (item is not { IsEditingTask: true })
            return;
        item.IsEditingTask = false;
        item.TaskInput = item.TimerTask;
    }

    [RelayCommand]
    private Task BeginSwitchTaskAsync(TodayGoalViewModel? item)
    {
        if (item is not { IsTimerRunning: true })
            return Task.CompletedTask;
        // ⇄ tocado com o campo em edição: o nome digitado é o da tarefa atual, e grava antes de abrir a troca.
        var pending = item is { IsSwitchingTask: false } && TodayGoalViewModel.NormalizeTask(item.TaskInput) != item.TimerTask;
        var typed = item.TaskInput;
        item.TaskInput = null;
        item.IsSwitchingTask = true;
        return pending ? RunAsync(item, _ => timers.SetTaskAsync(typed)) : Task.CompletedTask;
    }

    /// <summary>Grava o nome digitado e ainda não gravado, se houver (fora do modo de troca).</summary>
    private Task SaveTypedTaskAsync(TodayGoalViewModel item) =>
        item is { IsTimerRunning: true, IsSwitchingTask: false } && TodayGoalViewModel.NormalizeTask(item.TaskInput) != item.TimerTask
            ? timers.SetTaskAsync(item.TaskInput)
            : Task.CompletedTask;

    [RelayCommand]
    private static void CancelSwitchTask(TodayGoalViewModel? item)
    {
        if (item is null)
            return;
        item.IsSwitchingTask = false;
        item.TaskInput = item.TimerTask;
    }

    /// <summary>Registra o trecho da tarefa atual e segue com a nova (ver <see cref="TimerService.SwitchTaskAsync"/>).</summary>
    [RelayCommand]
    private Task ConfirmSwitchTaskAsync(TodayGoalViewModel? item)
    {
        if (item is not { IsTimerRunning: true, IsSwitchingTask: true })
            return Task.CompletedTask;
        return RunAsync(item, async _ =>
        {
            await timers.SwitchTaskAsync(item.TaskInput);
            // Trocou: o modo de troca acaba, e o recarregamento não o devolve como rascunho.
            item.IsSwitchingTask = false;
            item.TaskInput = TodayGoalViewModel.NormalizeTask(item.TaskInput);
        });
    }

    // ---- Trechos de hoje (specs/Tarefas_no_cronometro_v1.md §7.2) ----

    [RelayCommand]
    private static void ToggleChunks(TodayGoalViewModel? item)
    {
        if (item is { HasChunks: true })
            item.IsChunksOpen = !item.IsChunksOpen;
    }

    /// <summary>Abre o editor do trecho; só um editor fica aberto na página.</summary>
    [RelayCommand]
    private void EditChunk(TodayChunkViewModel? chunk)
    {
        if (chunk is not { CanEdit: true })
            return;
        foreach (var other in Goals.SelectMany(g => g.Chunks).Where(c => c != chunk && c.IsEditing))
            other.CloseEditor();
        chunk.OpenEditor();
    }

    [RelayCommand]
    private static void CancelChunkEdit(TodayChunkViewModel? chunk) => chunk?.CloseEditor();

    [RelayCommand]
    private Task SaveChunkAsync(TodayChunkViewModel? chunk)
    {
        if (chunk is not { IsEditing: true, CheckinId: { } id })
            return Task.CompletedTask;
        if (DurationFields.RangeError(chunk.MinutesInput, chunk.SecondsInput) is { } rangeError)
        {
            chunk.Error = rangeError;
            return Task.CompletedTask;
        }
        if (chunk.Seconds() is not { } seconds)
        {
            chunk.Error = "Informe um valor.";
            return Task.CompletedTask;
        }
        return RunChunkAsync(chunk, () => checkins.ReplaceAsync(chunk.GoalId, id, seconds, chunk.NoteInput));
    }

    [RelayCommand]
    private Task DeleteChunkAsync(TodayChunkViewModel? chunk) =>
        chunk is { IsEditing: true, CheckinId: { } id }
            ? RunChunkAsync(chunk, () => checkins.DeleteAsync(chunk.GoalId, id))
            : Task.CompletedTask;

    /// <summary>
    /// Os erros ficam no editor, que continua aberto; só a meta excluída vai para a faixa da página. Depois de gravar,
    /// fecha o editor antes de recarregar, para a recarga não reabri-lo.
    /// </summary>
    private async Task RunChunkAsync(TodayChunkViewModel chunk, Func<Task> action)
    {
        ErrorMessage = null;
        chunk.Error = null;
        try
        {
            await action();
        }
        catch (GoalValidationException ex)
        {
            chunk.Error = ex.Errors[0].Message;
            return;
        }
        catch (GoalStateException ex)
        {
            chunk.Error = ex.Message;
            return;
        }
        catch (GoalNotFoundException)
        {
            chunk.CloseEditor();
            await LoadCommand.ExecuteAsync(null);
            ErrorMessage ??= "Esta meta não existe mais.";
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao ajustar um trecho de hoje: {TraceText.Of(ex)}");
            chunk.Error = "Não foi possível salvar.";
            return;
        }
        chunk.CloseEditor();
        await LoadCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private Task DiscardTimerAsync(TodayGoalViewModel? item) => RunAsync(item, _ => timers.DiscardAsync());

    [RelayCommand]
    private Task StopOffscreenTimerAsync() => RunCoreAsync(() => timers.StopAsync(), panelItem: null);

    [RelayCommand]
    private Task DiscardOffscreenTimerAsync() => RunCoreAsync(() => timers.DiscardAsync(), panelItem: null);

    /// <summary>
    /// Executa a ação e recarrega. Erro de validação numa ação de painel fica no painel, aberto (sem recarregar);
    /// os demais erros vão para a faixa de aviso, depois da recarga (que limpa <see cref="ErrorMessage"/>).
    /// </summary>
    private Task RunAsync(TodayGoalViewModel? item, Func<Guid, Task> action, bool panel = false) =>
        item is null ? Task.CompletedTask : RunCoreAsync(() => action(item.Goal.Id), panel ? item : null);

    /// <summary>Registra o ajuste mostrando já, no cartão, o total esperado: a barra anda no toque, não na recarga.</summary>
    private Task AdjustAsync(TodayGoalViewModel? item, int amount, string? note = null, bool panel = false)
    {
        item?.ShowExpected(amount);
        return RunAsync(item, id => checkins.AdjustAsync(id, amount, note), panel);
    }

    private async Task RunCoreAsync(Func<Task> action, TodayGoalViewModel? panelItem)
    {
        ErrorMessage = null;
        string? error = null;
        var keepPanel = false;
        var missedChange = false;
        Interlocked.Increment(ref _ownWrites);
        try
        {
            await action();
        }
        catch (GoalValidationException ex) when (panelItem is not null)
        {
            panelItem.PanelError = ex.Errors[0].Message;
            panelItem.ShowSaved();
            keepPanel = true;
        }
        catch (GoalValidationException ex)
        {
            error = ex.Errors[0].Message;
        }
        catch (GoalStateException ex)
        {
            error = ex.Message;
        }
        catch (GoalNotFoundException)
        {
            error = "Esta meta não existe mais.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = "Não foi possível registrar.";
        }
        finally
        {
            missedChange = EndOwnWrite();
        }
        // Sem recarga o painel fica aberto com o erro; só um aviso de fora chegado durante a ação recarrega mesmo assim.
        if (keepPanel && !missedChange)
            return;
        await LoadCommand.ExecuteAsync(null);
        ErrorMessage ??= error;
    }

    /// <summary>Fim de uma escrita da própria página: diz se um aviso de fora chegou enquanto ela corria.</summary>
    private bool EndOwnWrite() =>
        Interlocked.Decrement(ref _ownWrites) == 0 && Interlocked.Exchange(ref _missedChange, 0) == 1;

    // ---- Detalhes da meta (specs/Descricao_e_etapas_v1.md §4.7) ----

    /// <summary>Detalhes abertos (janela no desktop, folha no celular); nulo quando fechados.</summary>
    [ObservableProperty] public partial GoalDetailsViewModel? Details { get; set; }

    /// <summary>Página da meta aberta pelo "Editar meta" dos detalhes; salvar ou cancelar volta para Hoje.</summary>
    [ObservableProperty] public partial GoalEditViewModel? Editor { get; set; }

    /// <summary>Toque no cartão: toda meta abre os detalhes, com ou sem descrição e etapas.</summary>
    [RelayCommand]
    private void OpenDetails(TodayGoalViewModel? item)
    {
        if (item is not null)
            Details = new GoalDetailsViewModel(item, (step, isChecked) => SaveStepAsync(item.Goal.Id, step, isChecked));
    }

    [RelayCommand]
    private void CloseDetails() => Details = null;

    private bool CanEditFromDetails => tags is not null;

    /// <summary>"Editar meta": fecha os detalhes e abre a página da meta; meta com registros abre com a medida travada.</summary>
    [RelayCommand(CanExecute = nameof(CanEditFromDetails))]
    private async Task EditFromDetailsAsync()
    {
        if (Details is not { } details || tags is null)
            return;
        var goal = details.Card.Goal;
        Details = null;
        ErrorMessage = null;
        try
        {
            var locked = await goals.HasRecordsAsync(goal.Id);
            Editor = new GoalEditViewModel(goals, tags, goal, locked, CloseEditor, navigator: navigator)
            {
                BackText = "← Hoje",
                ReturnTo = typeof(TodayPageViewModel),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao abrir a meta pelos detalhes: {TraceText.Types(ex)}");
            ErrorMessage = "Não foi possível abrir a meta.";
        }
    }

    private void CloseEditor(bool saved)
    {
        Editor = null;
        LoadCommand.Execute(null);
    }

    /// <summary>Voltar do sistema: cancela a página da meta; senão, fecha os detalhes.</summary>
    public override bool TryGoBack()
    {
        if (Editor is not null)
        {
            CloseEditor(saved: false);
            return true;
        }
        if (Details is null)
            return false;
        Details = null;
        return true;
    }

    /// <summary>
    /// Grava a marca da etapa como escrita da própria página e recarrega. A falha não vai para a faixa da página:
    /// volta para os detalhes, que desfazem a marca e mostram o aviso deles.
    /// </summary>
    private async Task SaveStepAsync(Guid goalId, Guid stepId, bool isChecked)
    {
        if (steps is null)
            throw new InvalidOperationException("Sem o serviço das etapas.");
        Interlocked.Increment(ref _ownWrites);
        try
        {
            await steps.SetAsync(goalId, stepId, isChecked);
        }
        catch
        {
            // Sem recarga a tela continua a de antes; só um aviso de fora chegado durante a gravação recarrega mesmo assim.
            if (EndOwnWrite())
                await LoadCommand.ExecuteAsync(null);
            throw;
        }
        EndOwnWrite();
        await LoadCommand.ExecuteAsync(null);
    }

    /// <summary>Os detalhes acompanham a recarga com o cartão novo da mesma meta; a meta que saiu de Hoje os fecha.</summary>
    private void RefreshDetails()
    {
        if (Details is not { } details)
            return;
        if (Goals.FirstOrDefault(g => g.Goal.Id == details.Card.Goal.Id) is { } card)
            details.Refresh(card);
        else
            Details = null;
    }

    private void Tick()
    {
        foreach (var item in Goals)
            item.UpdateElapsed();
        UpdateOffscreenText();
    }

    /// <summary>
    /// A faixa do cronômetro aparece quando nenhum cartão à vista mostra o cronômetro: a meta não está na lista de hoje,
    /// o cartão está na outra vista ou o filtro de tags o esconde.
    /// </summary>
    private void RefreshOffscreenTimer()
    {
        _offscreenTimer = Goals.Any(g => g.IsShown && !g.HasNoTimer) ? null : _activeTimer;
        HasOffscreenTimer = _offscreenTimer is not null;
        IsOffscreenTimerRunning = _offscreenTimer is { StoppedAt: null };
        UpdateOffscreenText();
    }

    private void UpdateOffscreenText() => OffscreenTimerText = _offscreenTimer switch
    {
        null => null,
        { StoppedAt: null } t => $"Cronômetro rodando em \"{_offscreenTitle}\" · {GoalFormatting.Elapsed(time.GetUtcNow() - t.StartedAt)}",
        var t => $"Cronômetro parado em \"{_offscreenTitle}\" · {GoalFormatting.Duration(TimerService.Seconds(t, time.GetUtcNow()))}",
    };

    private void OnUi(Action action)
    {
        if (_ui is null)
            action();
        else
            _ui.Post(_ => action(), null);
    }

    /// <summary>
    /// Monta o carrossel: uma posição por meta, a mais próxima primeiro. Fica na meta mostrada enquanto ela está na
    /// lista; se saiu, volta à primeira. A bolinha do sino e o "em X min" só olham o disparo de hoje.
    /// </summary>
    private void UpdateNextNotification()
    {
        var now = time.GetUtcNow();
        var today = Today();
        var list = _upcoming.Where(u => u.At > now).OrderBy(u => u.At).ToList();
        _shownList = list;
        var index = _shownNotificationGoal is { } shown ? list.FindIndex(u => u.Goal.Id == shown) : 0;
        if (index < 0)
        {
            index = 0;
            _shownNotificationGoal = null;
        }
        var current = list.Count > 0 ? list[index] : null;
        var isToday = current is not null && DateOnly.FromDateTime(Local(current.At)) == today;
        NextNotificationTitle = current?.Goal.Title;
        NextNotificationWhen = current is null ? null : WhenText(Local(current.At), today);
        NextNotificationIn = isToday ? RelativeIn(current!.At - now) : null;
        var items = list.Select(u => new NotificationItem(u.Goal.Title, WhenText(Local(u.At), today))).ToList();
        if (!Notifications.SequenceEqual(items))
            Notifications = items;
        var ins = list.Where(u => DateOnly.FromDateTime(Local(u.At)) == today).Select(u => RelativeIn(u.At - now)).Distinct().ToList();
        if (!NotificationInTexts.SequenceEqual(ins))
            NotificationInTexts = ins;
        var many = list.Count > 1 && !IsPaused;
        HasManyNotifications = many;
        NotificationPositionText = many ? $"{index + 1} de {list.Count}" : null;
        CanShowPreviousNotification = many && index > 0;
        CanShowNextNotification = many && index < list.Count - 1;
        HasReminderToday = list.Count > 0 && DateOnly.FromDateTime(Local(list[0].At)) == today;
    }

    [RelayCommand(CanExecute = nameof(CanShowPreviousNotification))]
    private void ShowPreviousNotification() => MoveNotification(-1);

    [RelayCommand(CanExecute = nameof(CanShowNextNotification))]
    private void ShowNextNotification() => MoveNotification(1);

    private void MoveNotification(int step)
    {
        var list = _shownList;
        if (list.Count > 0)
        {
            var current = _shownNotificationGoal is { } shown ? list.FindIndex(u => u.Goal.Id == shown) : 0;
            var target = Math.Clamp(Math.Max(current, 0) + step, 0, list.Count - 1);
            _shownNotificationGoal = target == 0 ? null : list[target].Goal.Id;
        }
        UpdateNextNotification();
    }

    private DateTime Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).DateTime;

    private DateOnly Today() => DateOnly.FromDateTime(Local(time.GetUtcNow()));

    /// <summary>
    /// Quando cai um lembrete, pelo dia local: "Hoje às 11:34", "Amanhã às 08:00", o dia da semana até 6 dias à frente
    /// ("Sábado às 08:00") e, depois, a data ("11 de novembro às 08:00").
    /// </summary>
    public static string WhenText(DateTime local, DateOnly today)
    {
        var days = DateOnly.FromDateTime(local).DayNumber - today.DayNumber;
        var day = days switch
        {
            0 => "Hoje",
            1 => "Amanhã",
            < 7 => Capitalize(local.ToString("dddd", PtBr)),
            _ => local.ToString("d 'de' MMMM", PtBr),
        };
        return $"{day} às {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    private static string Capitalize(string text) => string.Concat(text[..1].ToUpper(PtBr), text[1..]);

    /// <summary>Quanto falta, como no cartão da próxima notificação: "agora", "em 11 min", "em 1 h", "em 1 h 15 min".</summary>
    public static string RelativeIn(TimeSpan span)
    {
        var minutes = (int)Math.Ceiling(span.TotalMinutes);
        if (span < TimeSpan.FromMinutes(1))
            return "agora";
        var (h, m) = (minutes / 60, minutes % 60);
        return h == 0 ? $"em {m} min" : m == 0 ? $"em {h} h" : $"em {h} h {m} min";
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static string LongDate(DateTimeOffset local)
    {
        return Capitalize(local.ToString("dddd, d 'de' MMMM", PtBr));
    }

    // ---- Partida entre as vistas (spec Concluídas no Hoje §4, "A animação") ----

    /// <summary>Meta saindo de uma vista: a de origem, quando começou e o temporizador da próxima fase.</summary>
    private sealed record Departure(bool FromCompleted, DateTimeOffset Start, Countdown Countdown);

    /// <summary>
    /// Compara a vista de cada meta com a da carga anterior. Cartão visível que muda de vista começa a partida; o que
    /// volta à vista de origem antes do fim cancela a dela, sem pulso. Devolve os que mudaram de vista sem estarem à
    /// vista: os que chegarem à vista aberta entram crescendo, depois do filtro. Sem <paramref name="animate"/> (a carga
    /// ao voltar à página), só registra a vista de cada meta. Cartão com cronômetro ligado fica na vista em que estava
    /// (a de origem, se estava saindo, o que cancela a partida); sem vista anterior, em "Em andamento".
    /// </summary>
    private List<TodayGoalViewModel> TrackViews(HashSet<Guid> shownBefore, bool animate)
    {
        var arriving = new List<TodayGoalViewModel>();
        var ids = Goals.Select(g => g.Goal.Id).ToHashSet();
        foreach (var gone in _departures.Keys.Where(id => !animate || !ids.Contains(id)).ToList())
            StopDeparture(gone);
        foreach (var card in Goals)
        {
            var id = card.Goal.Id;
            if (!card.HasNoTimer)
                card.InCompleted = _departures.TryGetValue(id, out var leaving) ? leaving.FromCompleted
                    : _views.GetValueOrDefault(id);
            if (_departures.TryGetValue(id, out var departure))
            {
                if (departure.FromCompleted == card.InCompleted)
                    StopDeparture(id);
            }
            else if (animate && _views.TryGetValue(id, out var before) && before != card.InCompleted)
            {
                if (shownBefore.Contains(id))
                    StartDeparture(id, before);
                else
                    arriving.Add(card);
            }
            ApplyDeparture(card);
        }
        _views.Clear();
        foreach (var card in Goals)
            _views[card.Goal.Id] = card.InCompleted;
        return arriving;
    }

    private void StartDeparture(Guid id, bool fromCompleted)
    {
        var departure = new Departure(fromCompleted, time.GetUtcNow(), NewCountdown(() => StepDeparture(id)));
        _departures[id] = departure;
        departure.Countdown.Start(TodayListMotion.BarFill + TodayListMotion.Hold);
    }

    private void StopDeparture(Guid id)
    {
        if (_departures.Remove(id, out var departure))
            departure.Countdown.Stop();
    }

    /// <summary>
    /// Passa a partida para a fase do relógio: fechando, depois de barra e pausa; no fim, o cartão vai para a outra
    /// vista, as contagens mudam e o quadro de destino pulsa.
    /// </summary>
    private void StepDeparture(Guid id)
    {
        if (!_departures.TryGetValue(id, out var departure))
            return;
        var elapsed = time.GetUtcNow() - departure.Start;
        var untilCollapse = TodayListMotion.BarFill + TodayListMotion.Hold;
        // O próximo marco pelo relógio: um disparo adiantado não pula a fase de fechar.
        var next = elapsed < untilCollapse ? untilCollapse - elapsed : TodayListMotion.Departure - elapsed;
        if (next > TimeSpan.Zero)
            departure.Countdown.Start(next);
        else
            _departures.Remove(id);
        foreach (var card in Goals.Where(g => g.Goal.Id == id))
            ApplyDeparture(card);
        if (next > TimeSpan.Zero)
            return;
        RefreshViews();
        Pulse(!departure.FromCompleted);
    }

    /// <summary>A fase da partida no cartão (o novo, depois de uma recarga), ou o cartão na vista dele.</summary>
    private void ApplyDeparture(TodayGoalViewModel card)
    {
        if (_departures.TryGetValue(card.Goal.Id, out var departure))
        {
            var collapsed = time.GetUtcNow() - departure.Start - (TodayListMotion.BarFill + TodayListMotion.Hold);
            card.ShowsInCompleted = departure.FromCompleted;
            card.IsLeaving = true;
            card.IsCollapsing = collapsed >= TimeSpan.Zero;
            // Depois da fase: a View lê o quanto já fechou quando o cartão (talvez recriado) entra em "fechando".
            card.CollapseElapsed = card.IsCollapsing ? collapsed : TimeSpan.Zero;
        }
        else
        {
            card.ShowsInCompleted = card.InCompleted;
            card.IsLeaving = card.IsCollapsing = false;
            card.CollapseElapsed = TimeSpan.Zero;
        }
    }

    /// <summary>Cartões que chegaram à vista aberta vindos da outra: entram crescendo, e o quadro dela pulsa.</summary>
    private void Enter(List<TodayGoalViewModel> arrived)
    {
        if (arrived.Count == 0)
            return;
        foreach (var card in arrived)
            card.IsEntering = true;
        // A entrada vale só para a chegada: depois dela, uma recarga ou um novo modelo do cartão não a repetem.
        (_entering ??= NewCountdown(() =>
        {
            foreach (var card in Goals)
                card.IsEntering = false;
        })).Start(TodayListMotion.Collapse);
        Pulse(ShowCompleted);
    }

    /// <summary>Pulsa o quadro da vista; um pulso no meio de outro recomeça.</summary>
    private void Pulse(bool completed)
    {
        if (completed)
        {
            IsCompletedTilePulsing = false;
            IsCompletedTilePulsing = true;
            (_completedPulse ??= NewCountdown(() => IsCompletedTilePulsing = false)).Start(TodayListMotion.Pulse);
        }
        else
        {
            IsInProgressTilePulsing = false;
            IsInProgressTilePulsing = true;
            (_inProgressPulse ??= NewCountdown(() => IsInProgressTilePulsing = false)).Start(TodayListMotion.Pulse);
        }
    }

    /// <summary>Troca de vista ou saída da página: as partidas terminam na hora, sem animação nem pulso.</summary>
    private void EndMotion()
    {
        var departing = _departures.Count > 0;
        foreach (var departure in _departures.Values)
            departure.Countdown.Stop();
        _departures.Clear();
        _entering?.Stop();
        _inProgressPulse?.Stop();
        _completedPulse?.Stop();
        IsInProgressTilePulsing = IsCompletedTilePulsing = false;
        foreach (var card in Goals)
        {
            ApplyDeparture(card);
            card.IsEntering = false;
        }
        if (departing)
            RefreshViews();
    }

    /// <summary>Reaplica filtro, contagens e aviso de vista vazia depois que um cartão mudou de vista.</summary>
    private void RefreshViews()
    {
        Filter.Apply();
        CountViews();
        RefreshViewEmpty();
    }

    /// <summary>
    /// As contagens seguem os cartões de cada vista (cronômetro ligado conta na vista em que o cartão está; o que está
    /// saindo, na vista de onde sai), não o snapshot da semana.
    /// </summary>
    private void CountViews() =>
        (InProgress, Completed) = (Goals.Count(g => !g.ShowsInCompleted), Goals.Count(g => g.ShowsInCompleted));

    private Countdown NewCountdown(Action done) => new(time, OnUi, done);

    /// <summary>
    /// Temporizador de um disparo que pode recomeçar, com o fim na thread da interface. O disparo que já estava a caminho
    /// quando ele recomeçou ou parou não conta.
    /// </summary>
    private sealed class Countdown(TimeProvider time, Action<Action> onUi, Action done)
    {
        private ITimer? _timer;
        private int _run;

        public void Start(TimeSpan due)
        {
            Stop();
            var run = _run;
            _timer = time.CreateTimer(_ => onUi(() =>
            {
                if (run != _run)
                    return;
                Stop();
                done();
            }), null, due, Timeout.InfiniteTimeSpan);
        }

        public void Stop()
        {
            _run++;
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void StopTicker()
    {
        _ticker?.Dispose();
        _ticker = null;
    }
}

/// <summary>A faixa de sincronização do Hoje: escondida, "Sincronizando…" ou o aviso de falha.</summary>
public enum TodaySyncBanner { Hidden, Syncing, Failed }

/// <summary>Barra de um dia em "Esta semana": rótulo ("Seg"), altura em px e se é hoje.</summary>
public sealed record TodayWeekBarViewModel(string Label, double BarHeight, bool IsToday);
