# Season corpus

The 2024 NFL regular season corpus behind the [20-question eval](../../docs/w5-eval-results.md):
626 player-week rows for the top 40 wide receivers and tight ends, and 6 articles (18 sections).

Rebuilt from the `ff-corpus` search index on 2026-12-29. Chunk text matches what was indexed.
Article titles and anything else above the first `##` heading were never indexed, so they are
not here. Season-total chunks are not stored; `ingest` computes them.

```bash
just ingest data/corpus
```

## Attribution

Player stats come from [nflverse](https://github.com/nflverse/nflverse-data), licensed under
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Rows were filtered to the players
above and reduced to the columns used here. The articles were written for this project.
