using System.Text.Json;
using System.Text.Json.Serialization;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.Infrastructure.Data;

/// <summary>
/// Etapas da meta na coluna <c>goals.steps</c>: <c>[{"id":"…","text":"…"}]</c>, na ordem.
/// Contexto gerado, sem reflexão, por causa do trimming no Android.
/// </summary>
internal static partial class StepsJson
{
    public static string Write(IReadOnlyList<GoalStep> steps) =>
        JsonSerializer.Serialize([.. steps.Select(s => new StepDto { Id = s.Id.ToString("D"), Text = s.Text })],
            StepsJsonContext.Default.ListStepDto);

    /// <summary>Lança <see cref="FormatException"/> se o texto não for uma lista de etapas válida (linha inválida para o RowReader).</summary>
    public static IReadOnlyList<GoalStep> Read(string json)
    {
        try
        {
            var dtos = JsonSerializer.Deserialize(json, StepsJsonContext.Default.ListStepDto)
                       ?? throw new FormatException("Etapas inválidas: valor nulo.");
            return dtos.Count == 0
                ? []
                : [.. dtos.Select(d => new GoalStep(
                    Guid.ParseExact(d.Id ?? throw new FormatException("Etapa sem id."), "D"),
                    d.Text ?? throw new FormatException("Etapa sem texto.")))];
        }
        catch (JsonException e)
        {
            throw new FormatException($"Etapas inválidas: {e.Message}", e);
        }
    }

    internal sealed class StepDto
    {
        public string? Id { get; set; }
        public string? Text { get; set; }
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(List<StepDto>))]
    internal sealed partial class StepsJsonContext : JsonSerializerContext;
}
