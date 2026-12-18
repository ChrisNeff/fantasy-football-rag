namespace FantasyFootballRag.Retrieval;

/// <summary>
/// Seam over chunk retrieval so ChatCommand can run without Azure AI Search (tests pass a fake).
/// </summary>
public interface IRetriever
{
    Task<List<ChunkResult>> RetrieveAsync(
        string question,
        string mode = "hybrid",
        int topK = 3,
        string? filter = null
    );
}
