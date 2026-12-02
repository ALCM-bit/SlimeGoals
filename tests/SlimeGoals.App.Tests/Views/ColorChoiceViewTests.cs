using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SlimeGoals.App.Converters;
using SlimeGoals.App.Tests.Support;
using SlimeGoals.App.ViewModels;
using SlimeGoals.App.Views;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Tests.Views;

/// <summary>A roda da cor personalizada ligada ao rascunho (spec Cores_barra_e_Pomodoro_v1 §5.4).</summary>
public sealed class ColorChoiceViewTests
{
    private static HeadlessUnitTestSession Session => HeadlessFluent.Session;

    private static (ColorChoiceViewModel Vm, ColorSpectrum Wheel, ColorSlider Value) Open(GoalColor initial)
    {
        // Os recursos do App.axaml que o seletor usa
        Application.Current!.Resources["GoalColorBrush"] = new GoalColorToBrushConverter();
        var vm = new ColorChoiceViewModel(initial);
        vm.OpenCustomCommand.Execute(null);
        var window = new Window { Width = 412, Height = 900, Content = new ColorChoice { DataContext = vm } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var descendants = window.GetVisualDescendants().ToList();
        return (vm, descendants.OfType<ColorSpectrum>().Single(), descendants.OfType<ColorSlider>().Single());
    }

    [Fact]
    public Task Wheel_and_value_show_the_draft() => Session.Dispatch(() =>
    {
        var (_, wheel, value) = Open(GoalColor.Parse("#5FB0E8"));

        (wheel.Color, value.Color).Should().Be((Color.Parse("#5FB0E8"), Color.Parse("#5FB0E8")));
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Turning_the_wheel_moves_the_draft() => Session.Dispatch(() =>
    {
        var (vm, wheel, _) = Open(GoalColor.Pink);

        wheel.Color = Color.Parse("#7FC9D6");
        Dispatcher.UIThread.RunJobs();

        vm.Draft.Should().Be(GoalColor.Cyan);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Dragging_the_value_into_the_dark_stops_at_the_minimum() => Session.Dispatch(() =>
    {
        var (vm, wheel, value) = Open(GoalColor.Parse("#5FB0E8"));

        value.Color = Color.Parse("#102030");
        Dispatcher.UIThread.RunJobs();

        var lifted = GoalColorTones.Legible(GoalColor.Parse("#102030"));
        vm.Draft.Should().Be(lifted);
        (wheel.Color, value.Color).Should().Be((GoalColorTones.ToAvalonia(lifted), GoalColorTones.ToAvalonia(lifted)));
    }, TestContext.Current.CancellationToken);

    /// <summary>
    /// Arrastar o brilho até o fim dava preto, que não tem matiz: o clareamento devolvia um cinza e a roda voltava ao centro
    /// (visto no emulador). O controle para no mínimo legível e a cor fica.
    /// </summary>
    [Fact]
    public Task Dragging_the_value_to_zero_keeps_the_hue() => Session.Dispatch(() =>
    {
        var (vm, wheel, value) = Open(GoalColor.Parse("#5FB0E8"));
        var hue = wheel.HsvColor.H;

        value.Value = value.Minimum;
        Dispatcher.UIThread.RunJobs();

        var draft = GoalColorTones.ToAvalonia(vm.Draft).ToHsv();
        (Math.Round(draft.H), Math.Round(draft.V, 2), draft.S > 0.3).Should().Be((Math.Round(hue), 0.70, true));
    }, TestContext.Current.CancellationToken);

    /// <summary>
    /// 13 bolinhas (12 cores + a personalizada): com seis por linha a última sobra sozinha, então essa largura usa cinco
    /// (5 + 5 + 3). Cada bolinha tem 44 px, com 8 entre elas.
    /// </summary>
    [Theory]
    [InlineData(1100, 356)] // 7 + 6
    [InlineData(380, 356)]  // celular de 412: 7 + 6
    [InlineData(356, 356)]
    [InlineData(355, 252)]  // cabem seis: usa cinco
    [InlineData(328, 252)]  // celular de 360
    [InlineData(288, 252)]  // celular de 320
    [InlineData(252, 252)]
    [InlineData(double.PositiveInfinity, 356)]
    public void Swatch_rows_never_leave_one_alone(double available, double rowWidth) =>
        ColorChoice.SwatchRowWidth(available).Should().Be(rowWidth);

    /// <summary>
    /// Na escala fracionária o arredondamento de layout alarga cada bolinha (44 dp viram 116 px a 2,625×, o Android do
    /// emulador), e a linha exata de 356 deixava a sétima cair: a folga cobre o arredondamento sem caber uma bolinha a mais.
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.0)]
    [InlineData(2.25)]
    [InlineData(2.625)]
    [InlineData(2.75)]
    [InlineData(3.0)]
    [InlineData(3.5)]
    [InlineData(4.0)]
    public void Row_slack_covers_layout_rounding_at_any_scale(double scale)
    {
        foreach (var columns in new[] { 5, 7 })
        {
            var exact = (columns * 44) + ((columns - 1) * 8);
            var rounded = ((columns * Math.Round(44 * scale)) + ((columns - 1) * Math.Round(8 * scale))) / scale;
            var limit = ColorChoice.SwatchRowWidth(exact) + ColorChoice.RoundingSlack;
            (rounded <= limit, limit < exact + 52).Should().Be((true, true), $"{columns} colunas a {scale}×");
        }
    }

    [Fact]
    public Task On_a_360_phone_the_swatches_wrap_five_per_row() => Session.Dispatch(() =>
    {
        Application.Current!.Resources["GoalColorBrush"] = new GoalColorToBrushConverter();
        var window = new Window
        {
            Width = 328,
            Height = 900,
            Content = new ColorChoice { DataContext = new ColorChoiceViewModel(GoalColor.Pink) },
        };
        // O tamanho das bolinhas (Button.swatch) vem dos estilos do app, como no App.axaml
        window.Styles.Add(new StyleInclude(new Uri("avares://SlimeGoals.App/"))
        {
            Source = new Uri("avares://SlimeGoals.App/Styles/Controls.axaml"),
        });
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var rows = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("swatch"))
            .GroupBy(b => b.TranslatePoint(default, window)!.Value.Y).Select(g => g.Count());
        rows.Should().Equal(5, 5, 3);
    }, TestContext.Current.CancellationToken);
}
