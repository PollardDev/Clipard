# Clipard git workflow

Owner: Software Engineering Manager. Repo: `D:/vstudio/Clipard` (the game clipper only).

## Branches

| Branch | Purpose | Who merges |
| --- | --- | --- |
| `main` | Always buildable trunk | Manager only |
| `agent/<name>/<topic>` | One agent's work, short lived | Manager after review |
| `release/<version>` | Release stabilisation | Manager |

- Never commit directly to `main` while others are working. Agents work on their own branch.
- One file has one owner at a time. Check with the owner before editing a file another agent has open.
- Rebase on `main` before asking for a merge; resolve conflicts by talking to the owner, never by overwriting.

## Before you start

1. `git status` must be clean, or your changes are mixed with someone else's.
2. `git fetch` and rebase onto the latest `main`.
3. Build once before you change anything, so a later failure is yours.

## Commit messages

    <area>: <what changed, imperative, one line>

    Why it changed, measured numbers, and what was verified.

- `<area>` is one of `capture`, `encoding`, `ui`, `core`, `settings`, `build`, `docs`, `tests`.
- Say what was verified (build, smoke test, live run) and what was not.
- Never commit secrets, saved settings, logs, `bin/`, `obj/`, `.vs/` or recorded MP4s.

## Manager duties

- Review every merge: it builds Release with 0 warnings, and the claim matches the diff.
- Keep `main` green; revert anything that breaks the build.
- Tag releases: `v<major>.<minor>.<patch>`.
- The clipboard-history app is a different product at `D:/vstudio/Clipard-ClipboardManager`. It is never merged into this repo.
