using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Views;

/// <summary>O Hoje com a forma do celular, numa janela headless (apoio: <see cref="TodayViewHarness"/>).</summary>
public sealed class TodayPhoneTests
{
    // As lambdas dos testes devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira
    // async void e uma asserção que falha nunca chega ao xUnit (o teste passa sempre).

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
        tiles.Select(t => t.Bounds.Width).Distinct().Should().ContainSingle();
        foreach (var tile in tiles)
            ContentShouldBeCentered(tile);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_tiles_fit_and_center_two_digit_counts(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (_, view, page) = await TodayViewHarness.Show(width, async c =>
        {
            for (var i = 0; i < 12; i++)
            {
                // 12 metas com 1 de 3 (em andamento) e 12 com 3 de 3 (concluídas): dois dígitos nos dois blocos.
                var open = await c.GoalService.CreateAsync(NewDraft($"Andamento {i}"), TestContext.Current.CancellationToken);
                await c.CheckinService.AdjustAsync(open.Id, 1, ct: TestContext.Current.CancellationToken);
                var done = await c.GoalService.CreateAsync(NewDraft($"Feita {i}"), TestContext.Current.CancellationToken);
                await c.CheckinService.AdjustAsync(done.Id, 3, ct: TestContext.Current.CancellationToken);
            }
        });
        page.InProgress.Should().BeGreaterThanOrEqualTo(10);
        page.Completed.Should().BeGreaterThanOrEqualTo(10);
        var tiles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("stat") && b.IsEffectivelyVisible).ToList();
        tiles.Should().HaveCount(3);
        foreach (var tile in tiles)
            ContentShouldBeCentered(tile);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_tiles_fit_and_center_three_digit_counts(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        // 100 metas em andamento: três dígitos no primeiro bloco (uma sequência de 100 dias tem a mesma largura).
        var (_, view, page) = await TodayViewHarness.Show(width, async c =>
        {
            for (var i = 0; i < 100; i++)
            {
                var open = await c.GoalService.CreateAsync(NewDraft($"Andamento {i}"), TestContext.Current.CancellationToken);
                await c.CheckinService.AdjustAsync(open.Id, 1, ct: TestContext.Current.CancellationToken);
            }
        });
        page.InProgress.Should().BeGreaterThanOrEqualTo(100);
        var tiles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("stat") && b.IsEffectivelyVisible).ToList();
        foreach (var tile in tiles)
            ContentShouldBeCentered(tile);
        return true;
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task Phone_card_shows_the_first_tag_and_a_more_button(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var (window, view, _) = await TodayViewHarness.Show(width, async c =>
        {
            var draft = NewDraft("Beber água") with { Tags = ["Casa", "Hidratação", "Hábitos", "Manhã", "Rotina", "Saúde"] };
            await c.GoalService.CreateAsync(draft, TestContext.Current.CancellationToken);
        });
        var card = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("card") && b.Classes.Contains("today"));
        var chip = card.GetVisualDescendants().OfType<TagChip>().Where(c => c.IsEffectivelyVisible).Should().ContainSingle().Subject;
        var more = card.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("more-tags"));
        (more.IsEffectivelyVisible, ((TextBlock)more.Content!).Text).Should().Be((true, "+5"));

        // Na mesma linha, centrados na vertical, e dentro da largura do cartão.
        var chipRect = new Rect(chip.Bounds.Size).TransformToAABB(chip.TransformToVisual(card)!.Value);
        var moreRect = new Rect(more.Bounds.Size).TransformToAABB(more.TransformToVisual(card)!.Value);
        (chipRect.Center.Y - moreRect.Center.Y).Should().BeApproximately(0, 1);
        chipRect.Right.Should().BeLessThan(moreRect.Left);
        moreRect.Right.Should().BeLessThanOrEqualTo(card.Bounds.Width);

        // O balão traz as seis tags e abre dentro da janela.
        more.Flyout!.ShowAt(more);
        Dispatcher.UIThread.RunJobs();
        var presenter = TopLevel.GetTopLevel(more)!.GetVisualDescendants().OfType<FlyoutPresenter>().FirstOrDefault()
            ?? OverlayLayer.GetOverlayLayer(more)!.GetVisualDescendants().OfType<FlyoutPresenter>().Single();
        presenter.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => t is "Casa" or "Hidratação" or "Hábitos" or "Manhã" or "Rotina" or "Saúde")
            .Should().HaveCount(6);
        var rect = new Rect(presenter.Bounds.Size).TransformToAABB(presenter.TransformToVisual(window)!.Value);
        rect.Width.Should().BeGreaterThan(0);
        rect.Left.Should().BeGreaterThanOrEqualTo(-0.5);
        rect.Right.Should().BeLessThanOrEqualTo(window.Bounds.Width + 0.5);
        more.Flyout.Hide();
        return true;
    }, TestContext.Current.CancellationToken);

    private static GoalDraft NewDraft(string name) =>
        new(name, Recurrence.Daily, 3, "book", GoalColor.Purple, 120, new TimeOnly(9, 0), new TimeOnly(18, 0),
            WeekDays.Weekdays, null, null);

    // O ícone e o número (a grade stat-wide, já com a escala do Viewbox) cabem na área útil do bloco, sem corte, e
    // ficam centrados nela.
    private static void ContentShouldBeCentered(Border tile)
    {
        var grid = tile.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("stat-wide"));
        // Os filhos (colunas Auto) mostram a extensão real do conteúdo mesmo quando a grade é cortada.
        var rect = grid.GetVisualChildren().OfType<Control>()
            .Select(c => new Rect(c.Bounds.Size).TransformToAABB(c.TransformToVisual(tile)!.Value))
            .Aggregate((a, b) => a.Union(b));
        var left = tile.Padding.Left + tile.BorderThickness.Left;
        var right = tile.Bounds.Width - tile.Padding.Right - tile.BorderThickness.Right;
        rect.Left.Should().BeGreaterThanOrEqualTo(left - 0.5, "o conteúdo não pode ser cortado");
        rect.Right.Should().BeLessThanOrEqualTo(right + 0.5, "o conteúdo não pode ser cortado");
        (rect.Left - left).Should().BeApproximately(right - rect.Right, 1, "o conteúdo fica centrado no bloco");
    }
}
