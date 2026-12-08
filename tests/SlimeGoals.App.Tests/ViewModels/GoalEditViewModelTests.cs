using Microsoft.Extensions.Time.Testing;
using SlimeGoals.App.Hosting;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Testing;

namespace SlimeGoals.App.Tests.ViewModels;

public class GoalEditViewModelTests
{
    // 02/11/2026, fuso UTC (padrão do FakeTimeProvider).
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryTagRepository _tagRepo = new();
    private readonly InMemoryGoalRepository _repo;
    private readonly InMemoryCheckinRepository _checkins = new();
    private readonly InMemoryTimerRepository _timers = new();
    private readonly List<bool> _closed = [];

    public GoalEditViewModelTests() => _repo = new InMemoryGoalRepository(tags: _tagRepo);

    private readonly PageNavigator _navigator = new();
    private GoalService Service => new(_repo, _checkins, _timers, _time, tags: _tagRepo);
    private TagService Tags => new(_tagRepo, _repo, _time);

    private GoalEditViewModel New() => new(Service, Tags, null, false, _closed.Add, navigator: _navigator);
    private GoalEditViewModel Edit(Goal goal, bool locked = false) => new(Service, Tags, goal, locked, _closed.Add, navigator: _navigator);

    private Task<Goal> Existing(Func<GoalDraft, GoalDraft>? change = null) => Service.CreateAsync((change ?? (d => d))(
        new GoalDraft("Estudar inglês", Recurrence.Weekly, 5, "book", GoalColor.Pink, 45,
            new TimeOnly(9, 0), new TimeOnly(18, 0), WeekDays.Weekdays, new DateOnly(2026, 11, 5), new DateOnly(2026, 12, 20))));

