using System.Globalization;

namespace SlimeGoals.Core.Domain;

/// <summary>
/// Cor de uma meta ou de uma tag, em RGB (spec Cores_barra_e_Pomodoro_v1 §5.1). O texto é sempre <c>#RRGGBB</c>, com os
/// algarismos em maiúsculas. A paleta tem 12 cores; as quatro primeiras são as do app até a 0.15 (spec §11).
/// </summary>
public readonly record struct GoalColor(byte R, byte G, byte B)
{
    public static readonly GoalColor Purple = new(0xB9, 0xA3, 0xF0);
    public static readonly GoalColor Pink = new(0xF0, 0xA3, 0xC4);
    public static readonly GoalColor Amber = new(0xE8, 0xB8, 0x6D);
    public static readonly GoalColor Green = new(0x7F, 0xD1, 0xAE);
    public static readonly GoalColor Blue = new(0x8F, 0xB4, 0xF0);
    public static readonly GoalColor Cyan = new(0x7F, 0xC9, 0xD6);
    public static readonly GoalColor Coral = new(0xF2, 0xA3, 0x91);
    public static readonly GoalColor Yellow = new(0xE6, 0xD4, 0x7A);
    public static readonly GoalColor Lime = new(0xB5, 0xD6, 0x7F);
    public static readonly GoalColor Magenta = new(0xD9, 0xA3, 0xF0);
    public static readonly GoalColor Sand = new(0xD6, 0xC2, 0xA3);
    public static readonly GoalColor Gray = new(0xB4, 0xB0, 0xC2);

    /// <summary>As 12 cores na ordem em que o seletor as mostra e a tag nova as escolhe.</summary>
    public static IReadOnlyList<GoalColor> Palette { get; } =
        [Purple, Pink, Amber, Green, Blue, Cyan, Coral, Yellow, Lime, Magenta, Sand, Gray];

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    /// <exception cref="FormatException">O texto não é <c>#</c> seguido de seis algarismos hexadecimais.</exception>
    public static GoalColor Parse(string text) =>
        TryParse(text, out var color) ? color : throw new FormatException($"Cor inválida: {text}.");

    public static bool TryParse(string? text, out GoalColor color)
    {
        color = default;
        if (text is not { Length: 7 } || text[0] != '#')
            return false;
        // HexNumber aceita espaços nas pontas; o tamanho fixo e o teste de cada algarismo recusam os dois
        foreach (var c in text.AsSpan(1))
            if (!char.IsAsciiHexDigit(c))
                return false;
        var rgb = int.Parse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        color = new GoalColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    /// <summary>
    /// A cor dos nomes de antes do RGB: <c>Purple</c> nos formatos 1 a 3 da sincronização e <c>purple</c> no banco até a
    /// migração 011. Sem diferença de maiúsculas.
    /// </summary>
    /// <exception cref="FormatException">Nenhuma das quatro cores antigas.</exception>
    public static GoalColor FromLegacyName(string name) => name.ToLowerInvariant() switch
    {
        "purple" => Purple,
        "pink" => Pink,
        "amber" => Amber,
        "green" => Green,
        _ => throw new FormatException($"Cor desconhecida: {name}."),
    };
}
