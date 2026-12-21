# Build guardrails plan (steps 3 to 6)

**Status:** complete 2026-12-20, merged to `main` via PRs #1 to #3. Drafted 2026-12-18, decisions made the same day (see the end). Follows `docs/build-guardrails-plan.md` (steps 1 and 2, done on `chore/build-guardrails`). Deviations: Copilot setup deferred, `.git-blame-ignore-revs` dropped (rebase merges rewrite hashes), `global.json` added for Microsoft.Testing.Platform. Post-plan verification checks are tracked in Todoist.
**Branching:** merge steps 1 and 2 first (needs the live Foundry check), then cut `chore/build-guardrails-2` from `main`. Stacking on the current branch is fine if the live check is delayed; nothing here depends on Foundry.
**Reference:** petclinic-dotnet `origin/main`, commits `920d2ad` (central versions), `90af209` (CI), `0f58d41` and `cb78a4a` (CSharpier), `98be3b6` (Husky), plus its `.claude/settings.json` and `AGENTS.md` guardrails section.
**Working rules (same as steps 1 and 2):** conventional-commit messages, show each diff and message before committing, no AI trailers, one commit per concern, every commit builds.

## What is different here from petclinic

- Single project plus a stub-only test project. There is no EF Core, no Migrations folder, and no web layer.
- Azure AI Search is not stubbed, and `ChatCommand` builds its own `HybridRetriever`. A `ChatCommand` test cannot run in CI until a retrieval seam exists (step 5).
- The repo is public, so branch rulesets and required checks are available on the free plan. `main` has no protection today and there is no `.github/` folder.
- `Azure.AI.OpenAI` is pinned to a prerelease (2.7.0-beta.2) because no stable release satisfies patched Semantic Kernel. Every step that touches package versions must carry that pin.
- The repo has `CLAUDE.md` but no `AGENTS.md`. Pi and (on at least some surfaces) Copilot read `AGENTS.md`, so step 6 adds one.

## Step 3: Central package versions

Why first: CSharpier, Husky and the test project (steps 4 and 5) all add packages or tools. Central versions give them one place to land, and transitive pinning is the control for vulnerable transitive packages like the Semantic Kernel one that started this.

### Changes

1. Add `Directory.Packages.props` at the repo root with `ManagePackageVersionsCentrally` and `CentralPackageTransitivePinningEnabled` set to `true`, modeled on petclinic's.
2. One `PackageVersion` entry per current reference, with the exact versions now in `src/FantasyFootballRag.csproj`: `Azure.AI.OpenAI` 2.7.0-beta.2, `Microsoft.SemanticKernel` 1.71.0, `Azure.Identity` 1.21.0, `Azure.Search.Documents` 12.0.0, `Spectre.Console` 0.57.1, the four `Microsoft.Extensions.*` packages at 10.0.9, and `Microsoft.CodeAnalysis.BannedApiAnalyzers` 5.6.0.
3. Remove `Version=` from every `PackageReference` in the csproj and from `Directory.Build.props`.
4. Add a comment on the `Azure.AI.OpenAI` entry saying why it is a prerelease and when to revisit it.

### Commit

- `build: manage package versions centrally (Directory.Packages.props)`

### Done when

- `dotnet build --no-incremental` shows 0 warnings and 0 errors.
- `dotnet list package --vulnerable --include-transitive` is empty.
- `dotnet list package --include-transitive` shows the same resolved versions as before (diff the two outputs). Transitive pinning must not change what resolves.
- Stub run: `historyTurns` 0, 1, 1, 2.

### Risks

- With transitive pinning on, a pin can force a version below what a package needs and produce NU1109. Fix by raising the pin, never by removing pinning.
- Do not add floating versions (`*`).

## Step 4: CSharpier and the Husky pre-commit hook

### Changes

1. `.config/dotnet-tools.json` with `csharpier` 1.4.3 and `husky` 0.9.1 (pinned, `rollForward: false`), same as petclinic.
2. `.csharpierrc.yaml`: `printWidth: 100`, `useTabs: false`, `endOfLine: lf`, `xmlWhitespaceSensitivity: strict`. This matches `.editorconfig` (`end_of_line = lf`) and the `IDE0055` opt-out already in place.
3. `.csharpierignore`: no entries needed yet. Add the file with a comment so later generated code has a place to go.
4. Run `dotnet csharpier format .` once. 21 of 22 files currently fail the check, so this is one large formatting commit, kept separate from the tooling commit.
5. `dotnet husky install`, then `.husky/pre-commit` and `.husky/task-runner.json` formatting staged `*.cs`, `*.csproj`, `*.props` and similar files, as in petclinic.
6. Add `just format` and `just format-check` recipes.

