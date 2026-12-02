using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.Converters;

/// <summary>
/// Os tons que a tela tira da cor de uma meta ou tag (spec Cores_barra_e_Pomodoro_v1 §5.1). A cor em si é o tom forte
/// (traço, ícone, bolinha); o fundo suave tem o mesmo matiz, saturação até 0,33 e luminosidade 0,18, que reproduz os
/// fundos das quatro cores antigas sobre o tema escuro.
/// </summary>
public static class GoalColorTones
{
    private const double BackgroundSaturation = 0.33;
    private const double BackgroundLightness = 0.18;

    /// <summary>Valor (HSV) mínimo de uma cor personalizada: abaixo disso ela some no fundo escuro.</summary>
    public const double MinValue = 0.70;

    private static readonly ConcurrentDictionary<GoalColor, IBrush> Brushes = new();

    private static readonly Dictionary<GoalColor, string> Names = new()
    {
        [GoalColor.Purple] = "Roxo",
        [GoalColor.Pink] = "Rosa",
        [GoalColor.Amber] = "Âmbar",
        [GoalColor.Green] = "Verde",
        [GoalColor.Blue] = "Azul",
        [GoalColor.Cyan] = "Ciano",
        [GoalColor.Coral] = "Coral",
        [GoalColor.Yellow] = "Amarelo",
        [GoalColor.Lime] = "Lima",
        [GoalColor.Magenta] = "Magenta",
        [GoalColor.Sand] = "Areia",
        [GoalColor.Gray] = "Cinza",
    };

    public static GoalColor Background(GoalColor color)
    {
        var hsl = ToAvalonia(color).ToHsl();
        return FromAvalonia(new HslColor(1, hsl.H, Math.Min(BackgroundSaturation, hsl.S), BackgroundLightness).ToRgb());
    }

    /// <summary>A cor com valor (HSV) de pelo menos <see cref="MinValue"/>; matiz e saturação ficam.</summary>
    public static GoalColor Legible(GoalColor color)
    {
        var hsv = ToAvalonia(color).ToHsv();
        return hsv.V >= MinValue ? color : FromAvalonia(new HsvColor(1, hsv.H, hsv.S, MinValue).ToRgb());
    }

    /// <summary>O nome na paleta (para o leitor de tela e a dica); fora dela, "Personalizada".</summary>
    public static string NameOf(GoalColor color) => Names.GetValueOrDefault(color, "Personalizada");

    /// <summary>Pincel sólido da cor, um por cor (a tela pede o mesmo pincel a cada cartão).</summary>
    public static IBrush Brush(GoalColor color) => Brushes.GetOrAdd(color, c => new ImmutableSolidColorBrush(ToAvalonia(c)));

    public static Color ToAvalonia(GoalColor color) => Color.FromRgb(color.R, color.G, color.B);

    /// <summary>A cor sem o alfa: a meta não tem transparência.</summary>
    public static GoalColor FromAvalonia(Color color) => new(color.R, color.G, color.B);
}
