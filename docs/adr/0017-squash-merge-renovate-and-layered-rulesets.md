# 17. Squash-merge, update with Renovate, and protect main with two rulesets

Date: 2026-11-30

## Status

Accepted. Amends [ADR-0004](0004-pin-the-supply-chain-by-digest-not-nuget-lock-files.md) (Renovate in place of
Dependabot, a workflow lockfile, Source Link from the SDK) and the merge method that `CLAUDE.md` and `CONTRIBUTING.md`
described.

## Context

Until now a pull request landed with *Rebase and merge*, so that each of its Conventional Commits reached the changelog,
and Dependabot proposed the updates. Three things made that costly:

- **The rebase limit.** GitHub refuses to rebase more than 100 commits and answers `rebaseable: false`, which its web
  UI reports as a conflict that does not exist. Large work had to be stacked by hand, and every commit of every branch
  had to be a releasable Conventional Commit, checked by a job that read each one.
- **A solo maintainer behind a required approval.** The `Default` ruleset asked one code owner's approval, which the
  maintainer cannot give to their own pull requests, and its code scanning and code quality rules left Dependabot's
  pull requests waiting: CodeQL leaves them `neutral`, and Dependabot never rebases a branch that is only behind
  `main`. Every dependency update waited for a click (the routine in `docs/maintaining.md`).
- **Retitling.** Dependabot opens every NuGet update with one prefix, so `dependabot-auto-merge.yml` retitled the ones
  that ship with a token that could write, and a grouped security update had to be retitled by hand.

## Decision

We will squash-merge every pull request, its title, a Conventional Commit checked by `lint.yml`'s `pr-title`, being the
commit that reaches `main` and the changelog. Commits inside a branch may be anything, and must be signed off (DCO, the
`dco` job).

We will update the dependencies with Renovate, self-hosted by `AdCodicem/renovate` with the account's GitHub App, from
the shared preset `AdCodicem/renovate-config` and its `groups-ecosystem` policy. `renovate.json` titles the packages of
`.github/shipped-dependencies` `fix(deps)` and everything else `build(deps)`, keeps the framework majors off as
Dependabot's ignores did, and groups the families that must move together. Dependabot keeps the alerts only.

We will protect `main` with two rulesets in place of `Default`: `main`, for everyone, which refuses deletion, force
pushes and anything but a squash-merged pull request, and requires `build and test`, `pr-title`, `workflows`,
`pre-commit` and `CodeQL` without requiring the branch to be up to date; and `main-human-gates`, which requires the same
checks strictly, branch up to date, and from which the Renovate and release Apps are exempt. No approval is required;
the Admin role may bypass both through a pull request only. CodeQL moves from default setup to `codeql.yml`, whose
`CodeQL` check is a required status check rather than the code scanning rule, which blocks while results are missing.

Alongside, the workflows start from `permissions: {}`, zizmor audits them, `.github/workflows/actions.lock` locks every
action beside the SHA pins, a dependency review job refuses a vulnerable or unlicensed dependency, and the build moves to
SDK 11 with the security analyzers on, the packages still on `net10.0`.

## Consequences

- One changelog line per pull request. A pull request that mixes a `feat` and a `fix` reads as its title alone: split
  it, or title it by the change that matters to a consumer. The 100-commit limit no longer applies.
- Renovate merges its own non-major updates once the `main` checks pass, without waiting for a rebase or a review;
  majors, and the vulnerability fixes Renovate opens at once, wait for a person.
- A Renovate pull request that leaves `actions.lock` stale stays red until someone runs
  `gh actions-lock --no-narrow --ignore-local-actions`: the tool's support in Renovate is experimental.
- GitHub signs squash commits, so a "require signed commits" rule stays possible.
- Scorecard's Code-Review check stays low: nobody reviews a solo maintainer's change, and no bot approves to pretend
  otherwise.
- Without `Microsoft.SourceLink.GitHub` the package graph is the same on a laptop and a runner, but the SDK's implicit
  versions still move with `rollForward: latestFeature`: no lock files, as ADR-0004 decided.

### Rejected alternatives

- **Keep rebase merges.** Every commit in the changelog, but the 100-commit limit and a check of every commit message
  stay, and GitHub does not sign rebased commits.
- **Keep Dependabot.** It cannot meet `main-human-gates` unattended (no rebase of a branch only behind `main`, CodeQL
  left `neutral`), and its auto-merge is enabled by `GITHUB_TOKEN`, which no ruleset can exempt.