    [Fact]
    public void New_goal_starts_with_defaults()
    {
        var vm = New();

        vm.IsNew.Should().BeTrue();
        vm.PageTitle.Should().Be("Nova meta");
        vm.Title.Should().BeEmpty();
        vm.Recurrence.Should().Be(Recurrence.Daily);
        vm.Target.Should().Be(1);
        vm.SelectedIcon.Key.Should().Be("target");
        vm.ColorChoice.Selected.Should().Be(GoalColor.Purple);
        (vm.ReminderHoursInput, vm.ReminderMinutesInput).Should().Be((1m, 0m));
        vm.ActiveFrom.Should().Be(new TimeSpan(8, 0, 0));
        vm.ActiveUntil.Should().Be(new TimeSpan(20, 0, 0));
        vm.Days.Should().OnlyContain(d => d.IsSelected);
        vm.StartDate.Should().BeNull();
        vm.EndDate.Should().BeNull();
        vm.DeleteCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Editing_loads_all_fields_from_goal()
    {
        var goal = await Existing();
        var vm = Edit(goal);

        vm.IsNew.Should().BeFalse();
        vm.PageTitle.Should().Be("Editar meta");
        vm.Title.Should().Be("Estudar inglês");
        vm.Recurrence.Should().Be(Recurrence.Weekly);
        vm.Target.Should().Be(5);
        vm.SelectedIcon.Key.Should().Be("book");
        vm.ColorChoice.Selected.Should().Be(GoalColor.Pink);
        vm.ActiveFrom.Should().Be(new TimeSpan(9, 0, 0));
        vm.ActiveUntil.Should().Be(new TimeSpan(18, 0, 0));
        vm.Days.Where(d => d.IsSelected).Select(d => d.Day).Should().Equal(
            WeekDays.Monday, WeekDays.Tuesday, WeekDays.Wednesday, WeekDays.Thursday, WeekDays.Friday);
        vm.StartDate.Should().Be(new DateTime(2026, 11, 5));
        vm.EndDate.Should().Be(new DateTime(2026, 12, 20));
        (vm.ReminderHoursInput, vm.ReminderMinutesInput).Should().Be((0m, 45m));
    }

    [Fact]
    public async Task Unknown_icon_key_selects_target()
    {
        var goal = await Existing();
        Edit(goal with { Icon = "removido" }).SelectedIcon.Key.Should().Be("target");
    }

    [Fact]
    public void Switching_type_keeps_target()
    {
        var vm = New();
        vm.Target = 5;

        vm.IsWeekly = true;
        vm.Target.Should().Be(5);
        vm.IsDaily = true;
        vm.Recurrence.Should().Be(Recurrence.Daily);
        vm.Target.Should().Be(5);
    }

    [Fact]
    public void Target_suffix_follows_recurrence()
    {
        var vm = New();
        vm.TargetSuffix.Should().Be("por dia");
        vm.IsWeekly = true;
        vm.Recurrence.Should().Be(Recurrence.Weekly);
        vm.TargetSuffix.Should().Be("por semana");
    }

    [Fact]
    public async Task Errors_appear_only_after_first_save_attempt_then_update_live()
    {
        var vm = New();
        vm.TitleError.Should().BeNull();

        await vm.SaveCommand.ExecuteAsync(null);
        vm.TitleError.Should().Be("Informe um título.");
        _closed.Should().BeEmpty();
        _repo.Count.Should().Be(0);

        vm.Title = "Beber água";
        vm.TitleError.Should().BeNull();
    }

    [Fact]
    public async Task Cleared_time_reports_informe_o_horario()
    {
        var vm = New();
        vm.Title = "Beber água";
        vm.ActiveFrom = null;

        await vm.SaveCommand.ExecuteAsync(null);

        vm.ActiveFromError.Should().Be("Informe o horário.");
        vm.ActiveUntilError.Should().BeNull();
        _repo.Count.Should().Be(0);
    }

    // Verificação manual da Fase 4: o intervalo era uma lista fixa; agora é digitado em horas + minutos.
    [Fact]
    public async Task Typed_reminder_interval_is_saved_in_minutes()
    {
        var vm = New();
        vm.Title = "Água";
        vm.ReminderHoursInput = 1;
        vm.ReminderMinutesInput = 20;

        await vm.SaveCommand.ExecuteAsync(null);

        (await _repo.ListAsync(includeArchived: false)).Single().ReminderEveryMinutes.Should().Be(80);
    }

    [Fact]
    public async Task Empty_or_out_of_range_interval_shows_error()
    {
        var vm = New();
        vm.Title = "Água";
        vm.ReminderHoursInput = null;
        vm.ReminderMinutesInput = null;
        await vm.SaveCommand.ExecuteAsync(null);
        vm.ReminderError.Should().Be("Informe o intervalo.");

        vm.ReminderMinutesInput = 3;
        vm.ReminderError.Should().Be("O intervalo deve ser entre 5 minutos e 24 horas.");

        vm.ReminderMinutesInput = 5;
        vm.ReminderError.Should().BeNull();
        _closed.Should().BeEmpty();
    }

    [Fact]
    public async Task Minutes_above_59_show_an_error_instead_of_saving_another_value()
    {
        var vm = New();
        vm.Title = "Estudar";
        vm.Measure = Measure.Duration;
        vm.DurationHoursInput = 1;
        vm.DurationMinutesInput = 90;
        vm.ReminderHoursInput = 0;
        vm.ReminderMinutesInput = 75;

        await vm.SaveCommand.ExecuteAsync(null);

        (vm.TargetError, vm.ReminderError).Should().Be(("Os minutos vão de 0 a 59.", "Os minutos vão de 0 a 59."));
        _repo.Count.Should().Be(0);

        (vm.DurationMinutesInput, vm.ReminderMinutesInput) = (30, 15);
        (vm.TargetError, vm.ReminderError).Should().Be((null, null));
    }

    [Fact]
    public async Task A_custom_color_opens_as_custom_and_is_kept_on_save()
    {
        var goal = await Existing(d => d with { Color = GoalColor.Parse("#123ABC") });
        var vm = Edit(goal);

        (vm.ColorChoice.IsCustom, vm.ColorChoice.Selected).Should().Be((true, GoalColor.Parse("#123ABC")));
        await vm.SaveCommand.ExecuteAsync(null);

        (await _repo.GetAsync(goal.Id))!.Color.Should().Be(GoalColor.Parse("#123ABC"));
    }

    [Fact]
    public async Task A_new_palette_color_is_saved()
    {
        var goal = await Existing();
        var vm = Edit(goal);

        vm.ColorChoice.PickCommand.Execute(vm.ColorChoice.Options.Single(c => c.Color == GoalColor.Lime));
        await vm.SaveCommand.ExecuteAsync(null);

        (await _repo.GetAsync(goal.Id))!.Color.Should().Be(GoalColor.Lime);
    }

    [Fact]
    public async Task Save_new_creates_goal_and_closes_with_true()
    {
        var vm = New();
        vm.Title = "  Beber água ";
        vm.SelectedIcon = vm.Icons.Single(i => i.Key == "water");
        vm.ColorChoice.PickCommand.Execute(vm.ColorChoice.Options.Single(c => c.Color == GoalColor.Green));
        vm.Target = 8;

        await vm.SaveCommand.ExecuteAsync(null);

        _closed.Should().Equal(true);
        var saved = (await _repo.ListAsync(includeArchived: false)).Single();
        saved.Title.Should().Be("Beber água");
        saved.Icon.Should().Be("water");
        saved.Color.Should().Be(GoalColor.Green);
        saved.Target.Should().Be(8);
        saved.ActiveFrom.Should().Be(new TimeOnly(8, 0));
        saved.ActiveDays.Should().Be(WeekDays.All);
    }

    [Fact]
    public async Task Save_existing_updates_goal_and_closes_with_true()
    {
        var goal = await Existing();
        var vm = Edit(goal);
        vm.Title = "Inglês";
        vm.EndDate = null;

        await vm.SaveCommand.ExecuteAsync(null);

        _closed.Should().Equal(true);
        var saved = await _repo.GetAsync(goal.Id);
        saved!.Title.Should().Be("Inglês");
        saved.EndDate.Should().BeNull();
        saved.ReminderEveryMinutes.Should().Be(45);
    }

    [Fact]
    public async Task Past_end_date_from_service_shows_on_end_date_field()
    {
        var vm = New();
        vm.Title = "Beber água";
        vm.EndDate = new DateTime(2026, 11, 1);

        await vm.SaveCommand.ExecuteAsync(null);

        vm.EndDateError.Should().Be("A data de fim não pode estar no passado.");
        _closed.Should().BeEmpty();
    }

    [Fact]
    public async Task Past_end_date_error_survives_editing_another_field()
    {
        var vm = New();
        vm.Title = "Beber água";
        vm.EndDate = new DateTime(2026, 11, 1);
        await vm.SaveCommand.ExecuteAsync(null);

        vm.Title = "Beber mais água";

        vm.EndDateError.Should().Be("A data de fim não pode estar no passado.");
    }

    [Fact]
    public async Task Past_end_date_error_clears_when_the_date_changes()
    {
        var vm = New();
        vm.Title = "Beber água";
        vm.EndDate = new DateTime(2026, 11, 1);
        await vm.SaveCommand.ExecuteAsync(null);

        vm.EndDate = new DateTime(2026, 12, 1);

        vm.EndDateError.Should().BeNull();
    }

    [Fact]
    public async Task Service_error_does_not_block_the_next_save_after_its_cause_is_gone()
    {
        var goal = await Existing();
        await _timers.SaveAsync(new ActiveTimer(goal.Id, _time.GetUtcNow()));
        var vm = Edit(goal);
        vm.Measure = Measure.Duration;
        vm.DurationHoursInput = 1;
        await vm.SaveCommand.ExecuteAsync(null);
        vm.MeasureError.Should().Be("Pare o cronômetro antes de mudar a medida.");

        await _timers.ClearAsync();
        await vm.SaveCommand.ExecuteAsync(null);

        _closed.Should().Equal(true);
    }

    [Fact]
    public async Task Delete_requires_confirmation_then_deletes_and_closes()
    {
        var goal = await Existing();
        var vm = Edit(goal);

        vm.DeleteCommand.Execute(null);
        vm.IsConfirmingDelete.Should().BeTrue();
        (await _repo.GetAsync(goal.Id)).Should().NotBeNull();

        vm.CancelDeleteCommand.Execute(null);
        vm.IsConfirmingDelete.Should().BeFalse();

        vm.DeleteCommand.Execute(null);
        await vm.ConfirmDeleteCommand.ExecuteAsync(null);

        (await _repo.GetAsync(goal.Id)).Should().BeNull();
        _closed.Should().Equal(true);
    }

    [Fact]
    public void Cancel_closes_with_false_and_persists_nothing()
    {
        var vm = New();
        vm.Title = "Algo";
        vm.CancelCommand.Execute(null);

        _closed.Should().Equal(false);
        _repo.Count.Should().Be(0);
    }

    [Fact]
    public async Task Selected_days_map_to_WeekDays_and_none_selected_reports_error()
    {
        var vm = New();
        vm.Title = "Correr";
        foreach (var d in vm.Days) d.IsSelected = false;

        await vm.SaveCommand.ExecuteAsync(null);
        vm.ActiveDaysError.Should().Be("Escolha ao menos um dia.");

        vm.Days.Single(d => d.Day == WeekDays.Saturday).IsSelected = true;
        vm.ActiveDaysError.Should().BeNull();
        vm.Days.Single(d => d.Day == WeekDays.Sunday).IsSelected = true;

        await vm.SaveCommand.ExecuteAsync(null);
        (await _repo.ListAsync(includeArchived: false)).Single().ActiveDays
            .Should().Be(WeekDays.Saturday | WeekDays.Sunday);
    }

    // Revisão final #2: NumericUpDown devolve null quando o campo é apagado.
    [Fact]
    public async Task Cleared_target_reports_error_and_saves_nothing()
    {
        var vm = New();
        vm.Title = "Ler";
        vm.Target = 5;

        vm.TargetInput = null;
        await vm.SaveCommand.ExecuteAsync(null);

        vm.TargetError.Should().Be("Informe o alvo.");
        _repo.Count.Should().Be(0);
        _closed.Should().BeEmpty();

        vm.TargetInput = 3;
        vm.TargetError.Should().BeNull();
        vm.Target.Should().Be(3);
    }

    [Fact]
    public void Target_input_follows_target_changes()
    {
        var vm = New();
        vm.Target = 4;
        vm.TargetInput.Should().Be(4);
    }

    // Revisão final #3: erro inesperado do banco não pode derrubar o app.
    [Fact]
    public async Task Unexpected_error_on_save_shows_general_error()
    {
        var vm = New();
        vm.Title = "Ler";
        _repo.FailWritesWith = new IOException("disco cheio");

        await vm.SaveCommand.ExecuteAsync(null);

        vm.GeneralError.Should().Be("Não foi possível salvar a meta.");
        _closed.Should().BeEmpty();
    }

    [Fact]
    public async Task Unexpected_error_on_delete_shows_general_error()
    {
        var vm = Edit(await Existing());
        _repo.FailWritesWith = new IOException("disco cheio");

        vm.DeleteCommand.Execute(null);
        await vm.ConfirmDeleteCommand.ExecuteAsync(null);

        vm.GeneralError.Should().Be("Não foi possível excluir a meta.");
        _closed.Should().BeEmpty();
    }

    // ---- Fase 3: medida ----

    [Fact]
    public void New_goal_defaults_to_quantity_in_vezes()
    {
        var vm = New();
        (vm.Measure, vm.IsQuantity, vm.Unit, vm.IsMeasureLocked).Should().Be((Measure.Quantity, true, "vezes", false));
    }

    [Fact]
    public async Task Duration_target_is_saved_in_seconds()
    {
        var vm = New();
        vm.Title = "Estudar";
        vm.IsDuration = true;
        vm.DurationHoursInput = 2;
        vm.DurationMinutesInput = 30;

        await vm.SaveCommand.ExecuteAsync(null);

        var saved = (await _repo.ListAsync(includeArchived: false)).Single();
        (saved.Measure, saved.Target, saved.Unit).Should().Be((Measure.Duration, 9000, (string?)null));
    }

    [Fact]
    public async Task New_goal_can_start_as_locked_time_goal_and_tells_the_saved_id()
    {
        var vm = new GoalEditViewModel(Service, Tags, null, measureLocked: true, _closed.Add, initialMeasure: Measure.Duration);
        (vm.IsDuration, vm.IsMeasureLocked, vm.SavedGoalId).Should().Be((true, true, (Guid?)null));
        vm.IsQuantity = true; // travada: não muda
        vm.Title = "Estudar";
        vm.DurationHoursInput = 1;

        await vm.SaveCommand.ExecuteAsync(null);

        var saved = (await _repo.ListAsync(includeArchived: false)).Single();
        (saved.Measure, saved.Target).Should().Be((Measure.Duration, 3600));
        vm.SavedGoalId.Should().Be(saved.Id);
        _closed.Should().Equal(true);
    }

    [Fact]
    public async Task Editing_duration_goal_splits_target()
    {
        var goal = await Existing(d => d with { Measure = Measure.Duration, Target = 5400, Unit = null });
        var vm = Edit(goal);
        (vm.IsDuration, vm.DurationHoursInput, vm.DurationMinutesInput).Should().Be((true, 1m, 30m));
    }

    [Fact]
    public async Task Empty_duration_reports_informe_o_tempo()
    {
        var vm = New();
        vm.Title = "Estudar";
        vm.IsDuration = true;
        vm.DurationHoursInput = null;
        vm.DurationMinutesInput = null;

        await vm.SaveCommand.ExecuteAsync(null);

        vm.TargetError.Should().Be("Informe o tempo.");
        _closed.Should().BeEmpty();
    }

    [Fact]
    public async Task Completion_saves_target_1_without_unit()
    {
        var vm = New();
        vm.Title = "Arrumar a mesa";
        vm.Target = 7;
        vm.IsCompletion = true;

        await vm.SaveCommand.ExecuteAsync(null);

        var saved = (await _repo.ListAsync(includeArchived: false)).Single();
        (saved.Measure, saved.Target, saved.Unit).Should().Be((Measure.Completion, 1, (string?)null));
    }

    [Fact]
    public async Task Missing_unit_shows_unit_error()
    {
        var vm = New();
        vm.Title = "Água";
        vm.Unit = "  ";

        await vm.SaveCommand.ExecuteAsync(null);

        vm.UnitError.Should().Be("Informe a unidade.");
        _closed.Should().BeEmpty();
    }

    [Fact]
    public void Switching_measure_keeps_each_measure_inputs()
    {
        var vm = New();
        vm.Target = 8;
        vm.Unit = "copos";
        vm.IsDuration = true;
        vm.DurationHoursInput = 1;
        vm.IsCompletion = true;
        vm.IsQuantity = true;

        (vm.Target, vm.Unit).Should().Be((8, "copos"));
        vm.IsDuration = true;
        vm.DurationHoursInput.Should().Be(1);
    }

    [Fact]
    public async Task Locked_measure_is_reported_and_service_error_shows_on_measure_field()
    {
        var goal = await Existing(); // começa em 05/11: o registro entra direto no repositório
        await _checkins.AddAsync(new Checkin
        {
            Id = Guid.NewGuid(),
            GoalId = goal.Id,
            DoneAt = _time.GetUtcNow(),
            Amount = 1,
            UpdatedAt = _time.GetUtcNow(),
        });

        var locked = Edit(goal, locked: true);
        locked.IsMeasureLocked.Should().BeTrue();
        locked.MeasureLockedHint.Should().Be("A medida não muda depois do primeiro registro.");
        locked.IsCompletion = true;
        locked.Measure.Should().Be(Measure.Quantity); // travada: o atalho não muda a medida

        var stale = Edit(goal); // aberto antes do primeiro registro
        stale.IsCompletion = true;
        await stale.SaveCommand.ExecuteAsync(null);
        stale.MeasureError.Should().Be("A medida não muda depois do primeiro registro.");
    }

    [Fact]
    public async Task Save_sends_selected_names_in_draft()
    {
        await Tags.CreateAsync("casa");
        var vm = New();
        await vm.Tags.ReloadCommand.ExecuteAsync(null);
        vm.Title = "Arrumar";
        vm.Tags.ToggleCommand.Execute(vm.Tags.Chips.Single());
        vm.Tags.NewName = "Saúde";
        await vm.Tags.CreateCommand.ExecuteAsync(null);

        await vm.SaveCommand.ExecuteAsync(null);

        var saved = (await _repo.ListAsync(includeArchived: false)).Single();
        saved.Tags.Should().Equal("casa", "saúde");
        _tagRepo.Tags.Select(t => t.Name).Should().BeEquivalentTo("casa", "saúde");
    }

    [Fact]
    public async Task Editing_starts_with_the_goal_tags_selected()
    {
        var goal = await Existing(d => d with { Tags = ["casa"] });
        var vm = Edit(goal);

        vm.Tags.SelectedNames.Should().Equal("casa");
    }

    [Fact]
    public void Manage_tags_requests_settings_tags_with_return_to_goals()
    {
        var requests = new List<(SettingsSection, Type?)>();
        _navigator.SettingsRequested += (section, returnTo) => requests.Add((section, returnTo));
        var vm = New();

        vm.ManageTagsCommand.Execute(null);

        requests.Should().Equal((SettingsSection.Tags, typeof(GoalsPageViewModel)));
    }

    private static GoalStep Step(string text) => new(Guid.CreateVersion7(), text);

    [Fact]
    public async Task Existing_goal_loads_description_and_steps()
    {
        var steps = new[] { Step("Primeira"), Step("Segunda") };
        var goal = await Existing(d => d with { Description = "Lembrar de levar o caderno", Steps = steps });

        var vm = Edit(goal);

        vm.Description.Should().Be("Lembrar de levar o caderno");
        vm.Steps.Select(s => (s.Id, s.Text)).Should().Equal(steps.Select(s => (s.Id, s.Text)));
        vm.Steps.Select(s => s.Number).Should().Equal(1, 2);
    }

    [Fact]
    public void Add_step_appends_trims_and_clears_field()
    {
        var vm = New();
        vm.NewStepText = "  Ler o capítulo  ";

        vm.AddStepCommand.Execute(null);

        vm.Steps.Should().ContainSingle().Which.Text.Should().Be("Ler o capítulo");
        vm.Steps[0].Id.Should().NotBe(Guid.Empty);
        vm.NewStepText.Should().BeNullOrEmpty();
    }

    [Fact]
    public void Add_disabled_when_empty_or_at_20()
    {
        var vm = New();
        vm.AddStepCommand.CanExecute(null).Should().BeFalse();
        vm.NewStepText = "   ";
        vm.AddStepCommand.CanExecute(null).Should().BeFalse();

        for (var i = 0; i < 20; i++)
        {
            vm.NewStepText = $"Etapa {i}";
            vm.AddStepCommand.CanExecute(null).Should().BeTrue();
            vm.AddStepCommand.Execute(null);
        }
        vm.NewStepText = "Mais uma";

        vm.StepsLimitReached.Should().BeTrue();
        vm.AddStepCommand.CanExecute(null).Should().BeFalse();
        vm.RemoveStepCommand.Execute(vm.Steps[0]);
        vm.StepsLimitReached.Should().BeFalse();
        vm.AddStepCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public void Move_up_and_down_reorder_and_update_flags()
    {
        var vm = New();
        foreach (var text in new[] { "A", "B", "C" })
        {
            vm.NewStepText = text;
            vm.AddStepCommand.Execute(null);
        }
        vm.Steps.Select(s => (s.CanMoveUp, s.CanMoveDown)).Should().Equal((false, true), (true, true), (true, false));

        vm.MoveStepDownCommand.Execute(vm.Steps[0]);
        vm.Steps.Select(s => s.Text).Should().Equal("B", "A", "C");
        vm.Steps.Select(s => s.Number).Should().Equal(1, 2, 3);
        vm.Steps.Select(s => (s.CanMoveUp, s.CanMoveDown)).Should().Equal((false, true), (true, true), (true, false));

        vm.MoveStepUpCommand.Execute(vm.Steps[2]);
        vm.Steps.Select(s => s.Text).Should().Equal("B", "C", "A");

        // Nas pontas, mover não faz nada.
        vm.MoveStepUpCommand.Execute(vm.Steps[0]);
        vm.MoveStepDownCommand.Execute(vm.Steps[2]);
        vm.Steps.Select(s => s.Text).Should().Equal("B", "C", "A");
    }

    [Fact]
    public void Remove_then_add_same_text_gets_new_id()
    {
        var vm = New();
        vm.NewStepText = "Ler";
        vm.AddStepCommand.Execute(null);
        var oldId = vm.Steps[0].Id;

        vm.RemoveStepCommand.Execute(vm.Steps[0]);
        vm.NewStepText = "Ler";
        vm.AddStepCommand.Execute(null);

        vm.Steps.Should().ContainSingle().Which.Id.Should().NotBe(oldId);
    }

    [Fact]
    public async Task Save_sends_description_and_steps_in_order()
    {
        var vm = New();
        vm.Title = "Meta";
        vm.Description = "  Antes de começar  ";
        foreach (var text in new[] { "A", "B", "C" })
        {
            vm.NewStepText = text;
            vm.AddStepCommand.Execute(null);
        }
        vm.MoveStepUpCommand.Execute(vm.Steps[2]);
        var ids = vm.Steps.Select(s => s.Id).ToList();

        await vm.SaveCommand.ExecuteAsync(null);

        _closed.Should().Equal(true);
        var saved = (await _repo.ListAsync(includeArchived: false)).Single();
        saved.Description.Should().Be("Antes de começar");
        saved.Steps.Select(s => (s.Id, s.Text)).Should().Equal(ids.Zip(new[] { "A", "C", "B" }));
    }

    [Fact]
    public async Task Empty_description_clears_on_save()
    {
        var goal = await Existing(d => d with { Description = "Algo", Steps = [Step("A")] });
        var vm = Edit(goal);
        vm.Description = "   ";

        await vm.SaveCommand.ExecuteAsync(null);

        _closed.Should().Equal(true);
        var saved = await Service.GetAsync(goal.Id);
        saved!.Description.Should().BeNullOrEmpty();
        saved.Steps.Should().ContainSingle();
    }

    [Fact]
    public async Task Description_of_2000_chars_with_surrounding_whitespace_is_accepted()
    {
        var vm = New();
        vm.Title = "Meta";
        vm.Description = "\n  " + new string('a', 2000) + "  \n";

        await vm.SaveCommand.ExecuteAsync(null);

        vm.DescriptionError.Should().BeNull();
        _closed.Should().Equal(true);
    }

    [Fact]
    public async Task Description_over_2000_chars_is_refused()
    {
        var vm = New();
        vm.Title = "Meta";
        vm.Description = new string('a', 2001);

        await vm.SaveCommand.ExecuteAsync(null);

        _closed.Should().BeEmpty();
        vm.DescriptionError.Should().Be("A descrição deve ter até 2000 caracteres.");
    }

    [Fact]
    public async Task Step_error_goes_to_its_row()
    {
        var vm = New();
        vm.Title = "Meta";
        foreach (var text in new[] { "A", "B" })
        {
            vm.NewStepText = text;
            vm.AddStepCommand.Execute(null);
        }
        vm.Steps[1].Text = "   ";

        await vm.SaveCommand.ExecuteAsync(null);

        _closed.Should().BeEmpty();
        vm.Steps[0].Error.Should().BeNull();
        vm.Steps[1].Error.Should().Be("A etapa não pode ficar vazia.");

        vm.Steps[1].Text = "B";
        vm.Steps[1].Error.Should().BeNull();
    }

    [Fact]
    public void Counter_shows_only_from_1800()
    {
        var vm = New();
        vm.Description = new string('a', 1799);
        vm.DescriptionCounter.Should().BeNull();

        vm.Description = new string('a', 1800);
        vm.DescriptionCounter.Should().Be("1800 / 2000");

        vm.Description = null;
        vm.DescriptionCounter.Should().BeNull();
    }

    [Fact]
    public void Hint_follows_recurrence()
    {
        var vm = New();
        vm.StepsHint.Should().Be("Você marca as etapas ao tocar no cartão da meta. As marcas voltam a zero a cada dia.");

        vm.Recurrence = Recurrence.Weekly;

        vm.StepsHint.Should().Be("Você marca as etapas ao tocar no cartão da meta. As marcas voltam a zero a cada semana.");
    }

    [Fact]
    public void Limit_message_and_flag_appear_at_20_steps()
    {
        var vm = New();
        vm.StepsLimitReached.Should().BeFalse();
        vm.StepsLimitMessage.Should().Be("Até 20 etapas por meta.");
        for (var i = 0; i < 20; i++)
        {
            vm.NewStepText = $"Etapa {i}";
            vm.AddStepCommand.Execute(null);
        }

        vm.StepsLimitReached.Should().BeTrue();
    }
}
