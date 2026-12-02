using SlimeGoals.Core.Domain;

namespace SlimeGoals.Core.Tests.Domain;

/// <summary>Cor de meta e de tag como RGB, com a paleta de 12 (spec Cores_barra_e_Pomodoro_v1 §5.1).</summary>
public class GoalColorTests
{
    [Fact]
    public void Text_is_hash_and_six_uppercase_hex_digits() =>
        GoalColor.Purple.ToString().Should().Be("#B9A3F0");

    [Theory]
    [InlineData("#B9A3F0")]
    [InlineData("#b9a3f0")]
    public void Parse_reads_either_case(string text) => GoalColor.Parse(text).Should().Be(GoalColor.Purple);

    [Theory]
    [InlineData("B9A3F0")]
    [InlineData("#B9A3F")]
    [InlineData("#B9A3F0FF")]
    [InlineData("#GGGGGG")]
    [InlineData("# B9A3F")]
    [InlineData("")]
    public void Parse_refuses_anything_else(string text)
    {
        var act = () => GoalColor.Parse(text);
        act.Should().Throw<FormatException>();
        GoalColor.TryParse(text, out _).Should().BeFalse();
    }

    [Fact]
    public void TryParse_refuses_null() => GoalColor.TryParse(null, out _).Should().BeFalse();

    [Fact]
    public void Parse_and_text_round_trip() =>
        GoalColor.Parse(new GoalColor(0x12, 0x3A, 0xBC).ToString()).Should().Be(new GoalColor(0x12, 0x3A, 0xBC));

    [Theory]
    [InlineData("Purple", "#B9A3F0")]
    [InlineData("purple", "#B9A3F0")]
    [InlineData("Pink", "#F0A3C4")]
    [InlineData("pink", "#F0A3C4")]
    [InlineData("Amber", "#E8B86D")]
    [InlineData("amber", "#E8B86D")]
    [InlineData("Green", "#7FD1AE")]
    [InlineData("green", "#7FD1AE")]
    public void Legacy_names_become_the_same_color(string name, string hex) =>
        GoalColor.FromLegacyName(name).Should().Be(GoalColor.Parse(hex));

    [Theory]
    [InlineData("blue")]
    [InlineData("#B9A3F0")]
    [InlineData("")]
    public void Unknown_legacy_name_is_FormatException(string name)
    {
        var act = () => GoalColor.FromLegacyName(name);
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Palette_has_twelve_distinct_colors_starting_with_the_old_four()
    {
        GoalColor.Palette.Should().HaveCount(12).And.OnlyHaveUniqueItems();
        GoalColor.Palette.Take(4).Should().Equal(GoalColor.Purple, GoalColor.Pink, GoalColor.Amber, GoalColor.Green);
        GoalColor.Palette.Should().Equal(
            GoalColor.Purple, GoalColor.Pink, GoalColor.Amber, GoalColor.Green, GoalColor.Blue, GoalColor.Cyan,
            GoalColor.Coral, GoalColor.Yellow, GoalColor.Lime, GoalColor.Magenta, GoalColor.Sand, GoalColor.Gray);
    }

    [Fact]
    public void Palette_values_match_the_spec() =>
        GoalColor.Palette.Select(c => c.ToString()).Should().Equal(
            "#B9A3F0", "#F0A3C4", "#E8B86D", "#7FD1AE", "#8FB4F0", "#7FC9D6",
            "#F2A391", "#E6D47A", "#B5D67F", "#D9A3F0", "#D6C2A3", "#B4B0C2");
}
