# Architecture

## Service Roles

Two Azure services, strict division of labor — neither can do the other's job:

| | Microsoft Foundry | Azure AI Search |
|---|---|---|
| **Job** | Models: turn text into vectors or answers | Memory + ranking: store chunks, retrieve by relevance |
| **Used at ingest** | `text-embedding-3-small` embeds every chunk | Stores chunk documents (text + 1536-dim vector + metadata) |
| **Used at query** | Embeds the question (same deployment — vectors must share geometry); `gpt-5-mini` writes the grounded answer | BM25 keyword + HNSW vector + RRF fusion → Top-K chunks; exact filters over typed fields |
| **Never does** | Ranking, storage, filtering | Understanding or generating text |

The LLM has no access to the corpus and can't rank it; Search can't read a sentence. RAG is the seam between them.

## Data Flow

```mermaid
flowchart TD
    subgraph Corpus
        A1[Stats CSV]
        A2[Articles Markdown]
    end

    subgraph Ingestion["Ingestion (just ingest)"]
        B1["StatsChunker<br/>player-week rows + season totals"]
        B2["ArticleChunker<br/>split on ## / ### headers"]
        C["Chunk records"]
        D["Embed<br/>text-embedding-3-small"]
    end

    E[("Azure AI Search<br/>hybrid index")]

    subgraph QueryTime["Query time (just chat)"]
        F["User question"]
        G["HybridRetriever<br/>keyword + vector, RRF, top 3"]
        H["ContextFormatter<br/>question + SRC blocks"]
        I["AIAgent (Agent Framework)<br/>gpt-5-mini"]
        J["Answer with SRC citations"]
        T["Session log + JSONL trace"]
    end

    A1 --> B1 --> C
    A2 --> B2 --> C
    C --> D --> E
    F --> G
    E --> G --> H --> I --> J
    J --> T
```

### Query Flow Detail

```mermaid
sequenceDiagram
    participant U as User (console)
    participant C as ChatCommand
    participant R as HybridRetriever
    participant F as Foundry
    participant S as Azure AI Search
    participant A as AIAgent

    U->>C: question
    C->>R: RetrieveAsync(question, hybrid, top 3)
    R->>F: embed question
    F-->>R: vector
    R->>S: keyword + vector search
    S-->>R: chunks ranked by RRF
    R-->>C: chunks
    C->>A: RunAsync(history + question with SRC blocks)
    A->>F: chat completion (system prompt + messages)
    F-->>A: answer
    A-->>C: AgentResponse
    C->>C: write trace and session log, append to history
    C-->>U: answer citing SRC ids
```

History keeps each earlier turn's retrieved chunks, so the prompt grows with the session.

## Decisions

The larger decisions have records in `docs/adr/`:
[orchestration](adr/0001-microsoft-agent-framework.md),
[retrieval](adr/0002-hybrid-search-rrf-top-3.md) and
[chunking and embedding](adr/0003-app-owned-chunking-and-embedding.md).

