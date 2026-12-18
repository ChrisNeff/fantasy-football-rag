namespace FantasyFootballRag.Retrieval;

// Result record for retrieval — used by both query (print) and chat (RAG context).
// Id, Section and Score are optional so existing callers keep working; the tracer needs them
// to tell "right chunk never retrieved" apart from "retrieved but ignored".
public record ChunkResult(
    string Content,
    string? Player,
    string? Team,
    int? Week,
    string SourceType,
    string? Id = null,
    string? Section = null,
    double? Score = null
);
