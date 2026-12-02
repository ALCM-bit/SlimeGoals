using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;

namespace SlimeGoals.App.Tests.Views;

// As lambdas devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira async void e uma
// asserção que falha nunca chega ao xUnit (o teste passa sempre).
/// <summary>O Hoje com a forma do celular, numa janela headless (apoio: <see cref="TodayViewHarness"/>).</summary>
public sealed class TodayPhoneTests
{
    [Fact]
    public Task The_harness_shows_the_phone_shape_at_360() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(360);
        view.FindControl<DockPanel>("PageRoot")!.Classes.Should().Contain("phone");
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_tiles_show_icon_and_number_without_labels(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(width);
        var tiles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("stat") && b.IsEffectivelyVisible).ToList();
        tiles.Should().HaveCount(3);
        view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Classes.Contains("stat-label"))
            .Should().BeEmpty();
        tiles.Select(t => t.GetVisualDescendants().OfType<Control>().Select(AutomationProperties.GetName).FirstOrDefault(n => !string.IsNullOrEmpty(n)))
            .Should().Equal("Em andamento", "Concluída", "Sequência: 0 dias");
        tiles.Select(t => t.Bounds.Height).Distinct().Should().ContainSingle();
        return true;
    }, TestContext.Current.CancellationToken);
}