| Decision | Choice | Rationale |
|---|---|---|
| Chunking — stats | One text record per player-week, plus a season total per player | Atomic, retrievable, matches the data's natural grain |
| Chunking — articles | Structural split on `##`/`###` headers | Honors author structure, clean topic boundaries |
| Chunk size | ~800 chars (500–1500 range) | See `docs/chunking-decisions.md` |
| Overlap | 10–20% on prose only | Avoids mid-thought cuts; not needed on stat records |
| Embedding | `text-embedding-3-small` (start) | Cost/perf default; upgrade to `3-large` only if recall falls short |
| Ingestion embedding | App code owns embed + index (not integrated vectorization) | Full control while the W2 pipeline shape was still being worked out; integrated vectorization (embedding skill on the indexer) is a future simplification — also structurally closes the same-deployment-for-query-and-corpus risk by construction instead of by discipline |
| Search | Hybrid (keyword + vector) | Keyword for exact names, vector for semantic intent |
| Reranking | RRF fusion only, no semantic reranker | Free-tier Azure AI Search has no semantic ranker; RRF fuses the hybrid legs by rank. Standard tier adds a cross-encoder semantic reranker plus captions/answers — documented upgrade path, not yet needed at this corpus size |
| Top-K | 3–5 chunks | Start at 3, expand to 5 if answers miss context |
| Orchestration | Microsoft Agent Framework + raw Azure AI Search SDK | Agent Framework (Semantic Kernel's successor) for the chat call, raw SDK for full hybrid-search control. The Semantic Kernel version is on `archive/semantic-kernel` |
| Platform | Microsoft Foundry, keyless (`DefaultAzureCredential`) | Unified deploys/grounding/evals; needs the Cognitive Services OpenAI User RBAC role |
| LLM | `gpt-5-mini` (GlobalStandard) | `gpt-4o`/`4.1-mini` are deprecated in `eastus2` — verified Wk1 |
| UI | Console (MVP) | Fastest path to a working system |
| Phase 3 target | Agents built on Microsoft Agent Framework | Builds on the same `AIAgent` used by the chat loop |
| Entity extraction | None — typed fields are hand-promoted, not ML-extracted | See "Typed Entities" below; revisit only if W5 eval shows filtered article retrieval failing |

## Typed Entities (deliberately absent)

Stat chunks carry typed fields (`Player`, `Team`, `Week`); article chunks carry `Player: null`. This is by design, not omission:

- **We use the push model.** Azure AI Search's entity recognition ("AI enrichment" skillsets — People/Orgs/Locations tags) only runs in the *pull* model, where an Azure indexer crawls a data source. Our pipeline pushes documents itself, so no skillset ever executes. Owning the chunking strategy is the point; enrichment also costs extra and fights the Free tier.
- **Stat fields are promoted deterministically.** `StatsChunker` reads `Player`/`Team`/`Week` straight from CSV columns — structured-source typing beats any entity recognizer.
- **Article chunks don't need entity tags to be findable.** Names live in the chunk *text*, and the keyword leg of hybrid search matches them (verified: a "Justin Jefferson" query surfaces the WR-roundup chunk despite `Player: null`).

**When to revisit:** if the W5 eval shows article retrieval underperforming on *filtered* queries (e.g., `Week eq 14 and SourceType eq 'article'`), add an entity-tagging pass at ingest (LLM extraction or roster-based matching) — an eval-driven upgrade, not a default. The fully entity-shaped version of this data is Phase 2 (Databricks schema) and Phase 3 (agent tools over structured entities).

## Code Structure

A single console project. `src/Program.cs` is a top-level-statements `switch` on the first
argument that dispatches to a command class.

| Folder | Contents |
|---|---|
| `src/Commands/Ingestion/` | `load` and `ingest` |
| `src/Commands/Interactive/` | `model`, `query` and `chat` |
| `src/Ingestion/` | `StatsChunker`, `ArticleChunker`, `Chunk`, `ChunkDocument` (index schema), `SearchIndexer` |
| `src/Retrieval/` | `IRetriever`, `HybridRetriever`, `ContextFormatter` (system prompt and SRC blocks) |
| `src/Foundry/` | `FoundryClientFactory` and stub mode |
| `src/Tracing/` | `TraceWriter`, `TraceRecord` |

```mermaid
flowchart LR
    P["Program.cs"] --> ING["IngestCommand"]
    P --> CHAT["ChatCommand"]
    P --> Q["QueryCommand"]

    ING --> CHUNK["StatsChunker<br/>ArticleChunker"]
    ING --> IDX["SearchIndexer"]
    CHAT --> RET["IRetriever<br/>HybridRetriever"]
    Q --> RET
    CHAT --> AG["AIAgent"]
    CHAT --> TR["TraceWriter"]

    ING --> FAC["FoundryClientFactory"]
    CHAT --> FAC
    Q --> FAC
    IDX --> AAIS[("Azure AI Search")]
    RET --> AAIS
```

## Config

`src/appsettings.json` is the primary source (endpoint + deployment/index names — safe to
commit, no secrets, since auth is keyless). Environment variables (`Foundry__Endpoint`,
`Foundry__ChatDeployment`, `Search__Endpoint`, `Search__IndexName`) override it, read via
`Microsoft.Extensions.Configuration`.

## Auth

Keyless everywhere — `DefaultAzureCredential`: local `az login` session in dev, managed identity
in Azure. **Never introduce API keys/secrets** for Foundry or Azure AI Search.

## Data

- `data/sample-corpus/` — committed, tiny, keeps `load`/`ingest` runnable out of the box.
- `data/corpus/` — the 2024 season corpus used by the eval. Stats from nflverse (CC BY 4.0).

## Related Docs

- `docs/goals.md` — why this project exists, success criteria, milestones
- `docs/use-cases.md` — what the system actually needs to do
- `docs/chunking-decisions.md` — full chunking rules, read before touching `src/Ingestion/`
- `docs/data-sources.md` — candidate NFL stats/news data sources
- `docs/w2-ingestion-plan.md` — the as-built ingestion pipeline design
