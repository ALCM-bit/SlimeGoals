using Avalonia.Headless;
using Avalonia.Threading;
using SlimeGoals.App.Hosting;
using SlimeGoals.App.Tests.Account;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Sync;

namespace SlimeGoals.App.Tests.Hosting;

public class WindowReturnSyncTests
{
    private static HeadlessUnitTestSession Session => HeadlessFluent.Session;

    [Fact]
    public Task Shown_window_requests_a_cycle_when_idle() => Session.Dispatch(async () =>
    {
        var (presence, account, page, sync) = await StartAsync(onScreen: false, SyncActivity.Idle);

        presence.Set(true);
        Dispatcher.UIThread.RunJobs();

        (account.SyncNowCalls, page.Returned).Should().Be((1, 1));
        await sync.StopAsync();
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(SyncActivity.Running)]
    [InlineData(SyncActivity.Starting)]
    public Task Shown_window_does_not_request_while_busy(SyncActivity activity) => Session.Dispatch(async () =>
    {
        var (presence, account, page, sync) = await StartAsync(onScreen: false, activity);

        presence.Set(true);
        Dispatcher.UIThread.RunJobs();

        (account.SyncNowCalls, page.Returned).Should().Be((0, 1));
        await sync.StopAsync();
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Hidden_window_does_nothing() => Session.Dispatch(async () =>
    {
        var (presence, account, page, sync) = await StartAsync(onScreen: true, SyncActivity.Idle);

        presence.Set(false);
        presence.Set(false);
        Dispatcher.UIThread.RunJobs();

        (account.SyncNowCalls, page.Returned).Should().Be((0, 0));
        await sync.StopAsync();
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Changed_without_an_edge_does_nothing() => Session.Dispatch(async () =>
    {
        var (presence, account, page, sync) = await StartAsync(onScreen: true, SyncActivity.Idle);

        presence.Set(true);
        Dispatcher.UIThread.RunJobs();

        (account.SyncNowCalls, page.Returned).Should().Be((0, 0));
        await sync.StopAsync();
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task After_stop_the_presence_is_ignored() => Session.Dispatch(async () =>
    {
        var (presence, account, page, sync) = await StartAsync(onScreen: false, SyncActivity.Idle);
        await sync.StopAsync();

        presence.Set(true);
        Dispatcher.UIThread.RunJobs();

        (account.SyncNowCalls, page.Returned).Should().Be((0, 0));
    }, TestContext.Current.CancellationToken);

    private static async Task<(FakePresence, FakeSyncAccount, ReturnCounter, WindowReturnSync)> StartAsync(
        bool onScreen, SyncActivity activity)
    {
        var presence = new FakePresence { IsOnScreen = onScreen };
        var account = new FakeSyncAccount { Activity = activity };
        var page = new ReturnCounter();
        var shell = new ShellViewModel(new PageViewModel[] { page }) { CurrentPage = page };
        var sync = new WindowReturnSync(presence, account, shell);
        await sync.StartAsync();
        return (presence, account, page, sync);
    }

    private sealed class FakePresence : IMainWindowPresence
    {
        public bool IsOnScreen { get; set; }

        public event EventHandler? Changed;

        public void Set(bool value)
        {
            IsOnScreen = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class ReturnCounter : PageViewModel
    {
        public override string Title => "Hoje";
        public int Returned { get; private set; }
        public override void AppReturned() => Returned++;
    }
}
