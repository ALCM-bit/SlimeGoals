using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SlimeGoals.App.Goals;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// O que a pessoa digitava no campo da tarefa do cronômetro, guardado através de uma recarga: o texto e se estava
/// trocando de tarefa (⇄).
/// </summary>
public sealed record TaskDraft(string? Input, bool IsSwitching);

/// <summary>
/// Um cartão da tela Hoje: progresso do período, painel de valor (quantidade e tempo) e cronômetro (tempo).
/// Estado puro; os comandos ficam no <see cref="TodayPageViewModel"/>, que recebe o cartão como parâmetro.
/// </summary>
public sealed partial class TodayGoalViewModel : ObservableObject
{
    private readonly TimeProvider _time;
    private ActiveTimer? _timer;
    private GoalProgress _saved;
    private TodayChunkViewModel? _runningChunk;
    private IReadOnlyList<Checkin> _records = [];

    public TodayGoalViewModel(GoalProgress progress, ActiveTimer? timer, TimeProvider time,
        IReadOnlyList<Checkin>? todayCheckins = null, IReadOnlyDictionary<string, GoalColor>? tagColors = null,
        IReadOnlySet<Guid>? checkedSteps = null)
    {
        _time = time;
        _saved = progress;
        Goal = progress.Goal;
        Update(progress, timer, todayCheckins, tagColors, checkedSteps);
    }

    /// <summary>
    /// Põe no cartão o que a recarga leu, como num cartão novo da mesma meta. A página reaproveita o cartão em vez de
    /// criar outro, para a tela só trocar os valores: refazer o template de todos os cartões a cada marcação travava a
    /// interface no celular por quase todo o tempo da barra. O painel de valor e a edição da tarefa voltam ao começo,
    /// salvo o rascunho da tarefa que a página passa em <paramref name="taskDraft"/>. Ficam com a página: trechos
    /// abertos, vista, partida, entrada, filtro, próximo lembrete e se o cronômetro pode começar.
    /// </summary>
    public void Update(GoalProgress progress, ActiveTimer? timer, IReadOnlyList<Checkin>? todayCheckins = null,
        IReadOnlyDictionary<string, GoalColor>? tagColors = null, IReadOnlySet<Guid>? checkedSteps = null,
        TaskDraft? taskDraft = null)
    {
        Goal = progress.Goal;
        CheckedSteps = checkedSteps ?? new HashSet<Guid>();
        StepsDone = Goal.Steps.Count(s => CheckedSteps.Contains(s.Id));
        StepsText = HasSteps
            ? $"{StepsDone} de {Goal.Steps.Count} {(Goal.Steps.Count == 1 ? "etapa" : "etapas")}"
            : null;
        // Tag que só existe como ligação (ainda não chegou) fica em Purple. Sem mudança, os chips ficam os mesmos.
        var tags = Goal.Tags.Select(n => new TagChipViewModel(n,
            tagColors is not null && tagColors.TryGetValue(n, out var c) ? c : GoalColor.Purple)).ToList();
        if (!Tags.Select(t => (t.Name, t.Color)).SequenceEqual(tags.Select(t => (t.Name, t.Color))))
            Tags = tags;
        _saved = progress;
        Show(progress);
        IsMet = progress.IsMet;

        // Só meta de tempo mostra cronômetro no cartão; qualquer outro caso vai para a faixa da página.
        var mine = timer?.GoalId == Goal.Id && Goal.Measure == Measure.Duration ? timer : null;
        if (mine != _timer)
        {
            _timer = mine;
            foreach (var name in TimerProperties)
                OnPropertyChanged(name);
        }
        ResetPanel(open: false);
        if (_timer is { StoppedAt: not null })
        {
            (StoppedHoursInput, StoppedMinutesInput, StoppedSecondsInput) =
                DurationFields.Split(TimerService.Seconds(_timer, _time.GetUtcNow()));
            PanelNote = _timer.Task; // a tarefa vira a nota do registro, e a pessoa pode editar
        }
        else
            StoppedHoursInput = StoppedMinutesInput = StoppedSecondsInput = null;
        if (IsTimerRunning && taskDraft is { } draft)
        {
            TaskInput = draft.Input;
            IsSwitchingTask = draft.IsSwitching;
            // Com nome gravado, o rascunho só fica à vista no modo de edição.
            IsEditingTask = !draft.IsSwitching && TimerTask is not null;
        }
        else
        {
            TaskInput = TimerTask;
            IsSwitchingTask = IsEditingTask = false;
        }
        if (!IsTimerRunning)
            TaskSuggestions = [];
        InCompleted = IsMet && HasNoTimer;
        ShowsInCompleted = InCompleted;

        var records = IsDuration ? todayCheckins ?? [] : [];
        HasChunks = records.Count > 0;
        ChunksHeader = $"Hoje · {GoalFormatting.Duration(Math.Max(0, records.Sum(c => c.Amount)))}";
        var runningTask = IsTimerRunning ? _timer!.Task : null;
        // Os mesmos registros e o mesmo trecho em andamento: a lista fica, com um editor aberto do jeito que estava.
        if (!records.SequenceEqual(_records) || IsTimerRunning != (_runningChunk is not null)
            || (_runningChunk is not null && _runningChunk.Note != runningTask))
        {
            _runningChunk = IsTimerRunning ? TodayChunkViewModel.Running(Goal.Id, runningTask) : null;
            Chunks = [.. _runningChunk is null ? [] : new[] { _runningChunk }, .. records.Select(TodayChunkViewModel.Of)];
        }
        _records = records;
        if (!IsTimerRunning && !IsTimerStopped)
            Elapsed = "";
        UpdateElapsed();
    }

