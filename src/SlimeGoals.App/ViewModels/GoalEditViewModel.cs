using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SlimeGoals.App.Goals;
using SlimeGoals.App.Hosting;
using SlimeGoals.Core;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Validation;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Página de criar/editar meta. Fala só com o <see cref="GoalService"/>; quem a abriu
/// recebe o resultado pelo callback <c>close(saved)</c>.
/// </summary>
public sealed partial class GoalEditViewModel : ObservableObject
{
    private const string MissingTime = "Informe o horário.";
    private const string MissingTarget = "Informe o alvo.";
    private const string MissingDuration = "Informe o tempo.";
    private const string MissingInterval = "Informe o intervalo.";

    private readonly GoalService _service;
    private readonly Goal? _existing;
    private readonly PageNavigator? _navigator;
    private readonly Action<bool> _close;
    private readonly Dictionary<string, string> _errors = [];

    /// <summary>Erros que só o serviço conhece (ex.: fim no passado). Valem até o campo mudar ou até salvar de novo.</summary>
    private readonly Dictionary<string, string> _serviceErrors = [];
    private bool _submitted;
    private bool _targetMissing;

    /// <summary>O "voltar" do cabeçalho (é o Cancelar): diz para onde volta, Metas ou a aba que abriu o editor.</summary>
    public string BackText { get; init; } = "← Metas";

    /// <summary>A página que tem este editor aberto: "Gerenciar tags" volta para ela, com o formulário como estava.</summary>
    public Type ReturnTo { get; init; } = typeof(GoalsPageViewModel);

    /// <param name="measureLocked">A meta já tem registros: a medida não pode mudar (spec §5.2).</param>
    /// <param name="initialMeasure">Medida de uma meta nova (ex.: tempo, para receber o foco de um Pomodoro).</param>
    /// <param name="navigator">Para "Gerenciar tags"; sem ele o link não aparece.</param>
    public GoalEditViewModel(GoalService service, TagService tags, Goal? existing, bool measureLocked, Action<bool> close,
        Measure? initialMeasure = null, PageNavigator? navigator = null)
    {
        _service = service;
        _navigator = navigator;
        // A meta existente relê as próprias tags a cada recarga do quadro (renomeação, junção, exclusão por sincronização).
        Tags = existing is null
            ? new TagPickerViewModel(tags, [])
            : new TagPickerViewModel(tags, existing.Tags, async ct => (await service.GetAsync(existing.Id, ct))?.Tags);
        Tags.ReloadCommand.Execute(null);
        _existing = existing;
        _close = close;
        IsMeasureLocked = measureLocked;

        Icons = GoalIcons.All.Select(IconOption.From).ToList();
        ColorChoice = new ColorChoiceViewModel(existing?.Color ?? GoalColor.Purple);
        Days =
        [
            new(WeekDays.Monday, "S", "Segunda"), new(WeekDays.Tuesday, "T", "Terça"),
            new(WeekDays.Wednesday, "Q", "Quarta"), new(WeekDays.Thursday, "Q", "Quinta"),
            new(WeekDays.Friday, "S", "Sexta"), new(WeekDays.Saturday, "S", "Sábado"),
            new(WeekDays.Sunday, "D", "Domingo"),
        ];

        var interval = existing?.ReminderEveryMinutes ?? 60;
        _reminderHours = interval / 60;
        _reminderMinutes = interval % 60;

        Title = existing?.Title ?? "";
        Recurrence = existing?.Recurrence ?? Recurrence.Daily;
        Measure = existing?.Measure ?? initialMeasure ?? Measure.Quantity;
        // Cada medida guarda o próprio alvo: trocar e voltar no formulário não perde o que foi digitado.
        Target = existing is { Measure: Measure.Quantity } ? existing.Target : 1;
        Unit = existing?.Unit ?? "vezes";
        if (existing is { Measure: Measure.Duration })
        {
            _durationHours = existing.Target / 3600;
            _durationMinutes = existing.Target % 3600 / 60;
        }
        SelectedIcon = IconOption.From(GoalIcons.Get(existing?.Icon ?? GoalIcons.DefaultKey));
        ActiveFrom = (existing?.ActiveFrom ?? new TimeOnly(8, 0)).ToTimeSpan();
        ActiveUntil = (existing?.ActiveUntil ?? new TimeOnly(20, 0)).ToTimeSpan();
        StartDate = existing?.StartDate?.ToDateTime(TimeOnly.MinValue);
        EndDate = existing?.EndDate?.ToDateTime(TimeOnly.MinValue);
        var activeDays = existing?.ActiveDays ?? WeekDays.All;
        foreach (var day in Days)
        {
            day.IsSelected = activeDays.HasFlag(day.Day);
            day.PropertyChanged += (_, _) => RevalidateIfSubmitted();
        }

        Description = existing?.Description;
        foreach (var step in existing?.Steps ?? [])
            Steps.Add(NewRow(step.Id, step.Text));
        RefreshSteps();

        PropertyChanged += OnInputChanged;
    }

