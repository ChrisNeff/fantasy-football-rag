using System.Text.Json;

namespace FantasyFootballRag.Foundry;

/// <summary>
/// One canned chat result. First rule whose Match is found (case-insensitive) in the question
/// wins. Set Answer for a normal reply, or Status (e.g. 429, 500) to simulate a model failure.
/// </summary>
public record StubRule(string Match, string? Answer = null, int? Status = null);

/// <summary>Contents of the stub file (eval/stubs/foundry-stub.json by default).</summary>
public class StubFoundryConfig
{
    public const string DefaultPath = "eval/stubs/foundry-stub.json";

    /// <summary>Reply when no rule matches. Defaults to the grounded refusal the prompt demands.</summary>
    public string DefaultAnswer { get; set; } = "I don't have that information in my dataset.";

    public List<StubRule> Rules { get; set; } = [];

    /// <summary>Must match the index's vector field (text-embedding-3-small = 1536).</summary>
    public int EmbeddingDimensions { get; set; } = 1536;

    public static StubFoundryConfig Load(string path)
    {
        if (!File.Exists(path))
            return new StubFoundryConfig();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<StubFoundryConfig>(File.ReadAllText(path), options)
            ?? new StubFoundryConfig();
    }
}