    /// <summary>O que depende do cronômetro do cartão: muda junto quando ele começa, para, troca de tarefa ou sai.</summary>
    private static readonly string[] TimerProperties =
    [
        nameof(IsTimerRunning), nameof(IsTimerStopped), nameof(HasNoTimer), nameof(StoppedText), nameof(TimerTask),
        nameof(HasTaskDraft), nameof(ShowsTaskLabel), nameof(ShowsTaskField), nameof(ShowsConfirmTask), nameof(TaskLabel),
        nameof(ShowsRowPanels),
    ];

    // ---- Trechos de hoje (specs/Tarefas_no_cronometro_v1.md §7.2) ----
    /// <summary>Registros do dia, do mais recente para o mais antigo; com o cronômetro rodando, o trecho dele vem antes.</summary>
    [ObservableProperty] public partial IReadOnlyList<TodayChunkViewModel> Chunks { get; private set; } = [];
    /// <summary>Só meta de tempo com algum registro hoje.</summary>
    [ObservableProperty] public partial bool HasChunks { get; private set; }
    /// <summary>Soma só dos registros gravados, limitada a 0; o trecho em andamento fica de fora.</summary>
    [ObservableProperty] public partial string ChunksHeader { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRowPanels))]
    public partial bool IsChunksOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IconKey), nameof(Color), nameof(IsCompletion), nameof(IsQuantity),
        nameof(IsDuration), nameof(HasSteps), nameof(HasDescriptionOnly), nameof(ShowsInfoLine))]
    public partial Goal Goal { get; private set; }

    /// <summary>Chips pequenos abaixo da barra de progresso.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTags), nameof(PrimaryTag), nameof(MoreTagsText), nameof(HasMoreTags),
        nameof(TagsText), nameof(ShowsInfoLine))]
    public partial IReadOnlyList<TagChipViewModel> Tags { get; private set; } = [];
    public bool HasTags => Tags.Count > 0;

    /// <summary>Na linha do desktop, só a primeira tag aparece (decisão 18); as outras viram "+N".</summary>
    public TagChipViewModel? PrimaryTag => Tags.Count > 0 ? Tags[0] : null;
    public string? MoreTagsText => Tags.Count > 1 ? $"+{Tags.Count - 1}" : null;
    public bool HasMoreTags => Tags.Count > 1;
    public string TagsText => string.Join(", ", Tags.Select(t => t.DisplayName));

    // ---- Descrição e etapas (specs/Descricao_e_etapas_v1.md §4.6) ----
    /// <summary>Etapas marcadas no período atual (dia ou semana); as de outro período não entram.</summary>
    [ObservableProperty] public partial IReadOnlySet<Guid> CheckedSteps { get; private set; } = new HashSet<Guid>();
    public bool HasSteps => Goal.Steps.Count > 0;
    [ObservableProperty] public partial int StepsDone { get; private set; }

    /// <summary>Indicador do cartão: "1 de 3 etapas" ("0 de 1 etapa"); nulo sem etapas.</summary>
    [ObservableProperty] public partial string? StepsText { get; private set; }

    /// <summary>Meta só com descrição: o indicador é a nota "Descrição".</summary>
    public bool HasDescriptionOnly => !HasSteps && !string.IsNullOrWhiteSpace(Goal.Description);

    /// <summary>A linha das tags aparece com chips ou com o indicador; sem nenhum dos dois, some.</summary>
    public bool ShowsInfoLine => HasTags || HasSteps || HasDescriptionOnly;

    /// <summary>Hora local ("15:00") do próximo lembrete de hoje; nulo se não há (cumprida, pausada, fora da janela).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNextReminder))]
    public partial string? NextReminder { get; set; }
    public bool HasNextReminder => NextReminder is not null;

    /// <summary>false quando o filtro de tags do Hoje esconde o cartão.</summary>
    [ObservableProperty] public partial bool IsShown { get; set; } = true;
    public string Title => Goal.Title;
    public string IconKey => Goal.Icon;
    public GoalColor Color => Goal.Color;
    public bool IsCompletion => Goal.Measure == Measure.Completion;
    public bool IsQuantity => Goal.Measure == Measure.Quantity;
    public bool IsDuration => Goal.Measure == Measure.Duration;
    [ObservableProperty] public partial string ProgressText { get; private set; } = "";
    [ObservableProperty] public partial double Fraction { get; private set; }
    [ObservableProperty] public partial bool IsMet { get; private set; }

    /// <summary>
    /// Mostra no texto e na barra o total que um ajuste de <paramref name="amount"/> vai deixar, antes de a gravação e a
    /// recarga do dia terminarem: a barra anda no toque. A recarga atualiza o cartão com o gravado; quem chama devolve o
    /// valor gravado com <see cref="ShowSaved"/> se não houver recarga. Um ajuste que o serviço vai recusar (abaixo de
    /// zero, conclusão acima de 1) não mexe em nada. O selo "concluída" e a partida para a outra vista esperam a recarga.
    /// </summary>
    public void ShowExpected(int amount)
    {
        var done = _saved.Done + amount;
        if (done < 0 || (IsCompletion && done > 1))
            return;
        Show(_saved with { Done = done, IsMet = done >= Goal.Target });
    }

    /// <summary>Volta o texto e a barra ao progresso gravado.</summary>
    public void ShowSaved() => Show(_saved);

    private void Show(GoalProgress progress)
    {
        ProgressText = GoalFormatting.Progress(progress);
        Fraction = FractionOf(progress);
    }

    private double FractionOf(GoalProgress progress) => Math.Clamp((double)progress.Done / Goal.Target, 0, 1);

    /// <summary>
    /// O cartão pertence à vista "Concluídas". Sem cronômetro, quando a meta está cumprida (mais quantidade que a meta
    /// continua concluída). Com o cronômetro dele ligado, rodando ou parado à espera de decisão, a página mantém a vista
    /// em que o cartão estava, para o controle não sumir da mão; sem vista anterior, "Em andamento" (o valor inicial).
    /// </summary>
    public bool InCompleted { get; set; }

    // ---- Partida entre as vistas (spec Concluídas no Hoje §4, "A animação") ----
    /// <summary>
    /// A vista em que o cartão aparece e é contado: a dele (<see cref="InCompleted"/>) ou, durante a partida, a de onde
    /// ele está saindo. Quem decide é a página, pela partida guardada pelo id da meta; o filtro e as contagens leem daqui.
    /// </summary>
    public bool ShowsInCompleted { get; set; }

    /// <summary>O cartão continua visível na vista de onde está saindo (barra, pausa e fechamento).</summary>
    [ObservableProperty] public partial bool IsLeaving { get; set; }

    /// <summary>Última fase da partida: a View esmaece o cartão e fecha a altura dele.</summary>
    [ObservableProperty] public partial bool IsCollapsing { get; set; }

    /// <summary>
    /// Quanto do fechamento já tinha passado quando o cartão recebeu a fase (zero no começo do fechamento). Um cartão
    /// recriado por uma recarga no meio do fechamento continua dele, em vez de fechar de uma vez.
    /// </summary>
    [ObservableProperty] public partial TimeSpan CollapseElapsed { get; set; }

    /// <summary>O cartão chegou à vista aberta vindo da outra e entra crescendo.</summary>
    [ObservableProperty] public partial bool IsEntering { get; set; }

    // ---- Painel de valor (só tempo; a quantidade usa só −/+) ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRowPanels))]
    public partial bool IsPanelOpen { get; set; }

    /// <summary>
    /// Painéis abaixo da linha do desktop (decisão 18): abrem com o "⋯" (lançar tempo, com a faixa dos trechos), com
    /// os trechos abertos ou com o cronômetro parado. O cartão do celular mostra a faixa dos trechos sempre.
    /// </summary>
    public bool ShowsRowPanels => IsPanelOpen || IsChunksOpen || IsTimerStopped;
    /// <summary>false = Adicionar; true = Remover.</summary>
    [ObservableProperty] public partial bool PanelRemoves { get; set; }
    [ObservableProperty] public partial decimal? PanelHoursInput { get; set; }
    [ObservableProperty] public partial decimal? PanelMinutesInput { get; set; }
    [ObservableProperty] public partial string? PanelNote { get; set; }
    [ObservableProperty] public partial string? PanelError { get; set; }

    public bool PanelAdds { get => !PanelRemoves; set => PanelRemoves = !value; }
    partial void OnPanelRemovesChanged(bool value) => OnPropertyChanged(nameof(PanelAdds));

    /// <summary>Abre (só em meta de tempo) ou fecha o painel, limpo.</summary>
    public void ResetPanel(bool open)
    {
        open &= IsDuration;
        PanelRemoves = false;
        PanelHoursInput = PanelMinutesInput = null;
        PanelNote = PanelError = null;
        IsPanelOpen = open;
    }

    /// <summary>Segundos do painel (com sinal), ou null se nada foi digitado.</summary>
    public int? PanelAmount()
    {
        if (PanelHoursInput is null && PanelMinutesInput is null)
            return null;
        var v = (PanelHoursInput ?? 0) * 3600 + (PanelMinutesInput ?? 0) * 60;
        var amount = (int)Math.Round(v, MidpointRounding.AwayFromZero);
        return PanelRemoves ? -amount : amount;
    }

    // ---- Cronômetro (só tempo) ----
    public bool IsTimerRunning => _timer is { StoppedAt: null };
    public bool IsTimerStopped => _timer is { StoppedAt: not null };
    public bool HasNoTimer => _timer is null;

    /// <summary>Aviso do cronômetro parado; o de outro dia diz quando parou, para não parecer de agora.</summary>
    public string StoppedText
    {
        get
        {
            const string check = "Confira o tempo antes de registrar.";
            if (_timer?.StoppedAt is not { } at)
                return "";
            var stopped = TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone);
            return stopped.Date == _time.GetLocalNow().Date
                ? $"Cronômetro parado. {check}"
                : $"Cronômetro parado em {stopped.ToString("dd/MM, HH:mm", CultureInfo.InvariantCulture)}. {check}";
        }
    }

    // ---- Tarefa do cronômetro (specs/Tarefas_no_cronometro_v1.md) ----
    public string? TimerTask => _timer?.Task;

    /// <summary>
    /// O que a pessoa está digitando no campo da tarefa difere do que está gravado (ou ela está trocando de tarefa):
    /// a tela guarda isso ao recarregar, para não apagar o texto no meio da digitação.
    /// </summary>
    public bool HasTaskDraft => IsTimerRunning && (IsSwitchingTask || IsEditingTask || NormalizeTask(TaskInput) != TimerTask);

    internal static string? NormalizeTask(string? task) => string.IsNullOrWhiteSpace(task) ? null : task.Trim();
    [ObservableProperty] public partial string? TaskInput { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTaskLabel), nameof(ShowsTaskField), nameof(ShowsConfirmTask))]
    public partial bool IsSwitchingTask { get; set; }

    /// <summary>A pessoa tocou ✎ para mudar o nome gravado: o campo volta, com ✓ e ✕.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTaskLabel), nameof(ShowsTaskField), nameof(ShowsConfirmTask))]
    public partial bool IsEditingTask { get; set; }

    /// <summary>O nome gravado aparece como texto: é a confirmação de que ele está valendo (spec §7.1).</summary>
    public bool ShowsTaskLabel => IsTimerRunning && TimerTask is not null && !IsEditingTask && !IsSwitchingTask;
    public bool ShowsTaskField => IsTimerRunning && !ShowsTaskLabel;
    public bool ShowsConfirmTask => ShowsTaskField && !IsSwitchingTask;
    public string TaskLabel => $"▸ {TimerTask}";
    [ObservableProperty] public partial IReadOnlyList<string> TaskSuggestions { get; set; } = [];

    [ObservableProperty] public partial string Elapsed { get; set; } = "";
    [ObservableProperty] public partial decimal? StoppedHoursInput { get; set; }
    [ObservableProperty] public partial decimal? StoppedMinutesInput { get; set; }
    [ObservableProperty] public partial decimal? StoppedSecondsInput { get; set; }

    /// <summary>Tempo conferido do cronômetro parado, em segundos, ou null se horas, minutos e segundos estão vazios.</summary>
    public int? StoppedAmount() => DurationFields.Seconds(StoppedHoursInput, StoppedMinutesInput, StoppedSecondsInput);
    [ObservableProperty] public partial bool CanStartTimer { get; set; }

    /// <summary>Atualiza o tempo exibido do cronômetro rodando (chamado a cada segundo pela página).</summary>
    public void UpdateElapsed()
    {
        if (_timer is not null)
            Elapsed = GoalFormatting.Elapsed((_timer.StoppedAt ?? _time.GetUtcNow()) - _timer.StartedAt);
        _runningChunk?.Text = Elapsed;
    }
}
