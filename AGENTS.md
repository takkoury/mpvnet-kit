# Repository collaboration

This repository is the single source for mpvnet-kit. Read `CONTRIBUTING.md` before changing package tooling or running maintenance tests. Runtime behavior is documented in `docs/`.

When changing module interfaces, state ownership, or process lifecycles, read [the architecture guide](docs/architecture.md) first. Update it when those boundaries change.

Write end-user documentation in natural, precise Chinese prose. Explain the action, result, and necessary conditions; preserve actual UI labels and commands. Keep internal implementation details in developer documentation, and link to the installation guide for install, update, and restore procedures.

If `AGENTS.local.md` exists, read it for this checkout's private maintenance context. It is optional, ignored by Git, and never required to build or test the project.

- Preserve unrelated edits, unknown files, user configuration, and recovery records. Use new external fixture directories for installer tests; never use a personal player directory as a test target.
- Keep `config/` and installer tools in `tools/` separate from developer tooling in `dev-tools/`. Package membership is explicit in `dev-tools/package-map.json`; generated packages and ZIPs stay outside the source tree.
- Run checks appropriate to the change and distinguish automated evidence from real-window and human acceptance. Explain changes to agreed behavior or acceptance criteria before implementing them.

The root `manifest.json` is generated package data, not source. Run installation trials from a generated package, following `CONTRIBUTING.md`.

## Branches and integration

- Before editing, check the current branch, HEAD, and uncommitted changes. Use a short-lived branch from `main` for each independently deliverable work package, including features, fixes, refactors, and documentation batches. Agent-created branches use the `codex/` prefix; reuse the branch for the same package. Use a worktree when parallel work or existing edits require isolation.
- Keep `main` buildable and passing the checks relevant to its changes. It may contain completed work awaiting release; tags and releases identify published versions.
- For approved work, automatically create local Conventional Commits at complete, validated delivery points. Merge locally into `main` once the package and its necessary checks are complete, including agreed user acceptance for important UI or behavior changes. Pending acceptance stays on the work branch; automated checks do not substitute for it.
- At milestone completion and before each push, review the outgoing commits. Keep coherent history intact. Where useful, group related implementation, fixes, tests, and documentation into commits that can be reviewed, verified, and reverted independently. There is no fixed commit count.
- Proactively organize only the approved milestone's unpublished, unshared commits. Before rewriting history, save a recoverable copy. Verify that the final Git tree and the trees at relevant acceptance checkpoints are unchanged, then update affected internal commit references.
- Local commits, merges, and history cleanup do not authorize pushes, tags, releases, or personal deployment. Rewriting published or shared history and force-pushing each require explicit user authorization beyond a regular push. Published tags and release assets remain fixed unless the user explicitly authorizes their replacement.
- Keep the workflow lightweight: short-lived work branches and `main`, with no standing `develop` branch or mandatory PR for local work. Use PRs for external contributions. Operational steps are in `CONTRIBUTING.md`; keep these rules authoritative here.
