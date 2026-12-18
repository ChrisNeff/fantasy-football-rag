namespace FantasyFootballRag.Tracing;

/// <summary>One retrieved chunk as the model saw it, in rank order (Rank 1 = SRC-1).</summary>
public record TraceChunk(
    int Rank,
    string? Id,
    double? Score,
    string SourceType,
    string? Player,
    string? Team,
    int? Week,
    string? Section,
    string Content
);

/// <summary>
/// One question through the RAG pipeline: everything needed to judge a failure later without
/// re-running it. Exactly one of Answer / Error is set. Written as one JSON line per question.
/// </summary>
public record TraceRecord(
    int SchemaVersion,
    string TraceId,
    string SessionId,
    int Turn,
    DateTimeOffset Timestamp,
    string Question,
    string Mode,
    int TopK,
    string? Filter,
    string ChatModel,
    string SystemPromptHash,
    int HistoryTurns,
    IReadOnlyList<TraceChunk> Chunks,
    string? UserMessage,
    string? Answer,
    string? Error,
    long RetrievalMs,
    long GenerationMs
);
