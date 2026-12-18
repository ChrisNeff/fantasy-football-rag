using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FantasyFootballRag.Foundry;

/// <summary>
/// Fake Foundry endpoint, plugged in at the HTTP layer so the real Azure OpenAI SDK code runs
/// unchanged. Answers /chat/completions from <see cref="StubFoundryConfig"/> rules and
/// /embeddings with a deterministic pseudo-vector (same text, same vector; no semantic meaning).
/// </summary>
public sealed class StubFoundryHandler : HttpMessageHandler
{
    private const string QuestionMarker = "QUESTION:";
    private readonly StubFoundryConfig _config;

    public StubFoundryHandler(StubFoundryConfig config) => _config = config;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        string path = request.RequestUri?.AbsolutePath ?? "";
        string body = request.Content is null
            ? ""
            : await request.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(body.Length == 0 ? "{}" : body);

        if (path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return Chat(doc.RootElement);
        if (path.EndsWith("/embeddings", StringComparison.OrdinalIgnoreCase))
            return Embeddings(doc.RootElement);

        return Json(
            HttpStatusCode.NotFound,
            new
            {
                error = new { code = "stub_not_found", message = $"Stub has no route for {path}" },
            }
        );
    }

    private HttpResponseMessage Chat(JsonElement request)
    {
        string question = ExtractQuestion(request);
        var rule = _config.Rules.FirstOrDefault(r =>
            r.Match.Length > 0 && question.Contains(r.Match, StringComparison.OrdinalIgnoreCase)
        );

        if (rule?.Status is int status)
            return Json(
                (HttpStatusCode)status,
                new { error = new { code = "stub_error", message = $"Stubbed failure ({status})" } }
            );

        return Json(
            HttpStatusCode.OK,
            new
            {
                id = "stub-chat",
                @object = "chat.completion",
                created = 0,
                model = "stub",
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        finish_reason = "stop",
                        message = new
                        {
                            role = "assistant",
                            content = rule?.Answer ?? _config.DefaultAnswer,
                        },
                    },
                },
                usage = new
                {
                    prompt_tokens = 0,
                    completion_tokens = 0,
                    total_tokens = 0,
                },
            }
        );
    }

    private HttpResponseMessage Embeddings(JsonElement request)
    {
        // "input" is one string (query) or an array of strings (ingest batches)
        var inputs = new List<string>();
        if (request.TryGetProperty("input", out var input))
        {
            if (input.ValueKind == JsonValueKind.String)
                inputs.Add(input.GetString() ?? "");
            else if (input.ValueKind == JsonValueKind.Array)
                inputs.AddRange(input.EnumerateArray().Select(e => e.GetString() ?? ""));
        }

        // The SDK asks for "base64" (little-endian float32 bytes); honor that, else send a JSON array
        bool base64 =
            request.TryGetProperty("encoding_format", out var fmt) && fmt.GetString() == "base64";

        return Json(
            HttpStatusCode.OK,
            new
            {
                @object = "list",
                model = "stub",
                data = inputs.Select(
                    (text, i) =>
                        new
                        {
                            @object = "embedding",
                            index = i,
                            embedding = base64 ? (object)ToBase64(Vector(text)) : Vector(text),
                        }
                ),
                usage = new { prompt_tokens = 0, total_tokens = 0 },
            }
        );
    }

    /// <summary>
    /// The chat loop wraps the question as "CONTEXT: ... QUESTION: ...". Rules match only the
    /// question part, so a rule for "Jefferson" is not triggered by a chunk that mentions him.
    /// </summary>
    private static string ExtractQuestion(JsonElement request)
    {
        string last = "";
        if (request.TryGetProperty("messages", out var messages))
        {
            foreach (var m in messages.EnumerateArray())
            {
                if (m.GetProperty("role").GetString() != "user")
                    continue;
                var content = m.GetProperty("content");
                last =
                    content.ValueKind == JsonValueKind.String
                        ? content.GetString() ?? ""
                        : string.Concat(
                            content
                                .EnumerateArray()
                                .Where(p => p.TryGetProperty("text", out _))
                                .Select(p => p.GetProperty("text").GetString())
                        );
            }
        }
        int at = last.LastIndexOf(QuestionMarker, StringComparison.Ordinal);
        return (at >= 0 ? last[(at + QuestionMarker.Length)..] : last).Trim();
    }

    private static string ToBase64(float[] v)
    {
        var bytes = new byte[v.Length * sizeof(float)];
        Buffer.BlockCopy(v, 0, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    /// <summary>Unit-length vector derived from a SHA-256 seed: deterministic, no semantics.</summary>
    private float[] Vector(string text)
    {
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        var rng = new Random(BitConverter.ToInt32(seed, 0));
        var v = new float[_config.EmbeddingDimensions];
        double norm = 0;
        for (int i = 0; i < v.Length; i++)
        {
            v[i] = (float)(rng.NextDouble() * 2 - 1);
            norm += v[i] * v[i];
        }
        float scale = (float)(1 / Math.Sqrt(norm));
        for (int i = 0; i < v.Length; i++)
            v[i] *= scale;
        return v;
    }

    // Relaxed escaping matters: the default encoder writes "+" in base64 as \u002B, and the SDK
    // decodes the raw bytes of an embedding string without unescaping it
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static HttpResponseMessage Json(HttpStatusCode status, object payload) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload, JsonOptions),
                Encoding.UTF8,
                "application/json"
            ),
        };
}