### Commits (in order)

- `build: add CSharpier for code layout (local tool, .csharpierrc.yaml)`
- `style: format the codebase with CSharpier`
- `build: add Husky.Net pre-commit hook to format staged files with CSharpier`

### Done when

- `dotnet tool restore` then `dotnet csharpier check .` passes.
- The build is still 0 warnings and 0 errors after the format commit (formatting must not trip style rules).
- A staged badly-formatted `.cs` file is reformatted by the hook on commit (test with a throwaway edit, then revert).
- The stub run behaves as before.

### Risks

- The first formatting commit touches nearly every file and makes `git blame` noisy. Accepted as is: no `.git-blame-ignore-revs`, because rebase merges rewrite commit hashes and would leave the list stale.
- `dotnet husky install` sets `core.hooksPath` per clone. Each new clone, including the Windows machine, needs `dotnet tool restore` and `dotnet husky install` once. Document it in `AGENTS.md` (step 6) and the README.
- CSharpier may rewrite the BOM on `.csproj` files. If so, accept its output and keep the BOM-less form.

## Step 5: Tests

### Scope

A new project `tests/FantasyFootballRag.Tests` (xunit, Shouldly, NSubstitute, `Microsoft.NET.Test.Sdk`, `coverlet.collector`, plus `Microsoft.Extensions.TimeProvider.Testing` for `FakeTimeProvider`), added to the solution, with versions in `Directory.Packages.props`. It references the main project.

1. `TraceWriter`: writes one JSONL line per record, flushes on write, session id comes from the `startedAt` argument, apostrophes stay unescaped, `Hash` is stable, `ToTraceChunks` numbers ranks from 1.
2. `StubFoundryHandler`: first matching rule wins, case-insensitive match, `status` rules return the code (429 and 500), no match returns `defaultAnswer`, embeddings are deterministic.
3. Stub pipeline through the real SDK client: a chat call through `FoundryClientFactory` in stub mode returns the stub answer, and a 429 rule surfaces as a `ClientResultException` with no retries.
4. `ChatCommand` in stub mode, asserting on the JSONL trace: `historyTurns` 0, 1, 1, 2 for the four-question script, the 429 turn has an error and still counts, and the session log and trace share one timestamp from a `FakeTimeProvider`.

### Decision (made 2026-12-18): Option A, extract `IRetriever`

`ChatCommand` builds a concrete `HybridRetriever` against Azure AI Search, and stub mode does not stub it. In CI there is no index and no `az login`, so item 4 cannot run as written. Options:

- **A (chosen):** a small seam in its own commit, `refactor(retrieval): extract IRetriever`. `ChatCommand` takes an optional `IRetriever? retriever = null` and builds `HybridRetriever` only when none is passed. Same pattern as the `TimeProvider` change in 2a. Tests pass a fake that returns canned chunks.
- **B (not chosen):** skip item 4, test items 1 to 3 only, and leave the `historyTurns` check as the manual stub run. Cheaper, but the main loop stays untested.

### Commits

- `build: add test project with xunit, Shouldly and NSubstitute`
- `test: cover TraceWriter and StubFoundryHandler`
- `refactor(retrieval): extract IRetriever so ChatCommand can be tested`, then `test: cover ChatCommand in stub mode via the JSONL trace`

### Done when

- `dotnet test` passes with no network, no Azure login, and no env vars set.
- The tests fail when expected: break `historyTurns` or a stub rule temporarily and confirm a red run.
- Build is still 0 warnings (test code is held to the same rules, including the banned clock list).

### Risks

- `ChatCommand` reads `Console.ReadLine` and uses Spectre.Console. Tests need `Console.SetIn` and must not run in parallel with other console-touching tests (one xunit collection).
- `ChatCommand` writes logs under `AppContext.BaseDirectory` and traces under a configurable directory. Point `Tracing:Directory` at a temp folder per test and delete it after.
- Latency timers use `Stopwatch`. Leave them; assert that timings are non-negative, not exact.

## Step 6: CI, docs, and guarding the guardrails

Order inside the step: 6a CI, 6b docs, 6c protection layers, 6d repo settings. Each is its own commit group.

### 6a. CI

`.github/workflows/ci.yml`, modeled on petclinic's: on push to `main` and on pull requests, `contents: read` only, concurrency group per ref, 15 minute timeout. Steps: checkout, setup-dotnet 10.0.x, `dotnet tool restore`, `dotnet csharpier check .`, restore, `dotnet build --no-restore -c Release`, `dotnet format style --verify-no-changes`, `dotnet format analyzers --verify-no-changes`, `dotnet test --no-build -c Release`. No Azure credentials, no live calls, no secrets. Pin third-party actions by version tag as petclinic does, and check each tag exists before committing.

