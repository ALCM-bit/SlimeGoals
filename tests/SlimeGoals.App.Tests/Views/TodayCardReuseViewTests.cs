using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// Marcar não recria os cartões do Hoje: refazer o template de todos a cada toque travava a interface no celular por
/// quase todo o tempo da barra (300 ms). Os controles dos cartões continuam os mesmos; só os valores mudam.
/// </summary>
public sealed class TodayCardReuseViewTests
{
    // As lambdas devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action) e a asserção que falha se perde.

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Marking_keeps_the_card_controls(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, page) = await TodayViewHarness.Show(width, async c =>
        {
            foreach (var name in new[] { "Ler", "Água", "Mesa" })
            {
                await c.GoalService.CreateAsync(NewDraft(name), TestContext.Current.CancellationToken);
                c.Time.Advance(TimeSpan.FromMinutes(1));
            }
        });
        var before = Bars(view);
        before.Should().HaveCount(3);

        await page.IncrementCommand.ExecuteAsync(page.Goals.Single(g => g.Title == "Água"));
        Settle(window);

        Bars(view).Should().Equal(before);
        page.Goals.Single(g => g.Title == "Água").ProgressText.Should().Be("1 de 3 vezes hoje");
        return true;
    }, TestContext.Current.CancellationToken);

    private static List<ProgressBar> Bars(TodayView view) =>
        view.GetVisualDescendants().OfType<ProgressBar>()
            .Where(b => b.Classes.Contains("goal") && b.DataContext is TodayGoalViewModel && b.IsEffectivelyVisible)
            .ToList();

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    private static GoalDraft NewDraft(string name) =>
        new(name, Recurrence.Daily, 3, "book", GoalColor.Purple, 120, new TimeOnly(9, 0), new TimeOnly(18, 0),
            WeekDays.Weekdays, null, null);
}
