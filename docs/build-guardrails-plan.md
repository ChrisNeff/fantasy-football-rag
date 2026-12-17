# Build guardrails plan (steps 1 and 2)

**Status:** planned, not started. Written 2026-12-17.
**Branch:** `chore/build-guardrails`, cut from `main` at `c6e0a2b`.
**Decision recorded:** Option A for Semantic Kernel (remove it, do not bump it).

## Why

petclinic-dotnet gained a set of build guardrails on 2026-12-16: warnings as errors, a banned-API
list, `.editorconfig` style and naming rules, central package versions, CSharpier plus a Husky
pre-commit hook, `.gitattributes`, and a CI workflow. This plan brings the first two steps of
that set to this repo. The later steps (central package versions, CSharpier and Husky, tests,
CI, agent docs) are listed at the end and are not planned in detail yet.

Measured against a scratch copy of this repo with petclinic's guardrails applied:

- Restore fails on 3 errors, all from `Microsoft.SemanticKernel` 1.30.0 (NU1904 critical
  vulnerability, 2x NU1608 version conflict).
- After that, 6 calls to banned clock APIs fail the compiler (RS0030). Three predate the tracing
  work (`ChatCommand` session log timestamps); three came with it (`TraceWriter`, the trace
  timestamp, `StubCredential`).
- No style or naming errors. Naming and file-scoped namespaces already conform.

Working rules for the branch: conventional-commit messages, show each diff and message before
committing, no push of anything beyond this branch without approval, no AI trailers.

## Step 1: Remove Semantic Kernel

Semantic Kernel is used in one place: `ChatHistory` and `AuthorRole` in
`src/Commands/Interactive/ChatCommand.cs`. Removing the package clears all three restore errors,
and `dotnet list package --vulnerable --include-transitive` then reports nothing.

Option B (bump to a patched version, fixed in `Microsoft.SemanticKernel.Core` 1.71.0, latest
1.83.0) was rejected: a large version jump may force a newer `OpenAI` / `Azure.AI.OpenAI`, which
the stub transport in `src/Foundry/` depends on, and it keeps a package that does one job.

### Changes

1. `src/FantasyFootballRag.csproj`: delete the `Microsoft.SemanticKernel` line. Keep CRLF endings.
2. `ChatCommand.cs`:
   - Delete `using Microsoft.SemanticKernel.ChatCompletion;`.
   - Replace `ChatHistory history` with `List<OpenAI.Chat.ChatMessage> history`, holding only user
     and assistant turns.
   - Build each turn's messages as `[SystemChatMessage, ..history, UserChatMessage(userMessage)]`.
   - After a successful reply, append a `UserChatMessage` and an `AssistantChatMessage`.
   - Remove the `AuthorRole` branching loop.
   - `history.Count / 2` still equals completed turns, so `historyTurns` in traces keeps its
     meaning.
3. Docs: README line 16 ("Orchestration: Semantic Kernel"), `docs/architecture.md` lines 88 and 92,
   `docs/goals.md` line 33. Reword to "direct OpenAI SDK, Agent Framework in Phase 3". Leave
   historical roadmap rows alone.

### Commits

- `refactor(chat): replace Semantic Kernel ChatHistory with a plain message list`
- `docs: drop Semantic Kernel from the stack description`

### Done when

- `dotnet build` shows 0 warnings and 0 errors.
- `dotnet list package --vulnerable --include-transitive` is empty.
- A stub-mode chat run of 4 questions (one containing `simulate-429`) gives the same answers and
  trace shapes as before, with `historyTurns` at 0, 1, 1 and 2. A failed turn adds nothing to the
  history, as it does today.

## Step 2: Add the guardrails

Order matters: every commit must build, so the clock fix lands before the rules that would reject
the old code.

### 2a. Inject a clock

- `ChatCommand` takes an optional `TimeProvider? timeProvider = null` third constructor argument
  and falls back to `TimeProvider.System`, so `Program.cs` does not change.
- Read the session start once with `GetLocalNow()` and pass it to `TraceWriter(directory,
  startedAt)`. The writer then has no clock of its own, and the session log and the trace file
  share one timestamp (today they are read separately).
- Local-time formatting is unchanged: `GetLocalNow()` returns a local-offset `DateTimeOffset`.
- `StubCredential` token expiry becomes a fixed far-future constant. No clock, no factory
  signature change.
- Latency timers stay on `Stopwatch` (not banned). Moving them to the provider is optional and can
  wait for the test step.

Commit: `refactor(time): inject TimeProvider instead of reading the system clock`

### 2b. Line endings

- Add `.gitattributes`, copied from petclinic-dotnet (LF by default, `.sln` as CRLF, binaries
  marked).
- Renormalize in its own commit. Only `src/FantasyFootballRag.csproj` changes, from CRLF to LF.

Commits: `chore: add .gitattributes` then
`chore: renormalize line endings to match .gitattributes`

### 2c. Guardrails

- `Directory.Build.props`: `TreatWarningsAsErrors`, `EnforceCodeStyleInBuild`,
  `AnalysisLevel=latest`, plus a `Microsoft.CodeAnalysis.BannedApiAnalyzers` reference. Package
  versions are not central yet, so the reference carries `Version="5.6.0"` inline until step 3.
- `BannedSymbols.txt`: the five clock rules from petclinic (`DateTime.Now`, `UtcNow`, `Today`,
  `DateTimeOffset.Now`, `UtcNow`).
- `.editorconfig`: petclinic's version without the EF Core Migrations section. Keep its IDE0055
  opt-out, which exists for CSharpier in a later step.

Commit: `build: enforce guardrails (warnings as errors, banned clock APIs, style rules)`

### Done when (step 2)

- Clean build, 0 warnings and 0 errors.
- Negative test: temporarily add a `DateTime.Now`, confirm the build fails with RS0030, then
  revert. This proves the rule is live.
- Stub-mode smoke run again; the session log and trace filenames carry the same timestamp.

## Risks

- The shared session start time is a small behavior change; it lets a log and a trace be paired by
  name.
- `AnalysisLevel=latest` can surface new warnings on a future SDK bump. petclinic accepts this.
- The Windows machine needs the .NET 10 SDK, and its first pull shows the csproj line-ending flip.
- Guardrail files are not protected from agent edits until the deny list lands in step 6.

## Later steps (not yet planned in detail)

3. Central package versions (`Directory.Packages.props`, transitive pinning).
4. CSharpier (21 of 22 files currently fail its check, so one formatting commit) and the Husky
   pre-commit hook.
5. Unit tests for `TraceWriter` and `StubFoundryHandler`, plus a `ChatCommand` stub-mode test
   that asserts on the JSONL trace.
6. CI (build, format check, test; no live Azure calls), `AGENTS.md` guardrails section,
   `CHANGELOG.md`, a `.claude/settings.json` deny list for the guardrail files, and a refresh of
   the stale `CLAUDE.md` ("retrieval and chat are not yet built").

Reference: petclinic-dotnet `origin/main`, commits `7ae2330` through `98be3b6` (2026-12-16).
