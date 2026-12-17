using Microsoft.Extensions.Time.Testing;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;

namespace SlimeGoals.App.Tests.ViewModels;

public class TodayTagFilterViewModelTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 21, 15, 0, 0, TimeSpan.Zero));
    private readonly TodayTagFilterViewModel _filter = new();

    private TodayGoalViewModel Card(string title, params string[] tags) => new(
        new GoalProgress(new Goal
        {
            Id = Guid.NewGuid(), Title = title, Recurrence = Recurrence.Daily, Target = 1, Icon = "water",
            Color = GoalColor.Green, ReminderEveryMinutes = 60, ActiveFrom = new TimeOnly(8, 0),
            ActiveUntil = new TimeOnly(20, 0), ActiveDays = WeekDays.All, CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(), Tags = tags,
        }, 0, false), null, _time, tagColors: new Dictionary<string, GoalColor> { ["estudos"] = GoalColor.Pink });

    private TodayGoalViewModel CardMet(string title, params string[] tags)
    {
        var goal = Card(title, tags).Goal;
        return new(new GoalProgress(goal, 1, true), null, _time);
    }

    private TodayTagFilterViewModel Refreshed(params TodayGoalViewModel[] goals)
    {
        _filter.Refresh(goals);
        return _filter;
    }

    private void Toggle(string name) => _filter.ToggleCommand.Execute(_filter.Chips.Single(c => c.Name == name));

    [Fact]
    public void Only_tags_of_today_goals_appear_ordered_by_count_then_name()
    {
        Refreshed(Card("a", "b", "estudos"), Card("b", "b", "c"), Card("c", "a", "b"), Card("d"));

        _filter.Chips.Select(c => (c.Name, c.Count)).Should().Equal(("b", 3), ("a", 1), ("c", 1), ("estudos", 1));
        _filter.Chips.Single(c => c.Name == "estudos").Color.Should().Be(GoalColor.Pink);
        _filter.Chips.Single(c => c.Name == "b").Color.Should().Be(GoalColor.Purple);
        _filter.IsVisible.Should().BeTrue();
    }

    [Fact]
    public void A_refresh_with_the_same_tags_keeps_the_chips()
    {
        // Cada marcação recarrega o Hoje: refazer a linha de chips igual a cada toque só custava tempo na tela.
        var goals = new[] { Card("a", "x"), Card("b", "x", "y") };
        Refreshed(goals);
        Toggle("x");
        var chips = _filter.Chips.ToList();
        var revealed = 0;
        _filter.RevealRequested += (_, _) => revealed++;

        Refreshed(goals);

        _filter.Chips.Should().Equal(chips);
        chips.Single(c => c.Name == "x").IsSelected.Should().BeTrue();
        revealed.Should().Be(0, "os chips são os mesmos: a rolagem fica onde a pessoa deixou");
        goals.Select(g => g.IsShown).Should().Equal(true, true);
    }

    [Fact]
    public void A_refresh_with_other_counts_rebuilds_the_chips_and_keeps_the_selection()
    {
        Refreshed(Card("a", "x"), Card("b", "x", "y"));
        Toggle("x");
        var before = _filter.Chips.ToList();

        Refreshed(Card("a", "x"), Card("b", "y"));

        _filter.Chips.Select(c => (c.Name, c.Count, c.IsSelected)).Should().Equal(("x", 1, true), ("y", 1, false));
        _filter.Chips.Should().NotContain(before);
    }

    [Fact]
    public void Selecting_two_tags_shows_goals_with_any_of_them()
    {
        var goals = new[] { Card("a", "x"), Card("b", "y"), Card("c", "x", "y"), Card("d", "z"), Card("e") };
        Refreshed(goals);

        Toggle("x");
        goals.Select(g => g.IsShown).Should().Equal(true, false, true, false, false);
        Toggle("y");
        goals.Select(g => g.IsShown).Should().Equal(true, true, true, false, false);
        Toggle("y");
        goals.Select(g => g.IsShown).Should().Equal(true, false, true, false, false);
        _filter.HasSelection.Should().BeTrue();
    }

    [Fact]
    public void Summary_is_x_of_y_only_with_selection()
    {
        var goals = Enumerable.Range(0, 9).Select(i => Card($"m{i}", i < 5 ? ["x"] : ["y"])).ToArray();
        Refreshed(goals);
        _filter.SummaryText.Should().BeNull();

        Toggle("x");

        _filter.SummaryText.Should().Be("5 de 9 metas");
    }

    [Fact]
    public void Clear_shows_all()
    {
        var goals = new[] { Card("a", "x"), Card("b", "y") };
        Refreshed(goals);
        Toggle("x");
        goals[1].IsShown.Should().BeFalse();

        _filter.ClearCommand.Execute(null);

        goals.Should().OnlyContain(g => g.IsShown);
        (_filter.HasSelection, _filter.SummaryText, _filter.IsFilteredEmpty).Should().Be((false, null, false));
        _filter.Chips.Should().OnlyContain(c => !c.IsSelected);
    }

    [Fact]
    public void Selected_tag_that_leaves_the_row_is_dropped_and_empty_selection_clears()
    {
        var finishing = Card("a", "x");
        var other = Card("b", "y");
        Refreshed(finishing, other);
        Toggle("x");
        Toggle("y");

        // A última meta de "x" saiu da lista: "x" sai da seleção e "y" continua.
        _filter.Refresh([other]);
        _filter.Chips.Select(c => (c.Name, c.IsSelected)).Should().Equal(("y", true));
        other.IsShown.Should().BeTrue();
        _filter.HasSelection.Should().BeTrue();

        // A de "y" também: a seleção esvazia, e o filtro se limpa.
        var third = Card("c", "z");
        _filter.Refresh([third]);
        (_filter.HasSelection, _filter.SummaryText, _filter.IsFilteredEmpty).Should().Be((false, null, false));
        third.IsShown.Should().BeTrue();
        _filter.Chips.Should().OnlyContain(c => !c.IsSelected);
    }

    [Fact]
    public void Selection_survives_a_refresh_while_the_tag_stays()
    {
        Refreshed(Card("a", "x"), Card("b", "y"));
        Toggle("x");

        var goals = new[] { Card("a", "x"), Card("b", "y") };
        _filter.Refresh(goals);

        _filter.Chips.Single(c => c.Name == "x").IsSelected.Should().BeTrue();
        goals.Select(g => g.IsShown).Should().Equal(true, false);
    }

    [Fact]
    public void Row_hidden_when_no_goal_has_tags()
    {
        Refreshed(Card("a"), Card("b"));

        (_filter.IsVisible, _filter.Chips).Should().BeEquivalentTo((false, Array.Empty<TagChipViewModel>()));
    }

    [Fact]
    public void Filtered_empty_message_text_and_defensive_flag_stay_off_while_the_selection_matches()
    {
        Refreshed(Card("a", "x"));
        _filter.IsFilteredEmpty.Should().BeFalse();
        TodayTagFilterViewModel.FilteredEmptyMessage.Should().Be("Nenhuma meta de hoje com essas tags.");
        // Só some a meta mostrada quando há seleção que não casa com nada: simulado por uma lista sem a tag marcada.
        var goals = new[] { Card("a", "x"), Card("b", "y") };
        _filter.Refresh(goals);
        Toggle("x");
        _filter.IsFilteredEmpty.Should().BeFalse();
    }

    [Fact]
    public void Reveal_asks_for_the_selected_chips_on_reload_and_for_the_tapped_one_only_when_clear_appears()
    {
        var revealed = new List<string>();
        _filter.RevealRequested += (_, chips) => revealed.Add(string.Join(",", chips.Select(c => c.Name)));
        var goals = new[] { Card("a", "x"), Card("b", "y"), Card("c", "z") };
        Refreshed(goals);
        revealed.Should().BeEmpty("sem seleção, a linha não se mexe");

        // O primeiro toque faz o "Limpar" aparecer e estreita a linha: o chip tocado é que fica à vista.
        Toggle("z");
        revealed.Should().Equal("z");
        // Tocar outro chip mais à direita não traz a linha de volta para o primeiro marcado.
        Toggle("y");
        Toggle("y");
        Toggle("y");
        revealed.Should().Equal("z");

        Refreshed(goals); // recarga com a mesma linha: os chips ficam, e a rolagem também
        revealed.Should().Equal("z");

        var more = goals.Append(Card("d", "w")).ToArray();
        Refreshed(more); // a linha mudou: os chips são outros; a view mantém a linha se um dos marcados está à vista
        revealed.Should().Equal("z", "y,z");

        _filter.ClearCommand.Execute(null);
        Refreshed(goals);
        revealed.Should().Equal("z", "y,z");
    }

    [Fact]
    public void Selection_survives_switching_views_and_counts_only_the_open_view()
    {
        var open = Card("a", "x");
        var done = CardMet("b", "x");
        var other = Card("c", "y");
        Refreshed(open, done, other);
        Toggle("x");

        // A seleção não se perde ao trocar de vista; o resumo conta só os cartões da vista aberta.
        (_filter.SummaryText, _filter.IsFilteredEmpty).Should().Be(("1 de 2 metas", false));
        _filter.ShowCompleted = true;
        (_filter.SummaryText, _filter.IsFilteredEmpty).Should().Be(("1 de 1 metas", false));
        (open.IsShown, done.IsShown, other.IsShown).Should().Be((false, true, false));

        _filter.ClearCommand.Execute(null);
        Toggle("y");
        (_filter.SummaryText, _filter.IsFilteredEmpty).Should().Be(("0 de 1 metas", true));
        _filter.ShowCompleted = false;
        (_filter.SummaryText, _filter.IsFilteredEmpty).Should().Be(("1 de 2 metas", false));
    }
}

