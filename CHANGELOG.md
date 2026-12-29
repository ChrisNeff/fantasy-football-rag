# Changelog

All notable changes to this project are recorded here. Newest first.

## Unreleased

### Added

- The 2024 season corpus in `data/corpus/`, so the index can be rebuilt from a clone.

## 0.10.0 - 2026-12-26

### Added

- Stub mode for Foundry chat and embedding calls (`Foundry__Mode=Stub`).
- Per-question JSONL traces with retrieved chunks, prompt hash and timings.
- Test project (`tests/FantasyFootballRag.Tests`) covering `TraceWriter`, the stub handler, the stub pipeline through the real SDK client, and `ChatCommand` in stub mode.
- CI on push and pull request: CSharpier check, Release build, `dotnet format` style and analyzer checks, tests.
- CSharpier and Husky.Net pre-commit hook that formats staged files. Run `dotnet tool restore` and `dotnet husky install` after cloning.
- `just test`, `just format` and `just format-check` recipes.

### Changed

- The chat loop runs on Microsoft Agent Framework instead of Semantic Kernel. `Azure.AI.OpenAI` moves to 2.9.0-beta.1. The previous version is on the `archive/semantic-kernel` branch.
- Build guardrails: warnings are errors, `.editorconfig` style rules run in the build, and direct clock reads are banned in favor of an injected `TimeProvider`.
- Package versions are managed centrally in `Directory.Packages.props`, with transitive pinning.
- Semantic Kernel bumped to 1.71.0 to fix GHSA-2ww3-72rp-wpp4. `Azure.AI.OpenAI` is pinned to a prerelease (2.7.0-beta.2) because no stable release works with the patched Semantic Kernel.
- Retrieval sits behind an `IRetriever` interface so `ChatCommand` can be tested without Azure AI Search.
- `dotnet test` runs on Microsoft.Testing.Platform (`global.json`).
- The codebase is formatted with CSharpier.
