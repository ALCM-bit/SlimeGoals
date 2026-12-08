using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SlimeGoals.App.Goals;
using SlimeGoals.Core.Diagnostics;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Detalhes de uma meta de Hoje (specs/Descricao_e_etapas_v1.md §4.7): resumo, descrição, etapas do período e
/// informações. Tudo sai do cartão; a página troca o cartão a cada recarga (<see cref="Refresh"/>). O botão principal
/// usa os comandos da página com <see cref="Card"/>.
/// </summary>
public sealed partial class GoalDetailsViewModel : ObservableObject
{
    private const string SaveFailed = "Não foi possível salvar a etapa.";

    private readonly Func<Guid, bool, Task> _saveStep;

    /// <param name="saveStep">Grava a marca (etapa, marcada); lança se a gravação falhar.</param>
    public GoalDetailsViewModel(TodayGoalViewModel card, Func<Guid, bool, Task> saveStep)
    {
        _saveStep = saveStep;
        Card = card;
        Refresh(card);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial TodayGoalViewModel Card { get; set; }

    // O progresso (o toque no botão principal) e o próximo lembrete mudam no cartão, sem recarga: o resumo acompanha.
    partial void OnCardChanged(TodayGoalViewModel oldValue, TodayGoalViewModel newValue)
    {
        // Na primeira atribuição, no construtor, ainda não há cartão anterior.
        oldValue?.PropertyChanged -= OnCardPropertyChanged;
        newValue.PropertyChanged += OnCardPropertyChanged;
    }

    private void OnCardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TodayGoalViewModel.ProgressText) or nameof(TodayGoalViewModel.NextReminder))
            OnPropertyChanged(nameof(Summary));
    }

    /// <summary>"Diária · Pendente · lembrete às 15:14": recorrência, progresso do cartão e o próximo lembrete, se houver.</summary>
    public string Summary =>
        $"{(Card.Goal.Recurrence == Recurrence.Weekly ? "Semanal" : "Diária")} · {Card.ProgressText}"
        + (Card.NextReminder is { } next ? $" · lembrete às {next}" : "");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    public partial string? Description { get; private set; }

    public bool HasDescription => Description is not null;

    public ObservableCollection<GoalStepItemViewModel> Steps { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainActionHighlighted))]
    public partial bool HasSteps { get; private set; }

    /// <summary>Contador do quadro de etapas: "1 de 3".</summary>
    [ObservableProperty] public partial string StepsCounter { get; private set; } = "";
    [ObservableProperty] public partial double StepsFraction { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainActionHighlighted))]
    public partial bool AllStepsDone { get; private set; }

    /// <summary>O botão principal fica preenchido sem etapas ou com todas feitas; com etapas por fazer, neutro.</summary>
    public bool IsMainActionHighlighted => !HasSteps || AllStepsDone;

    /// <summary>"A cada 3 h, 08:00–22:00".</summary>
    [ObservableProperty] public partial string RemindersText { get; private set; } = "";
    [ObservableProperty] public partial string DaysText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPeriod))]
    public partial string PeriodText { get; private set; } = "";

    /// <summary>A linha "Período" só aparece quando a meta tem início ou fim.</summary>
    public bool HasPeriod => PeriodText.Length > 0;

    /// <summary>Aviso no topo dos detalhes quando a marca não foi gravada; some na próxima tentativa.</summary>
    [ObservableProperty] public partial string? ErrorMessage { get; set; }

    /// <summary>
    /// Troca o cartão (cada recarga da página cria outro) e recalcula tudo pela meta e pelas marcas dele. Com as mesmas
    /// etapas, só atualiza as marcas: a linha com o foco do teclado continua a mesma.
    /// </summary>
    public void Refresh(TodayGoalViewModel card)
    {
        Card = card;
        var goal = card.Goal;
        Description = string.IsNullOrWhiteSpace(goal.Description) ? null : goal.Description;
        if (Steps.Select(s => (s.Id, s.Text)).SequenceEqual(goal.Steps.Select(s => (s.Id, s.Text))))
        {
            foreach (var item in Steps)
                item.IsChecked = card.CheckedSteps.Contains(item.Id);
        }
        else
        {
            Steps.Clear();
            foreach (var step in goal.Steps)
                Steps.Add(new GoalStepItemViewModel(step.Id, step.Text, card.CheckedSteps.Contains(step.Id)));
        }
        HasSteps = Steps.Count > 0;
        UpdateCounter();
        RemindersText = $"A cada {GoalFormatting.Interval(goal.ReminderEveryMinutes)}, "
            + GoalFormatting.Window(goal.ActiveFrom, goal.ActiveUntil);
        DaysText = GoalFormatting.Days(goal.ActiveDays);
        PeriodText = GoalFormatting.Period(goal.StartDate, goal.EndDate);
    }

    /// <summary>
    /// Marca ou desmarca na hora e grava. Se a gravação falhar, a marca volta ao que era e o aviso aparece. Várias
    /// etapas podem ser tocadas seguidas, sem esperar a gravação da anterior.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleStepAsync(GoalStepItemViewModel? item)
    {
        if (item is null)
            return;
        ErrorMessage = null;
        var value = !item.IsChecked;
        item.IsChecked = value;
        UpdateCounter();
        try
        {
            await _saveStep(item.Id, value);
        }
        catch (Exception e)
        {
            Trace.TraceWarning($"Falha ao gravar a marca da etapa: {TraceText.Types(e)}");
            // Uma recarga no meio pode já ter posto a marca gravada; só desfaz o que este toque mudou.
            if (item.IsChecked == value)
                item.IsChecked = !value;
            UpdateCounter();
            ErrorMessage = SaveFailed;
        }
    }

    private void UpdateCounter()
    {
        var done = Steps.Count(s => s.IsChecked);
        StepsCounter = $"{done} de {Steps.Count}";
        StepsFraction = Steps.Count == 0 ? 0 : (double)done / Steps.Count;
        AllStepsDone = Steps.Count > 0 && done == Steps.Count;
    }
}
