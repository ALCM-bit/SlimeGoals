using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Sync;

namespace SlimeGoals.Infrastructure.Tests.Sync;

/// <summary>O conteúdo de uma meta como um aparelho antigo o mandaria: do formato 1 ao 3, a cor vai pelo nome.</summary>
internal static class LegacyPayload
{
    public static string Encode(Goal goal, int version)
    {
        var json = SyncCodec.Encode(goal);
        return version >= 4 ? json : json.Replace($"\"color\":\"{goal.Color}\"", $"\"color\":\"{NameOf(goal.Color)}\"");
    }

    private static string NameOf(GoalColor color) =>
        color == GoalColor.Purple ? "Purple"
        : color == GoalColor.Pink ? "Pink"
        : color == GoalColor.Amber ? "Amber"
        : color == GoalColor.Green ? "Green"
        : throw new InvalidOperationException($"{color} não existia antes do formato 4.");
}