Commit: `ci: build, format-check and test on push and pull request`

### 6b. Agent docs and changelog

- `AGENTS.md` (new): the shared instructions file for every tool. A Guardrails section like petclinic's: the build is the linter, CSharpier owns layout, never silence a failure with `#pragma warning disable`, `[SuppressMessage]` or `!`, take time from an injected `TimeProvider`, add a `CHANGELOG.md` line for user-visible changes, name any new package in the summary, run `dotnet tool restore` and `dotnet husky install` after cloning. A list of protected files and the rule that an agent must stop and ask rather than edit them.
- `CLAUDE.md`: shrink to `@./AGENTS.md` plus Claude-specific notes only, and fix the stale line "Retrieval and chat are not yet built" and "There is no test suite yet". This matches how the Notebooks lake wires the two.
- `CHANGELOG.md`: start with an `Unreleased` section covering steps 1 to 5.
- `README.md`: add a short Contributing note (tool restore, husky install, `just format`, `just test`).

Commits: `docs: add AGENTS.md with build guardrails`, `docs: refresh CLAUDE.md and README`, `docs: add CHANGELOG.md`

### 6c. Guarding the guardrail files

**Threat model.** The risk is an over-eager agent turning the build green by editing the rules instead of the code: loosening `BannedSymbols.txt`, adding suppressions to `.editorconfig`, changing `Directory.Build.props`, deleting a CI step. It is not a malicious attacker, so the goal is to make such a change impossible to do quietly.