    public bool IsNew => _existing is null;

    /// <summary>Id da meta nova depois de salvar; preenchido antes do <c>close(true)</c>.</summary>
    public Guid? SavedGoalId { get; private set; }

    public string PageTitle => IsNew ? "Nova meta" : "Editar meta";

    public IReadOnlyList<IconOption> Icons { get; }
    /// <summary>A paleta e a cor personalizada; a escolha só vale ao salvar.</summary>
    public ColorChoiceViewModel ColorChoice { get; }
    public IReadOnlyList<DayOption> Days { get; }

    /// <summary>O quadro de tags; os nomes marcados vão no rascunho ao salvar.</summary>
    public TagPickerViewModel Tags { get; }

    public bool CanManageTags => _navigator is not null;

    /// <summary>Abre Configurações › Tags; voltar de lá devolve a página da meta, com o formulário como estava.</summary>
    [RelayCommand(CanExecute = nameof(CanManageTags))]
    private void ManageTags() => _navigator?.ShowSettings(SettingsSection.Tags, ReturnTo);

    [ObservableProperty] public partial string Title { get; set; }

    /// <summary>A descrição (opcional); vazia ou em branco limpa a que a meta tinha.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionCounter))]
    public partial string? Description { get; set; }

    /// <summary>"n / 2000" só a partir de 1800 caracteres; conta o que a caixa limita (o texto como digitado).</summary>
    public string? DescriptionCounter =>
        Description is { Length: >= DescriptionCounterFrom } text ? $"{text.Length} / {GoalValidator.MaxDescriptionLength}" : null;

    private const int DescriptionCounterFrom = 1800;

    public string? DescriptionError => ErrorFor(nameof(GoalDraft.Description));

