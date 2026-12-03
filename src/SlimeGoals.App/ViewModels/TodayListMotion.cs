namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Tempos da partida de uma meta entre as vistas do Hoje (spec Concluídas no Hoje §4, "A animação"). O ViewModel conta o
/// tempo das fases; a View usa os mesmos valores nas transições, para as duas andarem juntas.
/// </summary>
public static class TodayListMotion
{
    /// <summary>A barra termina de encher ou esvaziar.</summary>
    public static readonly TimeSpan BarFill = TimeSpan.FromMilliseconds(300);

    /// <summary>Com a barra cheia (ou vazia), o cartão fica no lugar para a pessoa ver o resultado.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(300);

    /// <summary>O cartão esmaece e a altura dele se fecha; também o tempo em que o cartão que chega cresce.</summary>
    public static readonly TimeSpan Collapse = TimeSpan.FromMilliseconds(350);

    /// <summary>O quadro de destino pulsa uma vez.</summary>
    public static readonly TimeSpan Pulse = TimeSpan.FromMilliseconds(400);

    /// <summary>Da mudança de vista ao fim da partida: barra, pausa e fechamento.</summary>
    public static TimeSpan Departure => BarFill + Hold + Collapse;
}
