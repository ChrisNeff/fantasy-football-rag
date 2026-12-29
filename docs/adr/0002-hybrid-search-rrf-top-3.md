# 0002. Hybrid search with rank fusion, top 3, no semantic reranker

- **Status:** Accepted
- **Date:** 2026-07-17 (retrieval built); reranking choice documented 2026-08-29

## Context

Questions name players and teams exactly, but also ask about things by meaning ("injury
situation"). The search service is on the Free tier, which has no semantic ranker.

## Decision

- Run keyword (BM25) and vector (HNSW, 10 nearest neighbors) search together and fuse the
  ranks with Reciprocal Rank Fusion (RRF).
- Send the top 3 chunks to the model.
- Do not use a semantic reranker.

## Consequences

- Stat lookups and news questions retrieved the right chunk 10 out of 10 times in the eval.
- Comparisons retrieved both players 0 out of 5 times at first: one player's chunks filled all
  three slots. Season-total chunks ([0003](0003-app-owned-chunking-and-embedding.md)) helped
  some, but not all.
- Recall ended at 14 of 20 (70%), short of the 80% target in [goals](../goals.md).

## Options not taken

- **Semantic reranker (Standard tier).** A documented upgrade path. It only reorders what the
  search returned, so it may not fix a missing player.
- **Top 5.** [chunking-decisions](../chunking-decisions.md) allows it if answers miss context.
- **Query decomposition** (one search per named player, then merge). The likely fix for
  comparisons. Not built.
