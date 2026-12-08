using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using SlimeGoals.App.Converters;
using SlimeGoals.App.Hosting;
using SlimeGoals.App.Tests.Account;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.App.Goals;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Sync;
using SlimeGoals.Testing;

namespace SlimeGoals.App.Tests.Support;

/// <summary>
/// O que o <c>arrange</c> do <see cref="TodayViewHarness"/> usa para semear dados antes de a página carregar: os mesmos
/// serviços sobre os repositórios em memória que a página lê, o relógio falso e a pausa dos lembretes.
/// </summary>
public sealed class TodayHarnessContext
{
    // Quarta, 04/11/2026 12:00 em São Paulo (UTC-3), como nos testes do view model.
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 15, 0, 0, TimeSpan.Zero);

    internal TodayHarnessContext()
    {
        Time = new FakeTimeProvider(Now);
        Time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"));
        Tags = new InMemoryTagRepository();
        Goals = new InMemoryGoalRepository(tags: Tags);
        Checkins = new InMemoryCheckinRepository();
        Timers = new InMemoryTimerRepository(Checkins);
        Pause = new ReminderPause(new InMemorySettingsRepository(), Time, Changes);
        GoalService = new GoalService(Goals, Checkins, Timers, Time, tags: Tags);
        CheckinService = new CheckinService(Goals, Checkins, Time);
        StepChecks = new InMemoryStepCheckRepository();
        StepCheckService = new StepCheckService(Goals, StepChecks, Time, Changes);
    }

    public FakeTimeProvider Time { get; }
    public InMemoryTagRepository Tags { get; }
    public InMemoryGoalRepository Goals { get; }
    public InMemoryCheckinRepository Checkins { get; }
    public InMemoryTimerRepository Timers { get; }
    public DataChangeNotifier Changes { get; } = new();
    public ReminderPause Pause { get; }
    public GoalService GoalService { get; }
    public CheckinService CheckinService { get; }
    public InMemoryStepCheckRepository StepChecks { get; }
    public StepCheckService StepCheckService { get; }

    internal TodayPageViewModel NewPage(ISyncAccount? account = null) => new(
        new ProgressService(Goals, Checkins, Timers, Time), CheckinService,
        new TimerService(Goals, Timers, CheckinService, Time), GoalService, Time,
        new ReminderService(Goals, Checkins, Timers, new InMemoryReminderLogRepository(), new FakeNotificationService(),
            new ReminderFormatter(), Time, Pause),
        Changes, Pause, new ReportService(Goals, Checkins, new InMemoryReminderLogRepository(), Time),
        PlatformCapabilities.Android, account: account, tags: new TagService(Tags, Goals, Time), steps: StepCheckService);
}

/// <summary>
/// Abre o <see cref="TodayView"/> numa janela headless com os recursos e estilos do app, para os testes de tela
/// conferirem o Hoje em larguras de celular. Rode dentro de <c>HeadlessFluent.Session.Dispatch</c>. Sem
/// <c>account</c>, o Hoje não tem conta e o esqueleto sai assim que a janela mostra a página. Com <c>load</c> falso, a
/// janela abre antes da primeira leitura (o teste a roda quando quiser). Com <c>inShell</c>, o Hoje abre dentro do
/// <see cref="ShellView"/>, que tem a camada dos detalhes da meta.
/// </summary>
public static class TodayViewHarness
{
    private const double Height = 900;

    public static async Task<(Window Window, TodayView View, TodayPageViewModel Page)> Show(
        double width, Func<TodayHarnessContext, Task>? arrange = null, FakeSyncAccount? account = null, bool load = true,
        bool inShell = false)
    {
        var context = new TodayHarnessContext();
        if (arrange is not null)
            await arrange(context);
        var page = context.NewPage(account);
        if (load)
            await page.LoadCommand.ExecuteAsync(null);

        // O TodayView resolve GoalColorBrush (StaticResource) já no construtor, antes de a janela existir: os conversores
        // vão para os recursos do aplicativo, como no App.axaml.
        Application.Current!.Resources["GoalColorBrush"] = new GoalColorToBrushConverter();
        Application.Current.Resources["IconGeometry"] = new IconKeyToGeometryConverter();
        var view = new TodayView { DataContext = page };
        var window = new Window { Width = width, Height = Height, Content = view, RequestedThemeVariant = ThemeVariant.Dark };
        if (inShell)
        {
            // Como o DataTemplate do App.axaml: o shell mostra a página atual com o TodayView.
            window.DataTemplates.Add(new FuncDataTemplate<TodayPageViewModel>((_, _) => view = new TodayView()));
            window.Content = new ShellView { DataContext = new ShellViewModel([page]) };
        }
        // Os mesmos recursos e estilos do App.axaml (o tema Fluent vem do app headless).
        window.Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://SlimeGoals.App/")) { Source = new Uri("avares://SlimeGoals.App/Styles/Theme.axaml") });
        window.Styles.Add(new StyleInclude(new Uri("avares://SlimeGoals.App/")) { Source = new Uri("avares://SlimeGoals.App/Styles/Controls.axaml") });
        window.Show();
        // O layout do Hoje (celular, topo ou lado) sai de um SizeChanged: espera assentar.
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        return (window, view, page);
    }
}
