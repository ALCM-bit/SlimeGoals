using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// A linha das tags na meta do desktop (specs/Descricao_e_etapas_v1.md §4.6): as tags, o "1 de 3 etapas" e o sino do
/// próximo lembrete cabem na coluna do título, sem passar por baixo da coluna do progresso.
/// </summary>
public sealed class TodayRowInfoTests
{
    // As lambdas dos testes devolvem um valor de propósito: sem ele o C# escolhe Dispatch(Action), a lambda vira
    // async void e uma asserção que falha nunca chega ao xUnit (o teste passa sempre).

    // Com a barra lateral aberta: a janela mínima (900), a padrão (1100) e uma larga.
    [Theory]
    [InlineData(900)]
    [InlineData(1100)]
    [InlineData(1440)]
    public Task Tags_steps_and_reminder_stay_out_of_the_progress_column(double width) => HeadlessFluent.Session.Dispatch(async () =>
    {
        var ct = TestContext.Current.CancellationToken;
        var (window, _, _) = await TodayViewHarness.Show(width, async c =>
        {
            await c.GoalService.CreateAsync(NewDraft("Aula de inglês") with
            {
                Tags = ["Estudos", "Idiomas"],
                Steps = [.. new[] { "Revisar", "Exercícios", "Dúvidas" }.Select(text => new GoalStep(Guid.NewGuid(), text))],
            }, ct);
            // Sem etapas, mas com a coluna das tags na mesma largura da outra (SharedSizeGroup).
            await c.GoalService.CreateAsync(NewDraft("Leitura") with { Tags = ["Estudos"] }, ct);
        }, inShell: true);
        var view = window.GetVisualDescendants().OfType<TodayView>().Single();
        var rows = view.GetVisualDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("today-row") && b.IsEffectivelyVisible).ToList();
        rows.Should().HaveCount(2);
        rows.SelectMany(r => r.GetVisualDescendants().OfType<TextBlock>()).Should()
            .Contain(t => t.Text == "0 de 3 etapas" && t.IsEffectivelyVisible);

        // Só o indicador desce: a tag e o "+1" ficam lado a lado em qualquer largura.
        var english = rows.Single(r => r.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Aula de inglês"));
        var chip = RectIn(english.GetVisualDescendants().OfType<TagChip>().First(t => t.IsEffectivelyVisible), english);
        var more = RectIn(english.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("more-tags")), english);
        more.Center.Y.Should().BeApproximately(chip.Center.Y, 1);
        more.Left.Should().BeGreaterThanOrEqualTo(chip.Right);

        foreach (var row in rows)
        {
            var progress = RectIn(row.GetVisualDescendants().OfType<ProgressBar>().Single(p => p.IsEffectivelyVisible), row).Left;
            var info = row.GetVisualDescendants().OfType<TodayGoalTags>().Single();
            foreach (var text in info.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
                RectIn(text, row).Right.Should().BeLessThanOrEqualTo(progress, $"\"{text.Text}\" não passa por baixo do progresso");
            var reminder = row.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("row-reminder"));
            reminder.IsEffectivelyVisible.Should().BeTrue("as metas têm lembrete hoje");
            RectIn(reminder, row).Right.Should().BeLessThanOrEqualTo(progress, "o sino não passa por baixo do progresso");
        }
        return true;
    }, TestContext.Current.CancellationToken);

    private static Rect RectIn(Visual control, Visual relativeTo) =>
        new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(relativeTo)!.Value);

    private static GoalDraft NewDraft(string name) =>
        new(name, Recurrence.Daily, 3, "book", GoalColor.Purple, 120, new TimeOnly(9, 0), new TimeOnly(18, 0), WeekDays.Weekdays, null, null);
}
