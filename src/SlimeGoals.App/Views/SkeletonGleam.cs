using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace SlimeGoals.App.Views;

/// <summary>
/// O brilho que corre pelo esqueleto: uma faixa clara que atravessa a largura inteira, da esquerda para a direita, e
/// aparece só dentro dos blocos (<c>Border.sk</c>) à vista. Uma faixa só para todos: os blocos lado a lado brilham em
/// sequência, como uma superfície única. <see cref="Phase"/> vai de 0 (a faixa antes da borda esquerda) a 1 (depois
/// da direita) e é animada pelo estilo do <see cref="TodaySkeleton"/>.
/// </summary>
public sealed class SkeletonGleam : Control
{
    public static readonly StyledProperty<double> PhaseProperty =
        AvaloniaProperty.Register<SkeletonGleam, double>(nameof(Phase));

    public static readonly StyledProperty<Color> ColorProperty =
        AvaloniaProperty.Register<SkeletonGleam, Color>(nameof(Color));

    // A largura da faixa, em proporção da largura do esqueleto, com um mínimo para os blocos estreitos do celular.
    private const double BandShare = 0.35;
    private const double MinBand = 140;

    static SkeletonGleam()
    {
        AffectsRender<SkeletonGleam>(PhaseProperty, ColorProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<SkeletonGleam>(false);
    }

    public double Phase
    {
        get => GetValue(PhaseProperty);
        set => SetValue(PhaseProperty, value);
    }

    public Color Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (this.GetVisualParent() is not { } host || Bounds.Width <= 0)
            return;
        var band = Math.Max(MinBand, Bounds.Width * BandShare);
        var left = -band + Math.Clamp(Phase, 0, 1) * (Bounds.Width + band);
        var clear = Color.FromArgb(0, Color.R, Color.G, Color.B);
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(left, 0, RelativeUnit.Absolute),
            EndPoint = new RelativePoint(left + band, 0, RelativeUnit.Absolute),
            GradientStops = { new GradientStop(clear, 0), new GradientStop(Color, 0.5), new GradientStop(clear, 1) },
        };
        foreach (var block in host.GetVisualDescendants().OfType<Border>())
        {
            if (!block.Classes.Contains("sk") || !block.IsEffectivelyVisible || block.TransformToVisual(this) is not { } transform)
                continue;
            var rect = new Rect(block.Bounds.Size).TransformToAABB(transform);
            if (rect.Right < left || rect.Left > left + band)
                continue;
            using (context.PushClip(new RoundedRect(rect, block.CornerRadius)))
                context.FillRectangle(brush, rect);
        }
    }
}
