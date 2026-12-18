# CLAUDE.md — AnimeStudio (HellSeagull fork)

A fork of [Escartem/AnimeStudio](https://github.com/Escartem/AnimeStudio), cut down to a **command-line picture
extractor** for Honkai Impact 3rd (`--game BH3`) and Honkai: Star Rail (`--game SR`): Texture2D / Sprite → PNG,
plus AssetMap generation. What was removed and why, the CLI commands and the release steps are in `FORK.md`.

Honkai Creator (a separate Python project) consumes the release through its `animestudio/` package: it pins a
release tag + sha256, downloads and verifies the zip on first use and calls the CLI. This repo evolves on its own;
Honkai Creator only bumps its pinned version.

## Rules (must follow)

1. **Stay easy to merge with upstream.** Game updates break decryption and the community fixes it upstream, so
   merges must stay cheap. Remove whole projects rather than editing shared core files. Never strip other games'
   crypto or game definitions from `AnimeStudio/` (GameManager.cs, Crypto/*). Keep each core edit small and
   isolated, and explain it in the commit message.
2. **Upstream changes are reviewed, never merged blindly.** `tools/upstream_check.ps1` lists new upstream commits
   and diffs the watched files (list in `FORK.md`). Merge with `git fetch upstream && git merge upstream/master`.
3. **No .NET SDK on this machine.** The GitHub Actions workflow (`.github/workflows/build.yml`) is the build: every
   push uploads a self-contained win-x64 zip as an artifact, a `v*` tag makes a GitHub Release with a `.sha256`.
   Verify references by reading the .csproj / .slnx files before changing them.
4. **Keep LICENSE and the README credits.** MIT: Perfare, Razmoth and Escartem must stay credited.
5. **Scope:** pictures only. The Python scripts that name and sort them moved to Honkai Creator
   (`animestudio/tools/`); its `animestudio/filters/` holds copies of `filters/`. Music (Wwise `.pck`/`.wem`) is out of scope and would live in Honkai Creator,
   not here.
6. **No game files or extracted assets in git**, and no personal paths, links or emails in code or docs.
7. Push, tag and release only when the user asks.

## Git

Public repo https://github.com/HellSeagull/AnimeStudio, branch `master`, remote `upstream` = Escartem's repo.
Commit as `HellSeagull <HellSeagull@users.noreply.github.com>` (repo config).

## Model & effort (applies the global `~/.claude/CLAUDE.md`)

| Task here | Model | Effort |
|---|---|---|
| Run `tools/upstream_check.ps1`, read CI logs, find where something is | `haiku` | `low` |
| FORK.md / README updates, workflow tweaks, a small CLI option | `sonnet` | `medium` |
| Merging upstream with conflicts, CLI changes across files, CI build failures | `opus` | `medium` |
| Decryption / bundle format changes after a game update | `opus` | `high` |
