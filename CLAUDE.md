# CLAUDE.md

@./AGENTS.md

## Claude Code notes

Project context, commands, guardrails and the protected-file list are in `AGENTS.md` (imported above).

More context, kept out of the main file to save space. Read whichever is relevant:
- `docs/architecture.md`: decisions and rationale, code structure, config, auth, data-folder split
- `docs/goals.md`: why this project exists, success criteria, milestones
- `docs/use-cases.md`: what the system needs to do
- `README.md`: stack overview, setup, Zed debug configs

## Agent skills

### Issue tracker

Issues live in GitHub Issues (github.com/ChrisNeff/fantasy-football-rag), via the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Domain docs

Single-context: `CONTEXT.md` + `docs/adr/` at the repo root (created lazily as decisions get made). See `docs/agents/domain.md`.
