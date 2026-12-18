using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FantasyFootballRag.Retrieval;

namespace FantasyFootballRag.Tracing;

/// <summary>
/// Appends one <see cref="TraceRecord"/> per line (JSONL) to eval/traces/trace-{session}.jsonl.
/// Flushes every write so a crash mid-session still leaves every finished trace on disk.
/// </summary>
public sealed class TraceWriter : IDisposable
{
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
        // Keep apostrophes (Ja'Marr, Amon-Ra St. Brown) readable instead of '.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly StreamWriter _writer;

    public string SessionId { get; }
    public string Path { get; }

    public TraceWriter(string directory, DateTimeOffset startedAt)
    {
        SessionId = startedAt.ToString("yyyyMMdd-HHmmss");
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.Combine(directory, $"trace-{SessionId}.jsonl");
        _writer = new StreamWriter(Path, append: false, new UTF8Encoding(false))
        {
            AutoFlush = true,
        };
    }

    public void Write(TraceRecord record) =>
        _writer.WriteLine(JsonSerializer.Serialize(record, JsonOptions));

    /// <summary>Maps retrieval output to trace chunks, numbering ranks from 1 to match SRC-n.</summary>
    public static List<TraceChunk> ToTraceChunks(IReadOnlyList<ChunkResult> chunks) =>
        chunks
            .Select(
                (c, i) =>
                    new TraceChunk(
                        i + 1,
                        c.Id,
                        c.Score,
                        c.SourceType,
                        c.Player,
                        c.Team,
                        c.Week,
                        c.Section,
                        c.Content
                    )
            )
            .ToList();

    /// <summary>Short stable fingerprint so a prompt change shows up in the traces.</summary>
    public static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8].ToLowerInvariant();

    public void Dispose() => _writer.Dispose();
}
