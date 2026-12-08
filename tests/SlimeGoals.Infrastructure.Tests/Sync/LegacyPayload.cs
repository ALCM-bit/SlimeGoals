using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Sync;

namespace SlimeGoals.Infrastructure.Tests.Sync;

/// <summary>
/// O conteúdo de uma meta como um aparelho antigo o mandaria: do formato 1 ao 3, a cor vai pelo nome; do 1 ao 4, sem
/// descrição e sem etapas.
/// </summary>
internal static class LegacyPayload
{
    public static string Encode(Goal goal, int version)
    {
        var json = SyncCodec.Encode(SyncCodec.CarriesGoalDetails(version) ? goal : goal with { Description = null, Steps = [] });
        return version >= 4 ? json : json.Replace($"\"color\":\"{goal.Color}\"", $"\"color\":\"{NameOf(goal.Color)}\"");
    }

    private static string NameOf(GoalColor color) =>
        color == GoalColor.Purple ? "Purple"
        : color == GoalColor.Pink ? "Pink"
        : color == GoalColor.Amber ? "Amber"
        : color == GoalColor.Green ? "Green"
        : throw new InvalidOperationException($"{color} não existia antes do formato 4.");
}
