# AGENTS.md

Shared instructions for every coding agent and human working in this repository (Claude Code, GitHub Copilot, Pi). `CLAUDE.md` imports this file.

## What this is

A RAG system over a season of NFL/fantasy football data (player game logs plus news and analysis articles). It answers natural-language questions with grounded, cited answers from the corpus. See the Roadmap in `README.md` for what is done and what is planned.

## Commands

Use `just` where possible; run `just` with no arguments to list recipes.

```bash
just build            # dotnet build
just test             # dotnet test (no network, no Azure login needed)
just format           # format everything with CSharpier
just format-check     # fail if any file needs formatting (what CI runs)
just model            # keyless Foundry chat call, proves auth works
just load [path]      # parse corpus (default: data/sample-corpus), print counts
just ingest [path]    # chunk + embed + index the corpus into Azure AI Search
just query "<q>"      # hybrid retrieval
just chat             # grounded RAG chat loop
```

Stub mode (`Foundry__Mode=Stub just chat`) answers Foundry calls locally. Azure AI Search is not stubbed.

## After cloning

```bash
dotnet tool restore     # CSharpier and Husky.Net, pinned in .config/dotnet-tools.json
dotnet husky install    # sets core.hooksPath for this clone
```

Both are needed once per clone, including on a second machine. Until `husky install` runs, the local pre-commit hooks do not exist; CI is the backstop.

## Guardrails

The build is the linter. Fix the code, not the rule.

- `dotnet build` must finish with 0 warnings and 0 errors. Warnings are errors, and `.editorconfig` style rules run during the build.
- CSharpier owns code layout (`.csharpierrc.yaml`). Run `just format` rather than formatting by hand.
- Never silence a failure with `#pragma warning disable`, `[SuppressMessage]`, or the null-forgiving `!`. Fix the cause.
- Never read the clock directly (`DateTime.Now`, `DateTimeOffset.UtcNow` and so on are banned in `BannedSymbols.txt`). Take time from an injected `TimeProvider`.
- Package versions live only in `Directory.Packages.props`. `PackageReference` items carry no `Version`. Do not use floating versions. `Azure.AI.OpenAI` is a prerelease on purpose (see the comment in that file).
- Add a `CHANGELOG.md` line under `Unreleased` for any user-visible change.
- Name any new package in your summary.
- Auth is keyless (`DefaultAzureCredential`). Never introduce API keys or secrets.
- Read `docs/chunking-decisions.md` before touching `src/Ingestion/`.
- `data/corpus/` (the 2024 season) and `data/sample-corpus/` are tracked. The eval depends on the season corpus, so change it on purpose. Only add data you have the right to publish.
- Commits use conventional-commit messages (`type(scope): subject`), one concern per commit, every commit builds. No AI co-author trailers.

## Protected files

These files define the guardrails. **Stop and ask the user before editing any of them.** Do not edit them to make a failing build or check pass.

- `BannedSymbols.txt`
- `Directory.Build.props`
- `Directory.Packages.props`
- `.editorconfig`
- `.csharpierrc.yaml`, `.csharpierignore`
- `.gitattributes`
- `global.json`
- `.config/dotnet-tools.json`
- `.husky/**`
- `.github/**` (including CODEOWNERS and the CI workflow)
- `.claude/settings.json`, `.pi/extensions/**`

Legitimate edits happen (for example bumping a package version). The human makes them or approves them explicitly.

## Known gaps

Instructions are a request, not a control. The layers below enforce the protected-file list. Results are from 2026-12-19.

| Layer | Result |
|-------|--------|
| Husky pre-commit guard | Tested. A commit touching a protected file is rejected; `ALLOW_GUARDRAIL_EDIT=1` lets it through. |
| `git commit --no-verify` (or `-n`) | Tested. Skips the hook and goes through. Claude's deny rules block the command text, but Pi and Copilot have no equivalent. CI is the backstop. |
| CI `guardrail-integrity` job | Tested on PR #1. Failed without the `guardrails-approved` label, passed once the label was added (the `labeled` trigger re-runs it). `build-test` passes on Ubuntu. |
| CODEOWNERS | Active through the ruleset. PR #1 shows `REVIEW_REQUIRED`. Not yet tested by a merge. |
| Claude `Edit` deny rules (`.claude/settings.json`) | Syntax checked against the docs, not yet exercised in a Claude session. `Edit` covers `Write`. Claude via Bash (`sed -i`, redirects) is not blocked; it is caught at commit. |
| Pi `guardrail-guard` extension | Matching logic tested standalone. Not yet loaded in a Pi session. The bash scan is a text match with false positives and can be evaded. |
| Copilot (CLI, VS Code, coding agent) | Not set up. For the cloud coding agent, CODEOWNERS and CI are the whole defense. |
| Branch ruleset on `main` (`main-guardrails`) | Applied 2026-12-19. Rules listed as active: no deletion, no force push, PR required with Code Owners review, `build-test` and `guardrail-integrity` required. Repository Admin can bypass in pull-request mode only. A direct push and a force push have not been attempted. |
