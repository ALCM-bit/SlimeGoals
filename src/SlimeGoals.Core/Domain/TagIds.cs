namespace SlimeGoals.Core.Domain;

/// <summary>
/// Ids derivados (UUID v5 com SHA-256 sobre UTF-8): o mesmo nome gera o mesmo id em qualquer
/// aparelho, então a tag e a ligação convergem sem coordenação.
/// </summary>
public static class TagIds
{
    /// <summary>Id da tag de um nome já normalizado.</summary>
    public static Guid ForTag(string normalizedName) => DerivedIds.FromText("slimegoals:tag:" + normalizedName);

    /// <summary>Id da ligação entre uma meta e uma tag (nome já normalizado).</summary>
    public static Guid ForLink(Guid goalId, string normalizedName) =>
        DerivedIds.FromText("slimegoals:goal-tag:" + goalId.ToString("D") + ":" + normalizedName);
}