    /// <summary>As etapas, na ordem em que aparecem no cartão e nos detalhes.</summary>
    public ObservableCollection<StepEditItemViewModel> Steps { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddStepCommand))]
    public partial string? NewStepText { get; set; }

    [ObservableProperty] public partial string? StepsError { get; set; }

    public bool StepsLimitReached => Steps.Count >= GoalValidator.MaxSteps;

    /// <summary>Aparece com o campo e o botão desligados quando a meta chega ao limite de etapas.</summary>
    public string StepsLimitMessage => $"Até {GoalValidator.MaxSteps} etapas por meta.";

    public string StepsHint =>
        "Você marca as etapas ao tocar no cartão da meta. As marcas voltam a zero a cada " +
        (Recurrence == Recurrence.Weekly ? "semana." : "dia.");

    private bool CanAddStep() => !string.IsNullOrWhiteSpace(NewStepText) && !StepsLimitReached;

    [RelayCommand(CanExecute = nameof(CanAddStep))]
    private void AddStep()
    {
        // Id novo a cada etapa: apagar e digitar o mesmo texto não herda as marcas da etapa apagada.
        Steps.Add(NewRow(Guid.CreateVersion7(), NewStepText!.Trim()));
        NewStepText = null;
        RefreshSteps();
    }

    [RelayCommand]
    private void MoveStepUp(StepEditItemViewModel item) => MoveStep(item, -1);

    [RelayCommand]
    private void MoveStepDown(StepEditItemViewModel item) => MoveStep(item, 1);

    [RelayCommand]
    private void RemoveStep(StepEditItemViewModel item)
    {
        if (Steps.Remove(item))
            RefreshSteps();
    }

    private void MoveStep(StepEditItemViewModel item, int delta)
    {
        var from = Steps.IndexOf(item);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= Steps.Count)
            return;
        Steps.Move(from, to);
        RefreshSteps();
    }

    private StepEditItemViewModel NewRow(Guid id, string text)
    {
        var row = new StepEditItemViewModel(id, text);
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StepEditItemViewModel.Text))
                RevalidateIfSubmitted();
        };
        return row;
    }

    /// <summary>Renumera as linhas, refaz as setas e o botão Adicionar; os erros por posição deixam de valer.</summary>
    private void RefreshSteps()
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].Number = i + 1;
            Steps[i].CanMoveUp = i > 0;
            Steps[i].CanMoveDown = i < Steps.Count - 1;
        }
        foreach (var key in _serviceErrors.Keys.Where(k => k.StartsWith(nameof(GoalDraft.Steps), StringComparison.Ordinal)).ToList())
            _serviceErrors.Remove(key);
        OnPropertyChanged(nameof(StepsLimitReached));
        AddStepCommand.NotifyCanExecuteChanged();
        RevalidateIfSubmitted();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetSuffix), nameof(IsDaily), nameof(IsWeekly), nameof(StepsHint))]
    public partial Recurrence Recurrence { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCompletion), nameof(IsQuantity), nameof(IsDuration))]
    public partial Measure Measure { get; set; }

    public bool IsMeasureLocked { get; }
    public string MeasureLockedHint => "A medida não muda depois do primeiro registro.";

    // Atalhos para o segmento da medida; com a medida travada, não mudam nada.
    public bool IsCompletion { get => Measure == Measure.Completion; set => SetMeasure(value, Measure.Completion); }
    public bool IsQuantity { get => Measure == Measure.Quantity; set => SetMeasure(value, Measure.Quantity); }
    public bool IsDuration { get => Measure == Measure.Duration; set => SetMeasure(value, Measure.Duration); }

    private void SetMeasure(bool selected, Measure measure)
    {
        if (selected && !IsMeasureLocked)
            Measure = measure;
    }

    [ObservableProperty] public partial string Unit { get; set; }

    private decimal? _durationHours;
    private decimal? _durationMinutes;

    /// <summary>Horas do alvo de tempo (NumericUpDown: null quando apagado).</summary>
    public decimal? DurationHoursInput
    {
        get => _durationHours;
        set { if (SetProperty(ref _durationHours, value)) RevalidateIfSubmitted(); }
    }

    /// <summary>Minutos do alvo de tempo (0–59).</summary>
    public decimal? DurationMinutesInput
    {
        get => _durationMinutes;
        set { if (SetProperty(ref _durationMinutes, value)) RevalidateIfSubmitted(); }
    }

    /// <summary>Alvo da quantidade (o alvo do tempo vem de horas + minutos; o da conclusão é sempre 1).</summary>
    [ObservableProperty] public partial int Target { get; set; }

    /// <summary>
    /// Ponte para o NumericUpDown, que trabalha com decimal? e devolve null quando o campo é apagado.
    /// Sem ela, o null não chegaria a <see cref="Target"/> e a meta seria salva com o alvo anterior.
    /// </summary>
    public decimal? TargetInput
    {
        get => _targetMissing ? null : Target;
        set
        {
            _targetMissing = value is null;
            if (value is { } v)
                Target = (int)Math.Round(v, MidpointRounding.AwayFromZero);
            OnPropertyChanged();
            RevalidateIfSubmitted();
        }
    }

    partial void OnTargetChanged(int value)
    {
        _targetMissing = false;
        OnPropertyChanged(nameof(TargetInput));
    }
    [ObservableProperty] public partial IconOption SelectedIcon { get; set; }
    private decimal? _reminderHours;
    private decimal? _reminderMinutes;

    /// <summary>Horas do intervalo de lembrete (NumericUpDown: null quando apagado).</summary>
    public decimal? ReminderHoursInput
    {
        get => _reminderHours;
        set { if (SetProperty(ref _reminderHours, value)) RevalidateIfSubmitted(); }
    }

    /// <summary>Minutos do intervalo de lembrete (0–59).</summary>
    public decimal? ReminderMinutesInput
    {
        get => _reminderMinutes;
        set { if (SetProperty(ref _reminderMinutes, value)) RevalidateIfSubmitted(); }
    }
    [ObservableProperty] public partial TimeSpan? ActiveFrom { get; set; }
    [ObservableProperty] public partial TimeSpan? ActiveUntil { get; set; }
    [ObservableProperty] public partial DateTime? StartDate { get; set; }
    [ObservableProperty] public partial DateTime? EndDate { get; set; }
    [ObservableProperty] public partial string? GeneralError { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial bool IsConfirmingDelete { get; set; }

    public string TargetSuffix => Recurrence == Recurrence.Weekly ? "por semana" : "por dia";

    // Atalhos para os botões de segmento da View.
    public bool IsDaily { get => Recurrence == Recurrence.Daily; set { if (value) Recurrence = Recurrence.Daily; } }
    public bool IsWeekly { get => Recurrence == Recurrence.Weekly; set { if (value) Recurrence = Recurrence.Weekly; } }

    public string? TitleError => ErrorFor(nameof(GoalDraft.Title));
    public string? TargetError => ErrorFor(nameof(GoalDraft.Target));
    public string? ReminderError => ErrorFor(nameof(GoalDraft.ReminderEveryMinutes));
    public string? ActiveFromError => ErrorFor(nameof(GoalDraft.ActiveFrom));
    public string? ActiveUntilError => ErrorFor(nameof(GoalDraft.ActiveUntil));
    public string? ActiveDaysError => ErrorFor(nameof(GoalDraft.ActiveDays));
    public string? EndDateError => ErrorFor(nameof(GoalDraft.EndDate));
    public string? IconError => ErrorFor(nameof(GoalDraft.Icon));
    public string? UnitError => ErrorFor(nameof(GoalDraft.Unit));
    public string? MeasureError => ErrorFor(nameof(GoalDraft.Measure));

    public string? ErrorFor(string field) => _errors.GetValueOrDefault(field);

    [RelayCommand]
    private async Task SaveAsync()
    {
        _submitted = true;
        GeneralError = null;
        _serviceErrors.Clear();
        // Relê as tags antes de montar o rascunho: uma exclusão que a sincronização acabou de gravar, e cujo aviso ainda
        // não chegou, não volta com o salvamento.
        await Tags.ReloadCommand.ExecuteAsync(null);
        if (!Revalidate(out var draft))
            return;

        try
        {
            if (_existing is null)
                SavedGoalId = (await _service.CreateAsync(draft)).Id;
            else
                await _service.UpdateAsync(_existing.Id, draft);
            _close(true);
        }
        catch (GoalValidationException ex)
        {
            foreach (var error in ex.Errors)
                _serviceErrors.TryAdd(error.Field, error.Message);
            SetErrors(ex.Errors.Select(e => (e.Field, e.Message)));
        }
        catch (GoalStateException ex)
        {
            GeneralError = ex.Message;
        }
        catch (GoalNotFoundException)
        {
            GeneralError = "Esta meta não existe mais.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Erro inesperado (banco travado, disco cheio): exceção solta num AsyncRelayCommand derrubaria o app.
            GeneralError = "Não foi possível salvar a meta.";
        }
    }

    [RelayCommand]
    private void Cancel() => _close(false);

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete() => IsConfirmingDelete = true;

    private bool CanDelete() => !IsNew && !IsConfirmingDelete;

    [RelayCommand]
    private void CancelDelete() => IsConfirmingDelete = false;

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        if (_existing is null)
            return;
        try
        {
            await _service.DeleteAsync(_existing.Id);
            _close(true);
        }
        catch (GoalNotFoundException)
        {
            GeneralError = "Esta meta não existe mais.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GeneralError = "Não foi possível excluir a meta.";
        }
    }

    private static readonly HashSet<string> Inputs =
    [
        nameof(Title), nameof(Recurrence), nameof(Measure), nameof(Unit), nameof(Target), nameof(SelectedIcon),
        nameof(ActiveFrom), nameof(ActiveUntil), nameof(StartDate), nameof(EndDate), nameof(Description),
    ];

    private void OnInputChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not { } name || !Inputs.Contains(name))
            return;
        _serviceErrors.Remove(name);
        RevalidateIfSubmitted();
    }

    private void RevalidateIfSubmitted()
    {
        if (_submitted)
            Revalidate(out _);
    }

    /// <summary>Valida como o serviço validaria, mais horários vazios (os seletores aceitam null).</summary>
    private bool Revalidate(out GoalDraft draft)
    {
        var durationMissing = DurationHoursInput is null && DurationMinutesInput is null;
        var intervalMissing = ReminderHoursInput is null && ReminderMinutesInput is null;
        var target = Measure switch
        {
            Measure.Completion => 1,
            Measure.Duration => (int)Math.Round((DurationHoursInput ?? 0) * 3600 + (DurationMinutesInput ?? 0) * 60, MidpointRounding.AwayFromZero),
            _ => Target,
        };
        draft = new GoalDraft(
            Title, Recurrence, target, SelectedIcon.Key, ColorChoice.Selected,
            (int)Math.Round((ReminderHoursInput ?? 0) * 60 + (ReminderMinutesInput ?? 0), MidpointRounding.AwayFromZero),
            TimeOnly.FromTimeSpan(ActiveFrom ?? TimeSpan.Zero),
            TimeOnly.FromTimeSpan(ActiveUntil ?? new TimeSpan(23, 59, 0)),
            Days.Where(d => d.IsSelected).Aggregate(WeekDays.None, (all, d) => all | d.Day),
            StartDate is { } s ? DateOnly.FromDateTime(s) : null,
            EndDate is { } e ? DateOnly.FromDateTime(e) : null,
            Measure,
            Measure == Measure.Quantity ? Unit : null,
            Tags.SelectedNames,
            // O que se mede é o que o serviço guarda (sem as pontas em branco); em branco limpa a descrição.
            NormalizedDescription(),
            Steps.Select(s => new GoalStep(s.Id, s.Text)).ToList());

        var errors = GoalValidator.Validate(draft).Select(x => (x.Field, x.Message)).ToList();
        if (ActiveFrom is null || ActiveUntil is null)
        {
            // Com um horário vazio, a comparação início < fim não faz sentido.
            errors.RemoveAll(x => x.Field == nameof(GoalDraft.ActiveUntil));
            if (ActiveFrom is null) errors.Add((nameof(GoalDraft.ActiveFrom), MissingTime));
            if (ActiveUntil is null) errors.Add((nameof(GoalDraft.ActiveUntil), MissingTime));
        }

        var targetMissing = Measure switch
        {
            Measure.Quantity => _targetMissing ? MissingTarget : null,
            Measure.Duration => durationMissing ? MissingDuration : null,
            _ => null,
        };
        if (intervalMissing)
        {
            errors.RemoveAll(x => x.Field == nameof(GoalDraft.ReminderEveryMinutes));
            errors.Add((nameof(GoalDraft.ReminderEveryMinutes), MissingInterval));
        }
        if (targetMissing is not null)
        {
            errors.RemoveAll(x => x.Field == nameof(GoalDraft.Target));
            errors.Add((nameof(GoalDraft.Target), targetMissing));
        }

        // A soma de 1 h + 90 min seria válida, mas não é o que a pessoa leu no campo: recusa como os outros editores.
        if (Measure == Measure.Duration && DurationFields.RangeError(DurationMinutesInput) is { } targetRange)
        {
            errors.RemoveAll(x => x.Field == nameof(GoalDraft.Target));
            errors.Add((nameof(GoalDraft.Target), targetRange));
        }
        if (DurationFields.RangeError(ReminderMinutesInput) is { } intervalRange)
        {
            errors.RemoveAll(x => x.Field == nameof(GoalDraft.ReminderEveryMinutes));
            errors.Add((nameof(GoalDraft.ReminderEveryMinutes), intervalRange));
        }

        errors.AddRange(_serviceErrors.Select(x => (x.Key, x.Value)));
        SetErrors(errors);
        return errors.Count == 0;
    }

    private string NormalizedDescription() => (Description ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    private void SetErrors(IEnumerable<(string Field, string Message)> errors)
    {
        _errors.Clear();
        foreach (var (field, message) in errors)
            _errors.TryAdd(field, message);

        foreach (var name in new[]
                 {
                     nameof(TitleError), nameof(TargetError), nameof(ReminderError), nameof(ActiveFromError),
                     nameof(ActiveUntilError), nameof(ActiveDaysError), nameof(EndDateError), nameof(IconError),
                     nameof(UnitError), nameof(MeasureError), nameof(DescriptionError),
                 })
            OnPropertyChanged(name);
        StepsError = ErrorFor(nameof(GoalDraft.Steps));
        for (var i = 0; i < Steps.Count; i++)
            Steps[i].Error = ErrorFor($"{nameof(GoalDraft.Steps)}[{i}]");
    }
}
