using Microsoft.Extensions.Time.Testing;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;

namespace SlimeGoals.App.Tests.ViewModels;

public class GoalDetailsViewModelTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 4, 15, 0, 0, TimeSpan.Zero));
    private static readonly GoalStep Vocabulary = new(Guid.NewGuid(), "Revisar o vocabulário");
    private static readonly GoalStep Exercises = new(Guid.NewGuid(), "Fazer os exercícios");

    private static Goal NewGoal(Measure measure = Measure.Completion, Recurrence recurrence = Recurrence.Daily,
        int target = 1, IReadOnlyList<GoalStep>? steps = null, string? description = null, DateOnly? start = null,
        DateOnly? end = null) => new()
        {
            Id = Guid.NewGuid(),
            Title = "Aula de inglês",
            Recurrence = recurrence,
            Target = target,
            Measure = measure,
            Unit = measure == Measure.Quantity ? "vezes" : null,
            Icon = "book",
            Color = GoalColor.Blue,
            ReminderEveryMinutes = 180,
            ActiveFrom = new TimeOnly(8, 0),
            ActiveUntil = new TimeOnly(22, 0),
            ActiveDays = WeekDays.All,
            StartDate = start,
            EndDate = end,
            CreatedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch,
            Description = description,
            Steps = steps ?? [],
        };

    private TodayGoalViewModel Card(Goal goal, int done = 0, params Guid[] checkedSteps) =>
        new(new GoalProgress(goal, done, done >= goal.Target), null, _time, checkedSteps: checkedSteps.ToHashSet());

    private static GoalDetailsViewModel Details(TodayGoalViewModel card, Func<Guid, bool, Task>? save = null) =>
        new(card, save ?? ((_, _) => Task.CompletedTask));

    [Fact]
    public void Summary_has_recurrence_progress_and_next_reminder()
    {
        var card = Card(NewGoal());
        var details = Details(card);
        var changed = new List<string?>();
        details.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        card.NextReminder = "15:14";

        details.Summary.Should().Be("Diária · Pendente · lembrete às 15:14");
        changed.Should().Contain(nameof(GoalDetailsViewModel.Summary));
        Details(Card(NewGoal(Measure.Quantity, Recurrence.Weekly, 5), 2)).Summary
            .Should().Be("Semanal · 2 de 5 vezes na semana");
    }

    [Fact]
    public void Summary_without_reminder_has_no_reminder_part()
    {
        var details = Details(Card(NewGoal(), done: 1));

        details.Summary.Should().Be("Diária · Feito hoje");
    }

    [Fact]
    public async Task All_steps_done_highlights_main_action()
    {
        var details = Details(Card(NewGoal(steps: [Vocabulary, Exercises]), 0, Vocabulary.Id));

        (details.HasSteps, details.StepsCounter, details.StepsFraction, details.AllStepsDone,
            details.IsMainActionHighlighted).Should().Be((true, "1 de 2", 0.5, false, false));
        details.Steps.Select(s => (s.Id, s.Text, s.IsChecked))
            .Should().Equal((Vocabulary.Id, Vocabulary.Text, true), (Exercises.Id, Exercises.Text, false));

        await details.ToggleStepCommand.ExecuteAsync(details.Steps[1]);

        (details.StepsCounter, details.StepsFraction, details.AllStepsDone, details.IsMainActionHighlighted)
            .Should().Be(("2 de 2", 1.0, true, true));
    }

    [Fact]
    public void Goal_without_steps_highlights_main_action()
    {
        var details = Details(Card(NewGoal(description: "Aula às 19h pelo Meet.\nLevar o caderno.")));

        (details.HasSteps, details.AllStepsDone, details.IsMainActionHighlighted).Should().Be((false, false, true));
        details.Steps.Should().BeEmpty();
        (details.HasDescription, details.Description).Should().Be((true, "Aula às 19h pelo Meet.\nLevar o caderno."));
    }

    [Fact]
    public async Task Toggle_failure_reverts_and_shows_error()
    {
        var calls = new List<(Guid, bool)>();
        var details = Details(Card(NewGoal(steps: [Vocabulary, Exercises])), (step, isChecked) =>
        {
            calls.Add((step, isChecked));
            return Task.FromException(new InvalidOperationException("banco indisponível"));
        });

        await details.ToggleStepCommand.ExecuteAsync(details.Steps[0]);

        calls.Should().Equal((Vocabulary.Id, true));
        (details.Steps[0].IsChecked, details.StepsCounter, details.ErrorMessage)
            .Should().Be((false, "0 de 2", "Não foi possível salvar a etapa."));
    }

    [Fact]
    public void Period_hidden_when_goal_has_no_dates()
    {
        var details = Details(Card(NewGoal()));

        (details.HasPeriod, details.PeriodText).Should().Be((false, ""));
        (details.RemindersText, details.DaysText).Should().Be(("A cada 3 h, 08:00–22:00", "Todos os dias"));
        (details.HasDescription, details.Description).Should().Be((false, null));

        details.Refresh(Card(NewGoal(start: new DateOnly(2026, 11, 2), end: new DateOnly(2026, 12, 20))));

        (details.HasPeriod, details.PeriodText).Should().Be((true, "02/11 a 20/12"));
    }
}
