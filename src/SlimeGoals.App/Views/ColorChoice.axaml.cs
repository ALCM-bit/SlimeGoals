using Avalonia;
using Avalonia.Controls;

namespace SlimeGoals.App.Views;

public partial class ColorChoice : UserControl
{
    private const double SwatchSize = 44;
    private const double SwatchGap = 8;

    /// <summary>
    /// Folga somada à largura da linha: na escala fracionária o arredondamento de layout alarga cada bolinha (44 dp viram
    /// 116 px a 2,625×), e sem ela a última da linha cai para a seguinte. Menor que uma bolinha mais o espaço (52).
    /// </summary>
    public const double RoundingSlack = 4;

    public ColorChoice() => InitializeComponent();

    /// <summary>
    /// A largura das linhas de bolinhas para o espaço disponível: até sete por linha, e cinco quando caberiam seis, porque
    /// as 13 (12 cores + a personalizada) em linhas de seis deixam a última sozinha.
    /// </summary>
    public static double SwatchRowWidth(double available)
    {
        var columns = double.IsInfinity(available) ? 7 : (int)Math.Floor((available + SwatchGap) / (SwatchSize + SwatchGap));
        columns = Math.Clamp(columns, 1, 7);
        if (columns == 6)
            columns = 5;
        return (columns * SwatchSize) + ((columns - 1) * SwatchGap);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        SwatchList.MaxWidth = SwatchRowWidth(availableSize.Width - Padding.Left - Padding.Right) + RoundingSlack;
        return base.MeasureOverride(availableSize);
    }
}
