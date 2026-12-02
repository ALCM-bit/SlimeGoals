using Avalonia.Controls;
using SlimeGoals.App.Tests.Support;

namespace SlimeGoals.App.Tests.Views;

/// <summary>O Hoje com a forma do celular, numa janela headless (apoio: <see cref="TodayViewHarness"/>).</summary>
public sealed class TodayPhoneTests
{
    [Fact]
    public Task The_harness_shows_the_phone_shape_at_360() => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, _) = await TodayViewHarness.Show(360);
        view.FindControl<DockPanel>("PageRoot")!.Classes.Should().Contain("phone");
    }, TestContext.Current.CancellationToken);
}
