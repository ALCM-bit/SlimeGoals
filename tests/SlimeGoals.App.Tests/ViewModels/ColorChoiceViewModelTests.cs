using SlimeGoals.App.Converters;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.ViewModels;

/// <summary>Seletor de cor: a paleta de 12 e a personalizada pela roda (spec Cores_barra_e_Pomodoro_v1 §5.4).</summary>
public class ColorChoiceViewModelTests
{
    private readonly List<GoalColor> _chosen = [];

    private ColorChoiceViewModel New(GoalColor initial) => new(initial, _chosen.Add);

    [Fact]
    public void Lists_the_twelve_with_their_names()
    {
        var vm = New(GoalColor.Pink);

        vm.Options.Select(o => o.Color).Should().Equal(GoalColor.Palette);
        vm.Options[10].Name.Should().Be("Areia");
    }

    [Fact]
    public void A_palette_color_is_not_custom()
    {
        var vm = New(GoalColor.Pink);
        (vm.Selected, vm.IsCustom, vm.IsCustomOpen).Should().Be((GoalColor.Pink, false, false));
    }

    [Fact]
    public void A_color_outside_the_palette_is_custom()
    {
        var vm = New(GoalColor.Parse("#123ABC"));
        vm.IsCustom.Should().BeTrue();
    }

    [Fact]
    public void Confirming_the_wheel_keeps_a_legible_color_and_tells_once()
    {
        var vm = New(GoalColor.Pink);

        vm.OpenCustomCommand.Execute(null);
        vm.IsCustomOpen.Should().BeTrue();
        vm.Draft.Should().Be(GoalColor.Pink);
        vm.Draft = GoalColor.Parse("#101010");
        vm.ConfirmCustomCommand.Execute(null);

        var expected = GoalColorTones.Legible(GoalColor.Parse("#101010"));
        (vm.Selected, vm.IsCustom, vm.IsCustomOpen).Should().Be((expected, true, false));
        _chosen.Should().Equal(expected);
    }

    [Fact]
    public void Cancelling_the_wheel_changes_nothing()
    {
        var vm = New(GoalColor.Pink);

        vm.OpenCustomCommand.Execute(null);
        vm.Draft = GoalColor.Parse("#123ABC");
        vm.CancelCustomCommand.Execute(null);

        (vm.Selected, vm.IsCustomOpen).Should().Be((GoalColor.Pink, false));
        _chosen.Should().BeEmpty();
    }

    [Fact]
    public void Picking_from_the_palette_tells_and_closes_the_wheel()
    {
        var vm = New(GoalColor.Pink);
        vm.OpenCustomCommand.Execute(null);

        vm.PickCommand.Execute(vm.Options[5]);

        (vm.Selected, vm.IsCustomOpen).Should().Be((GoalColor.Cyan, false));
        _chosen.Should().Equal(GoalColor.Cyan);
    }

    [Fact]
    public void A_palette_color_from_the_wheel_is_not_custom()
    {
        var vm = New(GoalColor.Pink);

        vm.OpenCustomCommand.Execute(null);
        vm.Draft = GoalColor.Blue;
        vm.ConfirmCustomCommand.Execute(null);

        (vm.Selected, vm.IsCustom).Should().Be((GoalColor.Blue, false));
    }

    [Fact]
    public void Each_option_knows_if_it_is_the_selected_one()
    {
        var vm = New(GoalColor.Pink);
        vm.Options.Where(o => o.IsSelected).Select(o => o.Color).Should().Equal(GoalColor.Pink);

        vm.PickCommand.Execute(vm.Options[4]);

        vm.Options.Where(o => o.IsSelected).Select(o => o.Color).Should().Equal(GoalColor.Blue);
    }

    [Fact]
    public void Hex_field_follows_the_wheel()
    {
        var vm = New(GoalColor.Pink);

        vm.OpenCustomCommand.Execute(null);
        vm.DraftHex.Should().Be("#F0A3C4");
        vm.Draft = GoalColor.Parse("#5FB0E8");

        vm.DraftHex.Should().Be("#5FB0E8");
    }

    [Theory]
    [InlineData("#5FB0E8")]
    [InlineData("#5fb0e8")]
    [InlineData("5FB0E8")]
    [InlineData(" #5FB0E8 ")]
    public void Typing_a_hex_moves_the_wheel(string text)
    {
        var vm = New(GoalColor.Pink);
        vm.OpenCustomCommand.Execute(null);

        vm.DraftHex = text;

        vm.Draft.Should().Be(GoalColor.Parse("#5FB0E8"));
    }

    [Theory]
    [InlineData("#5FB0")]
    [InlineData("azul")]
    [InlineData("")]
    public void An_incomplete_hex_leaves_the_wheel_and_the_text(string text)
    {
        var vm = New(GoalColor.Pink);
        vm.OpenCustomCommand.Execute(null);

        vm.DraftHex = text;

        (vm.Draft, vm.DraftHex).Should().Be((GoalColor.Pink, text));
    }

    [Fact]
    public void A_draft_darker_than_the_minimum_stops_at_it()
    {
        var vm = New(GoalColor.Pink);
        vm.OpenCustomCommand.Execute(null);

        vm.Draft = GoalColor.Parse("#101830");

        var expected = GoalColorTones.Legible(GoalColor.Parse("#101830"));
        (vm.Draft, vm.DraftHex).Should().Be((expected, expected.ToString()));
    }
}
