using Avalonia;
using Avalonia.Controls;

namespace SlimeGoals.App.Views;

/// <summary>
/// As tags da meta (o primeiro filho) e, ao lado, o indicador de etapas ou de descrição (os outros; só um à vista). Quando
/// os dois não cabem na largura, o indicador vai para baixo das tags, que ficam sempre juntas numa linha só.
/// </summary>
public sealed class TagInfoPanel : Panel
{
    private const double Spacing = 8;
    private const double LineSpacing = 6;

    /// <summary>A largura que decide a quebra quando a medida vem sem limite (a coluna Auto da linha do desktop).</summary>
    public static readonly StyledProperty<double> WrapWidthProperty =
        AvaloniaProperty.Register<TagInfoPanel, double>(nameof(WrapWidth), double.PositiveInfinity);

    private bool _wraps;

    static TagInfoPanel() => AffectsMeasure<TagInfoPanel>(WrapWidthProperty);

    public double WrapWidth
    {
        get => GetValue(WrapWidthProperty);
        set => SetValue(WrapWidthProperty, value);
    }

    private Control? Tags => Children.Count > 0 && Children[0].IsVisible ? Children[0] : null;

    private Control? Info => Children.Skip(1).FirstOrDefault(c => c.IsVisible);

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
            child.Measure(availableSize);
        var tags = Tags?.DesiredSize ?? default;
        var info = Info?.DesiredSize ?? default;
        var both = Tags is not null && Info is not null;
        var oneLine = tags.Width + (both ? Spacing : 0) + info.Width;
        _wraps = both && oneLine > Math.Min(availableSize.Width, WrapWidth);
        return _wraps
            ? new Size(Math.Max(tags.Width, info.Width), tags.Height + LineSpacing + info.Height)
            : new Size(oneLine, Math.Max(tags.Height, info.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var tags = Tags;
        var size = tags?.DesiredSize ?? default;
        if (_wraps)
        {
            tags?.Arrange(new Rect(0, 0, size.Width, size.Height));
            Info?.Arrange(new Rect(0, size.Height + LineSpacing, finalSize.Width, Info.DesiredSize.Height));
            return finalSize;
        }
        tags?.Arrange(new Rect(0, 0, size.Width, finalSize.Height));
        var left = tags is null ? 0 : size.Width + Spacing;
        Info?.Arrange(new Rect(left, 0, Math.Max(0, finalSize.Width - left), finalSize.Height));
        return finalSize;
    }
}
