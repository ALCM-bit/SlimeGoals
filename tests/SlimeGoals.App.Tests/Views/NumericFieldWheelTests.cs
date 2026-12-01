using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Views;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// A roda do mouse sobre um campo numérico em foco mudava o valor sem aviso (o ButtonSpinner gira e engole o evento, e a
/// página não rolava). Agora a roda rola a página e o valor fica; as setas do teclado e os botões continuam girando.
/// </summary>
public sealed class NumericFieldWheelTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(FluentApp));

    [Fact]
    public Task Wheel_over_a_focused_field_scrolls_the_page_and_keeps_the_value() => Session.Dispatch(() =>
    {
        NumericFieldWheel.Register();
        var (window, field, scroll) = Page();

        var point = field.TranslatePoint(new Point(20, field.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseWheel(point, new Vector(0, -1));
        Dispatcher.UIThread.RunJobs();

        (field.Value, scroll.Offset.Y > 0, field.AllowSpin).Should().Be((30m, true, true));
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Arrow_keys_still_change_the_value() => Session.Dispatch(() =>
    {
        NumericFieldWheel.Register();
        var (window, field, _) = Page();

        window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
        Dispatcher.UIThread.RunJobs();

        field.Value.Should().Be(31m);
    }, TestContext.Current.CancellationToken);

    /// <summary>Uma página mais alta que a janela, com o campo em foco perto do topo.</summary>
    private static (Window Window, NumericUpDown Field, ScrollViewer Scroll) Page()
    {
        var field = new NumericUpDown { Minimum = 0, Value = 30, Width = 110 };
        var scroll = new ScrollViewer
        {
            Content = new StackPanel { Children = { new Border { Height = 100 }, field, new Border { Height = 2000 } } },
        };
        var window = new Window { Width = 400, Height = 300, Content = scroll };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        field.GetVisualDescendants().OfType<TextBox>().First().Focus();
        Dispatcher.UIThread.RunJobs();
        return (window, field, scroll);
    }

    private sealed class FluentApp : Application
    {
        public override void Initialize() => Styles.Add(new FluentTheme());
    }
}
