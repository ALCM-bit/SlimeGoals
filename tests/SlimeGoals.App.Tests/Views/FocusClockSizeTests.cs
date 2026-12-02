using SlimeGoals.App.Views;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// O relógio do Pomodoro cresce com a altura da página numa tela alta (spec Cores_barra_e_Pomodoro_v1 §4.2): 96 px até
/// 640 px de altura, linear até 192 px em 1200 px, e para aí.
/// </summary>
public class FocusClockSizeTests
{
    [Theory]
    [InlineData(320, 96)]
    [InlineData(640, 96)]
    [InlineData(920, 144)]
    [InlineData(1200, 192)]
    [InlineData(1900, 192)]
    [InlineData(double.NaN, 96)]
    [InlineData(double.PositiveInfinity, 96)]
    [InlineData(0, 96)]
    public void Grows_linearly_with_the_height_between_the_limits(double height, double expected) =>
        FocusClockSize.For(height).Should().Be(expected);

    [Fact]
    public void Rounds_to_whole_pixels() => FocusClockSize.For(700).Should().Be(106);

    [Fact]
    public void Converter_turns_a_height_into_the_size() =>
        FocusClockSize.Converter.Convert(1200d, typeof(double), null, System.Globalization.CultureInfo.InvariantCulture)
            .Should().Be(192d);
}
