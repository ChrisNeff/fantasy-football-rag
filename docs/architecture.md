# Architecture

## Service Roles

Two Azure services, strict division of labor — neither can do the other's job:

| | Microsoft Foundry | Azure AI Search |
|---|---|---|
| **Job** | Models: turn text into vectors or answers | Memory + ranking: store chunks, retrieve by relevance |
| **Used at ingest** | `text-embedding-3-small` embeds every chunk | Stores chunk documents (text + 1536-dim vector + metadata) |
| **Used at query** | Embeds the question (same deployment — vectors must share geometry); `gpt-5-mini` writes the grounded answer (W4) | BM25 keyword + HNSW vector + RRF fusion → Top-K chunks; exact filters over typed fields |
| **Never does** | Ranking, storage, filtering | Understanding or generating text |

The LLM has no access to the corpus and can't rank it; Search can't read a sentence. RAG is the seam between them.

## Data Flow

```
Stats (CSV) + Articles (Markdown)
        │
        ▼  [Ingestion]  chunk → embed → index        (W2 — done)
  Azure AI Search
        │
   Query ──► hybrid retrieve Top-K ──► grounded prompt ──► gpt-5-mini ──► Answer   (W3–W4)
```

```mermaid
flowchart TD
    subgraph Corpus
        A1[Stats CSV]
        A2[Articles Markdown]
    end

    subgraph Ingestion["Ingestion (W2 — done)"]
        B1["StatsChunker<br/>one record per player-week"]
        B2["ArticleChunker<br/>split on ## / ### headers"]
        C["Chunk records"]
        D["Embed<br/>text-embedding-3-small"]
    end

    E[("Azure AI Search<br/>hybrid index")]

    subgraph QueryTime["Query Time (W3–W4)"]
        F["User question"]
        G["Hybrid retrieve<br/>Top-K chunks"]
        H["Grounded prompt<br/>CRISP-LO"]
        I["gpt-5-mini"]
        J["Answer + citations"]
    end

    A1 --> B1 --> C
    A2 --> B2 --> C
    C --> D --> E
    F --> G
    E --> G --> H --> I --> J
```

### Query Flow Detail (W3–W4, not yet built)

```mermaid
sequenceDiagram
    participant U as "User (console)"
    participant P as Program.cs
    participant S as "Azure AI Search"
    participant M as "gpt-5-mini (Foundry)"

    U->>P: ask a question
    P->>S: hybrid retrieve (keyword + vector, Top-K)
    S-->>P: ranked chunks
    P->>M: CRISP-LO prompt (question + cited chunks)
    M-->>P: answer JSON (claims cited by chunk ID, or "Unknown")
    P-->>U: answer + source chunk IDs
```

## Decisions

| Decision | Choice | Rationale |
|---|---|---|
| Chunking — stats | One text record per player-week | Atomic, retrievable, matches the data's natural grain |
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

- **Single-file console app** (`src/Program.cs`) — a top-level-statements `switch` on `args[0]`
  dispatches to command handlers (`RunModelCheck`, `RunCorpusLoad`, `RunIngest`, ...). New
  commands follow this pattern until it outgrows a single file.
- **`src/Ingestion/`** — the chunk → embed → index pipeline: `Chunk.cs` (source-agnostic record),
  `StatsChunker.cs` / `ArticleChunker.cs` (per-source chunking rules), `ChunkDocument.cs`
  (the `FieldBuilder`-attributed POCO actually uploaded to the index), `SearchIndexer.cs`
  (index creation + embed/upload orchestration). Full build rationale in
  `docs/w2-ingestion-plan.md`.

```mermaid
flowchart LR
    P["Program.cs<br/>(RunIngest)"] --> STAT["StatsChunker"]
    P --> ART["ArticleChunker"]
    STAT --> CH["Chunk<br/>(source-agnostic record)"]
    ART --> CH
    CH --> IDX["SearchIndexer"]
    IDX -->|EnsureIndexAsync| SCHEMA["ChunkDocument<br/>(FieldBuilder POCO)"]
    IDX -->|EmbedAndUploadAsync| AAIS[("Azure AI Search")]
    SCHEMA --> AAIS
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
- `data/corpus/` — full season snapshot, gitignored. **Never commit this.**

## Related Docs

- `docs/goals.md` — why this project exists, success criteria, milestones
- `docs/use-cases.md` — what the system actually needs to do
- `docs/chunking-decisions.md` — full chunking rules, read before touching `src/Ingestion/`
- `docs/data-sources.md` — candidate NFL stats/news data sources
- `docs/w2-ingestion-plan.md` — the as-built ingestion pipeline design
