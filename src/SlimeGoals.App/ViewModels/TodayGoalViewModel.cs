using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SlimeGoals.App.Goals;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Um cartão da tela Hoje: progresso do período, painel de valor (quantidade e tempo) e cronômetro (tempo).
/// Estado puro; os comandos ficam no <see cref="TodayPageViewModel"/>, que recebe o cartão como parâmetro.
/// </summary>
public sealed partial class TodayGoalViewModel : ObservableObject
{
    private readonly ActiveTimer? _timer;
    private readonly TimeProvider _time;

    public TodayGoalViewModel(GoalProgress progress, ActiveTimer? timer, TimeProvider time,
        IReadOnlyList<Checkin>? todayCheckins = null, IReadOnlyDictionary<string, GoalColor>? tagColors = null,
        IReadOnlySet<Guid>? checkedSteps = null)
    {
        Goal = progress.Goal;
        CheckedSteps = checkedSteps ?? new HashSet<Guid>();
        StepsDone = Goal.Steps.Count(s => CheckedSteps.Contains(s.Id));
        StepsText = HasSteps
            ? $"{StepsDone} de {Goal.Steps.Count} {(Goal.Steps.Count == 1 ? "etapa" : "etapas")}"
            : null;
        // Tag que só existe como ligação (ainda não chegou) fica em Purple.
        Tags = [.. Goal.Tags.Select(n => new TagChipViewModel(n,
            tagColors is not null && tagColors.TryGetValue(n, out var c) ? c : GoalColor.Purple))];
        _saved = progress;
        ProgressText = GoalFormatting.Progress(progress);
        Fraction = FractionOf(progress);
        IsMet = progress.IsMet;
        // Só meta de tempo mostra cronômetro no cartão; qualquer outro caso vai para a faixa da página.
        _timer = timer?.GoalId == Goal.Id && Goal.Measure == Measure.Duration ? timer : null;
        _time = time;
        Elapsed = "";
        if (_timer is { StoppedAt: not null })
        {
            (StoppedHoursInput, StoppedMinutesInput, StoppedSecondsInput) =
                DurationFields.Split(TimerService.Seconds(_timer, time.GetUtcNow()));
            PanelNote = _timer.Task; // a tarefa vira a nota do registro, e a pessoa pode editar
        }
        TaskInput = TimerTask;
        InCompleted = IsMet && HasNoTimer;
        ShowsInCompleted = InCompleted;
        var records = IsDuration ? todayCheckins ?? [] : [];
        HasChunks = records.Count > 0;
        ChunksHeader = $"Hoje · {GoalFormatting.Duration(Math.Max(0, records.Sum(c => c.Amount)))}";
        if (IsTimerRunning)
            _runningChunk = TodayChunkViewModel.Running(Goal.Id, _timer!.Task);
        Chunks = [.. _runningChunk is null ? [] : new[] { _runningChunk }, .. records.Select(TodayChunkViewModel.Of)];
        UpdateElapsed();
    }

    private readonly TodayChunkViewModel? _runningChunk;
    private readonly GoalProgress _saved;

    // ---- Trechos de hoje (specs/Tarefas_no_cronometro_v1.md §7.2) ----
    /// <summary>Registros do dia, do mais recente para o mais antigo; com o cronômetro rodando, o trecho dele vem antes.</summary>
    public IReadOnlyList<TodayChunkViewModel> Chunks { get; }
    /// <summary>Só meta de tempo com algum registro hoje.</summary>
    public bool HasChunks { get; }
    /// <summary>Soma só dos registros gravados, limitada a 0; o trecho em andamento fica de fora.</summary>
    public string ChunksHeader { get; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRowPanels))]
    public partial bool IsChunksOpen { get; set; }

    public Goal Goal { get; }

    /// <summary>Chips pequenos abaixo da barra de progresso.</summary>
    public IReadOnlyList<TagChipViewModel> Tags { get; }
    public bool HasTags => Tags.Count > 0;

    /// <summary>Na linha do desktop, só a primeira tag aparece (decisão 18); as outras viram "+N".</summary>
    public TagChipViewModel? PrimaryTag => Tags.Count > 0 ? Tags[0] : null;
    public string? MoreTagsText => Tags.Count > 1 ? $"+{Tags.Count - 1}" : null;
    public bool HasMoreTags => Tags.Count > 1;
    public string TagsText => string.Join(", ", Tags.Select(t => t.DisplayName));

    // ---- Descrição e etapas (specs/Descricao_e_etapas_v1.md §4.6) ----
    /// <summary>Etapas marcadas no período atual (dia ou semana); as de outro período não entram.</summary>
    public IReadOnlySet<Guid> CheckedSteps { get; }
    public bool HasSteps => Goal.Steps.Count > 0;
    public int StepsDone { get; }

    /// <summary>Indicador do cartão: "1 de 3 etapas" ("0 de 1 etapa"); nulo sem etapas.</summary>
    public string? StepsText { get; }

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
    [ObservableProperty] public partial string ProgressText { get; private set; }
    [ObservableProperty] public partial double Fraction { get; private set; }
    public bool IsMet { get; }

    /// <summary>
    /// Mostra no texto e na barra o total que um ajuste de <paramref name="amount"/> vai deixar, antes de a gravação e a
    /// recarga do dia terminarem: a barra anda no toque. A recarga troca o cartão pelo gravado; quem chama devolve o valor
    /// gravado com <see cref="ShowSaved"/> se não houver recarga. Um ajuste que o serviço vai recusar (abaixo de zero,
    /// conclusão acima de 1) não mexe em nada. O selo "concluída" e a partida para a outra vista esperam a recarga.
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

    [ObservableProperty] public partial string Elapsed { get; set; }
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
