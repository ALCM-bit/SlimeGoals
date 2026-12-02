using Avalonia.Media;
using SlimeGoals.App.Converters;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Converters;

/// <summary>Tons derivados da cor da meta (spec Cores_barra_e_Pomodoro_v1 §5.1 e §5.4).</summary>
public class GoalColorTonesTests
{
    [Theory]
    [InlineData("#B9A3F0", "#2A2145")]
    [InlineData("#F0A3C4", "#3A2133")]
    [InlineData("#E8B86D", "#382E1A")]
    [InlineData("#7FD1AE", "#1E3B33")]
    public void Background_of_the_old_four_stays_close_to_the_old_tokens(string color, string old)
    {
        var bg = GoalColorTones.Background(GoalColor.Parse(color));
        var expected = GoalColor.Parse(old);

        Math.Abs(bg.R - expected.R).Should().BeLessThanOrEqualTo(12);
        Math.Abs(bg.G - expected.G).Should().BeLessThanOrEqualTo(12);
        Math.Abs(bg.B - expected.B).Should().BeLessThanOrEqualTo(12);
    }

    [Fact]
    public void Background_of_a_gray_stays_gray()
    {
        var bg = GoalColorTones.Background(GoalColor.Parse("#B4B4B4"));
        (bg.R == bg.G && bg.G == bg.B).Should().BeTrue();
    }

    [Fact]
    public void Legible_lifts_a_dark_color_to_value_070()
    {
        var lifted = GoalColorTones.Legible(GoalColor.Parse("#101010"));
        Color.FromRgb(lifted.R, lifted.G, lifted.B).ToHsv().V.Should().BeApproximately(0.70, 0.01);
    }

    [Fact]
    public void Legible_keeps_a_bright_color() =>
        GoalColorTones.Legible(GoalColor.Purple).Should().Be(GoalColor.Purple);

    [Fact]
    public void Legible_keeps_the_hue_of_a_dark_blue()
    {
        var lifted = GoalColorTones.Legible(GoalColor.Parse("#102040"));
        var hsv = Color.FromRgb(lifted.R, lifted.G, lifted.B).ToHsv();
        hsv.H.Should().BeApproximately(Color.FromRgb(0x10, 0x20, 0x40).ToHsv().H, 1);
        hsv.V.Should().BeGreaterThanOrEqualTo(0.69);
    }

    [Fact]
    public void Names_of_the_palette_and_custom()
    {
        GoalColor.Palette.Select(GoalColorTones.NameOf).Should().Equal(
            "Roxo", "Rosa", "Âmbar", "Verde", "Azul", "Ciano", "Coral", "Amarelo", "Lima", "Magenta", "Areia", "Cinza");
        GoalColorTones.NameOf(GoalColor.Parse("#123456")).Should().Be("Personalizada");
    }

    [Fact]
    public void Brush_has_the_color_and_is_reused()
    {
        var brush = GoalColorTones.Brush(GoalColor.Coral);
        brush.Should().BeAssignableTo<ISolidColorBrush>().Which.Color.Should().Be(Color.Parse("#F2A391"));
        GoalColorTones.Brush(GoalColor.Coral).Should().BeSameAs(brush);
    }
}
