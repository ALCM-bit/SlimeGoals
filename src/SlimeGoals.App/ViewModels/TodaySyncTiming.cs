namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Tempos da abertura e da faixa de sincronização do Hoje (spec Abertura e sincronização §4). O ViewModel conta o tempo
/// da espera e da faixa; a View usa <see cref="SkeletonFade"/> na troca do esqueleto pelos dados.
/// </summary>
public static class TodaySyncTiming
{
    /// <summary>Quanto o Hoje espera o ciclo da abertura com o esqueleto, contado da primeira exibição.</summary>
    public static readonly TimeSpan OpeningLimit = TimeSpan.FromMilliseconds(1500);

    /// <summary>Na volta ao app, a faixa só aparece se o ciclo passar disto, contado do começo dele.</summary>
    public static readonly TimeSpan ReturnThreshold = TimeSpan.FromMilliseconds(500);

    /// <summary>Quanto o aviso "Não deu para sincronizar agora" fica na tela.</summary>
    public static readonly TimeSpan FailureNotice = TimeSpan.FromSeconds(4);

    /// <summary>Na volta ao app, o prazo em que um ciclo que comece (ou uma falha que tenha acabado) conta como o da volta.</summary>
    public static readonly TimeSpan ReturnWindow = TimeSpan.FromSeconds(2);

    /// <summary>O esmaecimento do esqueleto para os dados.</summary>
    public static readonly TimeSpan SkeletonFade = TimeSpan.FromMilliseconds(200);
}
