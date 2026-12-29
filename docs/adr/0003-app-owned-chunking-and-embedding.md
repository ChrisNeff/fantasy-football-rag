# 0003. The app owns chunking and embedding

- **Status:** Accepted
- **Date:** 2026-07-06; season-total chunks added 2026-08-14

## Context

Azure AI Search can chunk and embed for you when an indexer pulls from a data source
(integrated vectorization). The corpus has two shapes, weekly stat rows and prose articles,
that need different rules, and the pipeline was still being worked out.

## Decision

Chunk and embed in the app and push documents to the index:

- One chunk per player-week stat row.
- One season-total chunk per player, computed at ingest.
- Articles split on `##` and `###` headers. A section over 1,500 characters is split into
  800-character windows with 15% overlap.
- Embed with `text-embedding-3-small`, the same deployment used for questions.

## Consequences

- Chunking rules are plain C# and can be changed and tested locally.
- Typed fields (`Player`, `Team`, `Week`) come straight from CSV columns. Article chunks have
  none; see "Typed Entities" in [architecture](../architecture.md).
- Using one embedding deployment for corpus and questions is kept by discipline, not enforced
  by the service.
- Document ids come from the file name and a row, section or player label, so re-running
  `ingest` on the same corpus overwrites instead of duplicating. It does not delete documents
  whose source rows were removed.

## Options not taken

- **Integrated vectorization** (embedding skill on an indexer). A possible later simplification.
