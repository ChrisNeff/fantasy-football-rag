# Build guardrails plan (steps 1 and 2)

**Status:** steps 1 and 2 done on the branch (2026-12-18), not pushed or merged. Written 2026-12-17.
Open before merge: the live Foundry check from step 1 (`just model` and a `just chat` question), to
be run once the deployments exist again. Steps 3 to 6 are not started.
**Branch:** `chore/build-guardrails`, cut from `main` at `c6e0a2b`.
**Decision recorded:** Option B for Semantic Kernel (bump it to a patched version, keep it). Changed
from Option A (remove it) on 2026-12-17; the Option A findings are kept below for reference.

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

## Step 1: Bump Semantic Kernel to a patched version

Semantic Kernel (SK) 1.30.0 causes all three restore errors (NU1904 critical vulnerability,
GHSA-2ww3-72rp-wpp4, fixed in `Microsoft.SemanticKernel.Core` 1.71.0; 2x NU1608 version conflict).
SK stays in the project: it is used only for `ChatHistory` in `ChatCommand.cs` today, but it is
the intended base for later phases.

### Tested in a scratch copy (2026-12-17)

Bumping SK alone fails restore with NU1605: both patched SK versions need a newer
`Azure.AI.OpenAI` than the 2.1.0 pinned here, and **there is no stable release past 2.1.0**, so
the bump pulls in a prerelease. Pinning `Azure.AI.OpenAI` explicitly fixes it:

| SK | `Azure.AI.OpenAI` | `OpenAI` (transitive) | Build | Vulnerable packages | Stub-mode chat run |
|---|---|---|---|---|---|
| **1.71.0** (first patched) | 2.7.0-beta.2 | 2.7.0 | 0 warnings, 0 errors | none | passes |
| 1.83.0 (latest) | 2.9.0-beta.1 | 2.10.0 | 0 warnings, 0 errors | none | passes |

Both pass the 4-question stub run (answers, a simulated 429 recorded as an error, session
continues). The stub transport in `src/Foundry/` needed no change. One cosmetic difference: the
newer SDK formats the error text as `HTTP 429 (: stub_error)`.

**Chosen: SK 1.71.0 with `Azure.AI.OpenAI` 2.7.0-beta.2.** It is the smallest jump that removes the
vulnerability. Moving to 1.83.0 later is a one-line change and was shown to build.

### Changes

1. `src/FantasyFootballRag.csproj` (keep CRLF endings):
   - `Microsoft.SemanticKernel` 1.30.0 to 1.71.0
   - `Azure.AI.OpenAI` 2.1.0 to 2.7.0-beta.2
2. No source changes expected. If the build shows any, fix them in the same commit.
3. No doc changes: SK is still part of the stack.

### Commit

Done as `aa0f479`.

- `build(deps): bump Semantic Kernel to 1.71.0 to fix GHSA-2ww3-72rp-wpp4`

### Done when (all met 2026-12-18 except the live check)

- `dotnet build` shows 0 warnings and 0 errors.
- `dotnet list package --vulnerable --include-transitive` is empty.
- The 4-question stub run (one question containing `simulate-429`) behaves as before, with
  `historyTurns` at 0, 1, 1 and 2.
- **Live check once the Foundry deployments exist again:** `just model` and a `just chat` question.
  The stub test cannot prove the prerelease SDK still talks to real Foundry, and the deployments
  returned 404 on 2026-12-17. Do not merge the branch before this passes.

### Risks

- A prerelease SDK is now a direct dependency. It was chosen because no stable version satisfies
  patched SK, and it should be revisited when `Azure.AI.OpenAI` ships a stable 2.x past 2.1.0.
- `OpenAI` and `System.ClientModel` move with it (transitive). The stub's `ClientRetryPolicy` and
  transport hooks worked unchanged, but they are the first place to look if something breaks.
- `CentralPackageTransitivePinning` (step 3) will need the same `Azure.AI.OpenAI` pin carried over.

### Option A (not chosen): remove Semantic Kernel

Replace `ChatHistory` with a plain `List<OpenAI.Chat.ChatMessage>` in `ChatCommand` and drop the
package. In a scratch copy this cleared all three restore errors with no vulnerable or deprecated
packages left, and nothing else depended on SK. It would also need README and
`docs/architecture.md` wording changes. Rejected in favor of keeping SK for later phases.

## Step 2: Add the guardrails

Done 2026-12-18 in commits `e5e5ef4` (2a), `757156d` and `c366f03` (2b), `5aeeafd` (2c). The build
passes with 0 warnings and 0 errors, a temporary `DateTime.Now` failed with RS0030 and was reverted,
and the stub run showed `historyTurns` 0, 1, 1, 2 with matching log and trace timestamps.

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
- Renormalize in its own commit. `src/FantasyFootballRag.csproj` changes from CRLF to LF. The
  `.sln` also shows a whitespace-only diff: its `eol=crlf` rule stores LF in the repo and checks
  out CRLF, so it still reads as CRLF on disk.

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

### Done when (step 2) - all met 2026-12-18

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