**Protected paths:** `BannedSymbols.txt`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.csharpierrc.yaml`, `.csharpierignore`, `.gitattributes`, `.config/dotnet-tools.json`, `.husky/**`, `.github/**`, `.claude/settings.json`, `.pi/extensions/**`, `CODEOWNERS`.

**The key point:** no per-tool rule is airtight. Each tool can be bypassed through the shell, and the tools differ in what they can block. So the plan has two tiers. Tier 1 is enforced by git and GitHub and does not care which tool made the change. Tier 2 is per-tool and stops the edit earlier and with a clearer message, but is best effort.

#### Tier 1: tool-agnostic (the real control)

1. **Husky pre-commit guard.** A second task in `.husky/task-runner.json` runs a small script that fails the commit if any staged path matches the protected list, unless `ALLOW_GUARDRAIL_EDIT=1` is set in that shell. Covers Claude, Copilot CLI and Pi alike, because they all commit through git. Bypass: `--no-verify`, which is why CI backs it up.
2. **CI guard job.** A `guardrail-integrity` job in `ci.yml` diffs the PR against `main`. If any protected path changed, it fails unless the PR carries the label `guardrails-approved`. Approval needs both this label and the CODEOWNERS review in item 3 (decided 2026-12-18). Make the job a required check. This also catches anything pushed with `--no-verify`.
3. **CODEOWNERS.** `.github/CODEOWNERS` assigns every protected path to `@ChrisNeff`. With "Require review from Code Owners" on, an agent-authored PR (including Copilot coding agent PRs) cannot merge without your review.
4. **Ruleset on `main`.** Require a pull request, require the `build-test` and `guardrail-integrity` checks, block force pushes and deletion. Apply it through the GitHub UI or `gh api` as the last step of 6d, with your approval, since it changes a public repo's settings.

Honest limit: anything running with your GitHub credentials can do what you can, including adding the label. The controls make a guardrail change visible and force a human step. They do not stop you.

#### Tier 2: per tool

**Claude Code**
- `.claude/settings.json` `permissions.deny` for `Edit(...)` and `Write(...)` on each protected path. Petclinic only denies `Edit` on three files, so extend both the tool list and the path list.
- Also deny `Bash(git commit --no-verify*)` and `Bash(git commit -n*)`, and `Bash(git push --force*)`.
- An `Edit` deny does not stop the Bash tool, so `sed -i` or a redirect can still change a protected file. Decision (2026-12-18): accept this gap. No sandbox and no `PreToolUse` hook. Tier 1 is the backstop: any such edit is caught at commit by the Husky guard and at PR time by CI and CODEOWNERS. Record the gap in `AGENTS.md` so it is known, not assumed.
- Claude Code can also run inside Pi through the `claude-code-pi` bridge. There Claude's own tools are disabled and Pi executes them, so the Pi extension below is what applies, not `.claude/settings.json`.

**GitHub Copilot**
- Copilot CLI: GitHub's docs say `--deny-tool` rules take precedence over allow rules and accept path-scoped patterns such as `write(path)`, and that `--deny-tool=write` blocks all writes. Check whether multiple paths or globs are supported and whether this can live in project config rather than a command-line flag. If it can only be a flag, put a `just copilot` recipe in the justfile that sets the flags, and note in `AGENTS.md` to use it.
- Copilot in VS Code: the setting `chat.tools.edits.autoApprove` (glob patterns for files that need confirmation) was not confirmed when this was drafted. Verify it exists, then add the protected paths to `.vscode/settings.json` if it does.
- Copilot coding agent (the cloud one): it works on a branch and opens a PR, so Tier 1 is the whole defense: CODEOWNERS, the required checks, and the CI guard job. There is no deny list for it.
- Copilot is documented to read `AGENTS.md` and `.github/copilot-instructions.md` in some surfaces; confirm which surfaces you use and put the "stop and ask" rule in whichever file they read. Instructions are a request, not a control.

**Pi**
- A project-local extension `.pi/extensions/guardrail-guard.ts`, modeled on the existing `obsidian-config-guard.ts` in notebooks-core: on `write` and `edit` tool calls, match the protected list on whole path segments and either block (no UI) or confirm (UI). Add the `.pi/settings.json` and a short `.pi/README.md` so the extension travels with a clone.
- Same limit as the Obsidian guard: only the write and edit tools are seen, so a `bash` redirect or `sed -i` slips past. Extend the guard to scan `bash` commands for protected paths, accepting some false positives, and test it.
- Pi also reads `AGENTS.md`.

Commits: `build: block commits that touch guardrail files (Husky task)`, `ci: fail pull requests that change guardrail files without approval`, `chore: add CODEOWNERS for guardrail files`, `chore: deny agent edits to guardrail files (Claude settings)`, `chore: add Pi guardrail-guard extension`, and `chore: add Copilot guardrail settings` if the checks above show something to add.

### 6d. Repo settings (needs your approval, outward-facing)

Create the ruleset on `main` as described in Tier 1, and add the `guardrails-approved` label. These change the public repo's settings and cannot be reviewed as a diff, so list the exact `gh api` calls and wait for a go before running them.

### Done when (step 6)

- CI is green on a pull request and red when a deliberate formatting error, a test failure, or a protected-file change without the label is introduced (try each, then revert).
- A staged edit to `BannedSymbols.txt` is rejected by the pre-commit hook, and passes with `ALLOW_GUARDRAIL_EDIT=1`.
- Per tool, attempt to edit a protected file and record what happened: Claude `Edit` (expected blocked), Claude via Bash `sed -i` (expected not blocked, caught later at commit), Pi `edit` (blocked or confirm), Pi via `bash` (blocked or not), Copilot CLI with the deny flags (blocked or not). Record the result in `AGENTS.md` or the plan, so the known gaps are written down rather than assumed.
- `main` rejects a direct push and a force push.

### Risks

- Over-blocking: the guard files also need legitimate edits (for example bumping a package version in `Directory.Packages.props`). The override env var and the label are the escape hatches; keep them documented so no one routes around the guard instead.
- The guard task and the extension are themselves protected paths, so adding them is the last change that does not need the override.
- Husky and the hooks path are per clone, so a fresh clone is unprotected locally until `dotnet husky install` runs. CI is the backstop.
- Tool settings change quickly. Re-verify the Claude and Copilot deny syntax against current docs when implementing, since this plan could not confirm all of it.
- With no Claude sandbox or hook, a Claude Bash edit to a protected file is stopped only at commit time. That is accepted; a working-tree edit that is never committed is harmless to `main`.

## Sequence and sizing

| Step | Rough size | Depends on |
|---|---|---|
| 3 Central versions | small, 1 commit | steps 1-2 merged or stacked |
| 4 CSharpier and Husky | medium, 3 commits, one large formatting diff | 3 |
| 5 Tests | medium to large, 2 to 4 commits, one decision (IRetriever) | 3, 4 |
| 6a-6b CI and docs | medium, 4 commits | 3, 4, 5 |
| 6c-6d Guarding and repo settings | medium, 6 or so commits, one outward-facing change | 6a, 6b |

## Decisions (made 2026-12-18)

1. Step 5: extract `IRetriever` and test `ChatCommand` (Option A).
2. Step 6c: no Claude sandbox and no `PreToolUse` hook. Rely on deny rules plus Tier 1.
3. Step 6c: approval needs both the `guardrails-approved` label and a CODEOWNERS review.

Still open: step 6d timing. Apply the ruleset after CI has been green once, so the required checks exist.
