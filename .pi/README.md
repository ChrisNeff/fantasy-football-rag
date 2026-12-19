# .pi - Pi configuration

Project-local Pi config. Pi loads `extensions/` after you grant project trust.

## guardrail-guard.ts

Confirms agent changes to the guardrail files listed in `AGENTS.md` (Protected files). With no UI to confirm, it blocks.

| Tool call | Result |
|-----------|--------|
| `write` / `edit` on a protected path | Asks for confirmation |
| `bash` naming a protected path and a write-looking token (`>`, `tee`, `sed -i`, `mv`, `cp`, `rm`) | Asks for confirmation |
| Read-only commands such as `cat` or `git diff` | Allowed |

Limits: the bash check is a text match. It has false positives and misses writes made through variables or scripts. This is a Tier 2 guard. The real controls are the Husky pre-commit task, the CI `guardrail-integrity` job and CODEOWNERS.

Keep the protected list in sync with `AGENTS.md`, `.husky/task-runner.json`, `.github/CODEOWNERS` and `.github/workflows/ci.yml`.
