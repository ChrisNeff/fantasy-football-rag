# 0001. Microsoft Agent Framework for the chat call, Azure AI Search SDK for retrieval

- **Status:** Accepted
- **Date:** 2026-12-26

## Context

The chat loop was first planned around Semantic Kernel (SK). In practice SK held the
conversation in a `ChatHistory`, while the model call went straight to the OpenAI SDK's
`ChatClient`. Retrieval already used the Azure AI Search SDK directly.

Microsoft Agent Framework is Semantic Kernel's successor, and the planned Phase 3 assistant
targets it. An SK security advisory (GHSA-2ww3-72rp-wpp4) had also forced a version bump and a
prerelease pin of `Azure.AI.OpenAI`.

## Decision

- Make the chat call through an Agent Framework `AIAgent`, created with `AsAIAgent` over the
  chat deployment. The agent carries the system prompt.
- Keep the conversation history in the app, as a list of `Microsoft.Extensions.AI.ChatMessage`.
- Keep retrieval on the Azure AI Search SDK, behind `IRetriever`, outside the agent.

## Consequences

- The Phase 3 agents can build on the same `AIAgent` type.
- The app keeps full control of hybrid search, filters and what goes into the prompt.
- Retrieval behaves the same as before the move.
- `Azure.AI.OpenAI` stays on a prerelease (2.9.0-beta.1) because Agent Framework needs a newer
  OpenAI SDK than the stable package targets. Revisit when a stable release catches up.
- The 20-question eval ([w5-eval-results](../w5-eval-results.md)) has not been re-run since the move.
- The SK version is on the `archive/semantic-kernel` branch.