/// <summary>"Todas as tags" no Hoje do desktop (decisão 19): a lista com busca marca os mesmos chips da linha.</summary>
public class TodayTagFilterSearchTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 21, 15, 0, 0, TimeSpan.Zero));
    private readonly TodayTagFilterViewModel _filter = new();

    private TodayGoalViewModel Card(params string[] tags) => new(
        new GoalProgress(new Goal
        {
            Id = Guid.NewGuid(), Title = "Meta", Recurrence = Recurrence.Daily, Target = 1, Icon = "water",
            Color = GoalColor.Green, ReminderEveryMinutes = 60, ActiveFrom = new TimeOnly(8, 0),
            ActiveUntil = new TimeOnly(20, 0), ActiveDays = WeekDays.All, CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(), Tags = tags,
        }, 0, false), null, _time);

    [Fact]
    public void Without_search_lists_every_chip_in_strip_order()
    {
        _filter.Refresh([Card("saúde", "sono"), Card("saúde", "estudos")]);

        _filter.SearchResults.Select(c => c.Name).Should().Equal("saúde", "estudos", "sono");
    }

    [Theory]
    [InlineData("SAU", new[] { "saúde" })]
    [InlineData("so", new[] { "sono" })]
    [InlineData("  ", new[] { "saúde", "estudos", "sono" })]
    public void Search_matches_part_of_the_name_ignoring_case_and_accents(string text, string[] expected)
    {
        _filter.Refresh([Card("saúde", "sono"), Card("saúde", "estudos")]);

        _filter.SearchText = text;

        _filter.SearchResults.Select(c => c.Name).Should().Equal(expected);
    }

    [Fact]
    public void Toggling_a_result_selects_the_chip_of_the_strip()
    {
        _filter.Refresh([Card("saúde"), Card("estudos")]);
        _filter.SearchText = "est";

        _filter.ToggleCommand.Execute(_filter.SearchResults[0]);

        (_filter.Chips.Single(c => c.Name == "estudos").IsSelected, _filter.HasSelection).Should().Be((true, true));
    }

    [Fact]
    public void No_match_says_so()
    {
        _filter.Refresh([Card("saúde")]);

        _filter.SearchText = "xyz";

        (_filter.SearchResults.Count, _filter.HasNoSearchResults).Should().Be((0, true));
    }
}
