# fantasy-football-rag

A RAG system over a season of **NFL / fantasy football** data — player game logs plus
news/analysis articles. Ask natural-language questions ("How did Justin Jefferson perform
down the stretch in 2025?") and get accurate, grounded answers from the corpus.

See [`docs/goals.md`](docs/goals.md) for the full goal, success criteria, milestones, and
evaluation approach, and [`docs/use-cases.md`](docs/use-cases.md) for what the system needs
to do.

## Stack

- **Platform:** Microsoft Foundry — keyless auth via `DefaultAzureCredential` (no API keys)
- **Models:** `gpt-5-mini` (chat) + `text-embedding-3-small` (embeddings), deployed `GlobalStandard`
- **SDK:** `Azure.AI.OpenAI` 2.x against the Foundry endpoint
- **Orchestration:** Microsoft Agent Framework (`Microsoft.Agents.AI`) — an `AIAgent` over the chat deployment
- **Search:** Azure AI Search (hybrid: keyword + vector) — raw SDK for full hybrid-search control
- **Chunking:** stats = one record per player-week; articles = structural on `##`/`###` headers
- **Console UI:** [Spectre.Console](https://github.com/spectreconsole/spectre.console)

> The earlier Semantic Kernel version is kept on the
> [`archive/semantic-kernel`](https://github.com/ChrisNeff/fantasy-football-rag/tree/archive/semantic-kernel) branch.

## Architecture

```
Stats (CSV) + Articles (Markdown)
        │
        ▼  [Ingestion]  chunk → embed → index                    (W2)
  Azure AI Search
        │
   Query ──► hybrid retrieve Top-K                                (W3)
        │
   Chat  ──► retrieve → format SRC blocks → gpt-5-mini → answer  (W4)
```

Full architecture (decisions + rationale, code structure, config, auth, data-folder split) is
in [`docs/architecture.md`](docs/architecture.md).

## Project Structure

```
src/
  Program.cs           # CLI router
  Commands/
    Ingestion/         # load, ingest commands
    Interactive/       # model, query, chat commands
  Retrieval/           # HybridRetriever, ContextFormatter, ChunkResult
  Ingestion/           # ArticleChunker, StatsChunker, SearchIndexer
scripts/
  provision-foundry.sh   # stand up the Foundry resource + model deployments
  provision-search.sh    # stand up Azure AI Search (Free tier, roles-only auth)
  teardown-azure.sh      # delete the resource group when done
data/
  sample-corpus/     # tiny committed sample (articles/ + stats/) so `load` runs out of the box
  corpus/            # full season snapshot — NOT committed (see .gitignore)
docs/
  goals.md           # why this project exists, success criteria, milestones, evaluation
  use-cases.md       # what the system needs to do
  architecture.md    # decisions + rationale, code structure, config, auth
  chunking-decisions.md
  data-sources.md
  w2-ingestion-plan.md
```

## Stub mode (no Foundry calls)

Set `Foundry:Mode` to `Stub` to answer chat and embedding calls locally, so the pipeline,
tracing and error paths can be exercised without model access or cost:

```bash
Foundry__Mode=Stub just chat     # or: dotnet run --project src -- chat
```

- Chat replies come from `eval/stubs/foundry-stub.json` (override with `Foundry:StubFile`). Rules
  are checked top to bottom against the question only; the first `match` (case-insensitive
  substring) wins. A rule gives either an `answer` or a `status` (e.g. 429, 500) to simulate a
  model failure. No match returns `defaultAnswer`.
- Embeddings are deterministic pseudo-vectors (same text gives the same vector, no meaning), so
  in hybrid search only the keyword half is meaningful.
- Azure AI Search is **not** stubbed: `chat`, `query` and `ingest` still need the index and `az login`.
- Traces from stub runs record the model as `<deployment> (stub)`.

## Getting Started

> Prerequisites: .NET 10 SDK, Azure CLI (`az login`), a subscription that can create a Foundry resource.
> Optional: [`just`](https://github.com/casey/just) (`brew install just`) for the shortcuts below.

### With `just` (shortcut)

```bash
just provision         # stand up Foundry + model deployments
just provision-search  # stand up Azure AI Search (Free tier, roles-only auth)
just model             # keyless model call (W1 done-bar #2)
just load              # parse the sample corpus (W1 done-bar #3)
just ingest            # chunk + embed + index the sample corpus (W2)
just query "How did Jefferson perform in Week 14?"  # hybrid retrieval test (W3)
just chat                                           # grounded RAG chat loop (W4)
```

Run `just` with no args to list all recipes. Or do it the long way:

```bash
# 1. Provision Foundry (resource + gpt-5-mini + text-embedding-3-small, GlobalStandard)
./scripts/provision-foundry.sh

# 2. Provision Azure AI Search (Free tier, roles-only auth)
./scripts/provision-search.sh

# 3. Confirm src/appsettings.json points at your resource endpoints + deployment/index names
#    (endpoint + deployment/index names are NOT secrets — safe to commit, since auth is keyless)

# 4. Verify the keyless model call works (W1 done-bar #2)
dotnet run --project src -- model

# 5. Load + parse the corpus (W1 done-bar #3)
dotnet run --project src -- load

# 6. Chunk + embed + index the corpus into Azure AI Search (W2)
dotnet run --project src -- ingest

# 7. Test hybrid retrieval (W3)
dotnet run --project src -- query "Who had the most touchdowns?" hybrid

# 8. Start the grounded RAG chat loop (W4)
dotnet run --project src -- chat
```

Config lives in **`src/appsettings.json`** (committed — endpoints + deployment/index names only).
Environment variables (`Foundry__Endpoint`, `Foundry__ChatDeployment`, `Search__Endpoint`,
`Search__IndexName`) override it for CI/containers. There are **no API keys** —
`DefaultAzureCredential` uses your `az login` session locally and managed identity in Azure.

## Tearing down and rebuilding

```bash
just teardown   # or ./scripts/teardown-azure.sh; asks you to type the resource group name
```

This deletes the whole `ff-rag-rg` resource group: the Foundry resource, project and model
deployments, **and the Azure AI Search service with its index**.

Before you tear down, check that you still have the corpus files. `data/corpus/` is
gitignored, so a clone may hold only the 8-record sample, and the index cannot be rebuilt
from the sample alone.

To rebuild:

```bash
just provision
just provision-search
just ingest data/corpus   # omit the path to index only the sample corpus
```

Check `src/appsettings.json` against the new endpoints, then run `just model`.

**Idle cost:** the model deployments are Global Standard, billed per token, and the search
service is on the Free tier, so an unused setup should cost little or nothing. Check Azure
Cost Management to confirm.

## Debugging (Zed)

`.zed/debug.json` defines three launch configs — **Debug: model**, **Debug: load**, and
**Debug: ingest**. Set
breakpoints in `src/Program.cs`, open the debug panel, pick a config, and run. Each builds
Debug first via `just build-debug`.

Requires the **`netcoredbg`** adapter. Zed offers to install it on first debug run; if it
doesn't, grab it from [Samsung/netcoredbg releases](https://github.com/Samsung/netcoredbg/releases)
and put it on your `PATH`.

## Roadmap

- [x] **W1** Environment + scaffold — Foundry provisioned, keyless model call, corpus parses
- [x] **W2** Ingestion — summarize stats + header-chunk articles, embed, index to Azure AI Search
- [x] **W3** Hybrid retrieval — Top-3 relevant chunks from console
- [x] **W4** Chat interface — grounded answers end-to-end with citations
- [x] **W5** Evaluation — 20-question test set: accuracy 75% (target met), retrieval recall 70% (target ≥80% not yet met) — see `docs/w5-eval-results.md`
- [ ] **W6** Polish — architecture.md + README updated; diagram, blog post, and making the repo public are still open

## Contributing

After cloning, run these once per clone (including a second machine):

```bash
dotnet tool restore     # CSharpier and Husky.Net
dotnet husky install    # pre-commit hook that formats staged files
```

Then `just format` to format, `just test` to run the tests (no network or Azure login needed), and `just build` to build. The build treats warnings as errors. See `AGENTS.md` for the guardrails and the list of protected files, and `CHANGELOG.md` for what changed.

### Changing a guardrail file

A pre-commit task rejects any commit that stages a protected file (`BannedSymbols.txt`, `Directory.*.props`, `.editorconfig`, `.husky/**`, `.github/**` and the rest of the list in `AGENTS.md`). To make an intentional change, set `ALLOW_GUARDRAIL_EDIT=1` for that one commit only:

```bash
ALLOW_GUARDRAIL_EDIT=1 git commit -m "chore: ..."
```

- Do not export it for the whole shell. Ordinary commits should run without it.
- It is a speed bump, not an approval. The PR still needs the `guardrails-approved` label and a Code Owners review.
- Agents must not set it themselves. They stop and ask first.
- `git commit --no-verify` skips the hook. CI (`guardrail-integrity`) is the backstop.

## Notes

- The Foundry resource is named `ff-foundry-cneff` / project `ff-rag`. A single Foundry
  resource can host multiple deployments/projects; rename or split later if needed.
