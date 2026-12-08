using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using SlimeGoals.App.Converters;
using SlimeGoals.App.Hosting;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Services;
using SlimeGoals.Testing;

namespace SlimeGoals.App.Tests.Views;

/// <summary>Spec Descricao_e_etapas_v1 §4.8: com 20 etapas, o campo e o botão ficam desligados e o limite aparece.</summary>
public sealed class GoalEditStepsLimitTests
{
    [Fact]
    public Task At_20_steps_field_and_button_are_disabled_and_message_is_shown() => HeadlessFluent.Session.Dispatch(() =>
    {
        // Os recursos do App.axaml que a página usa
        Application.Current!.Resources["GoalColorBrush"] = new GoalColorToBrushConverter();
        Application.Current.Resources["IconGeometry"] = new IconKeyToGeometryConverter();
        var time = new FakeTimeProvider();
        var tagRepo = new InMemoryTagRepository();
        var repo = new InMemoryGoalRepository(tags: tagRepo);
        var service = new GoalService(repo, new InMemoryCheckinRepository(), new InMemoryTimerRepository(), time, tags: tagRepo);
        var vm = new GoalEditViewModel(service, new TagService(tagRepo, repo, time), null, false, _ => { }, navigator: new PageNavigator());
        var window = new Window { Width = 412, Height = 1500, Content = new GoalEditView { DataContext = vm } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        TextBox Field() => window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Nova etapa…");
        Button Add() => window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Adicionar");
        TextBlock? Message() => window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == "Até 20 etapas por meta.");

        (Field().IsEnabled, Message()?.IsVisible).Should().Be((true, false));

        for (var i = 0; i < 20; i++)
        {
            vm.NewStepText = $"Etapa {i}";
            vm.AddStepCommand.Execute(null);
        }
        Dispatcher.UIThread.RunJobs();

        (Field().IsEnabled, Add().IsEffectivelyEnabled, Message()!.IsVisible).Should().Be((false, false, true));
        return true;
    }, TestContext.Current.CancellationToken);
}
