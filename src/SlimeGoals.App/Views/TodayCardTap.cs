using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace SlimeGoals.App.Views;

/// <summary>
/// Onde o toque no cartão de Hoje (e na linha do desktop) abre os detalhes da meta (specs/Descricao_e_etapas_v1.md §4.6):
/// em toda parte, menos nos botões (+, −, ▶, ■, ✓, ✕, "⋯", "+N" das tags), nos campos de texto e nos painéis que já
/// se abrem dentro do cartão (classe <c>card-panels</c>).
/// </summary>
public static class TodayCardTap
{
    /// <summary>
    /// Verdadeiro se o toque que nasceu em <paramref name="source"/> abre os detalhes de <paramref name="card"/>: nada,
    /// entre os dois, é botão (inclusive o de alternar), campo de texto ou painel do cartão. Falso também se
    /// <paramref name="source"/> não está dentro do cartão.
    /// </summary>
    public static bool OpensDetails(Visual source, Visual card)
    {
        for (Visual? at = source; at is not null; at = at.GetVisualParent())
        {
            if (at == card)
                return true;
            if (at is Button or TextBox || at.Classes.Contains("card-panels"))
                return false;
        }
        return false;
    }
}
