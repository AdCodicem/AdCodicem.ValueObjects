# Governance

AdCodicem.ValueObjects is run by a single maintainer. This page says who can change what, who holds each credential,
and how decisions are made.

## Members and roles

| Member | Role | Responsibilities |
| --- | --- | --- |
| [@AdCodicem](https://github.com/AdCodicem) | Maintainer, repository admin | Reviews and merges pull requests, approves releases, triages issues and vulnerability reports, owns the repository settings and the GitHub Apps |
| Contributors | Anyone opening an issue, a discussion or a pull request | Follow [CONTRIBUTING](CONTRIBUTING.md) and sign off their commits (DCO) |

## Access to sensitive resources

| Resource | Who has access |
| --- | --- |
| Repository administration, rulesets, settings | @AdCodicem (multi-factor authentication required) |
| `nuget-stable` environment (stable release approval, nuget.org trusted publishing of `release.yml`) | @AdCodicem, its required reviewer |
| `nuget` environment (previews, nuget.org trusted publishing of `preview.yml`) | `preview.yml` runs from `main` only; no secret |
| `github-pages` environment (the documentation site) | `deploy-docs.yml`, called from `preview.yml` and `release.yml` on `main` |
| Release GitHub App, ID 5993342, shared by the account's releasing repositories (changelog commit, tags, draft releases) | Installed on this repository, owned by @AdCodicem; its key lives in the `nuget-stable` environment only |
| Renovate GitHub App, `adcodicem-renovate` (dependency updates) | Installed on this repository; its key lives in the private `AdCodicem/renovate` runner |
| nuget.org account `AdCodicem` (package ownership, trusted publishing policies) | @AdCodicem (two-factor authentication required) |
| Private vulnerability reports and security advisories | @AdCodicem |
| Codecov and OpenSSF Best Practices project pages | @AdCodicem, through GitHub sign-in |

No other person has write access. Access is reviewed when this page changes.

## Granting access

Before anyone receives write access, admin rights, a reviewer role on an environment, or access to a secret, the
maintainer reviews them: a history of accepted contributions, an account with multi-factor authentication, and a
stated need. Access is granted at the lowest role that meets that need, recorded in the table above in the same pull
request, and removed when it is no longer used. GitHub Apps follow the same rule: only the permissions they use,
installed only on the repositories they serve.

## Secrets and credentials

- **Storage**: secrets live only in GitHub environment secrets limited to `main`; never in repository secrets, files,
  issues or logs. gitleaks and push protection refuse a commit that contains one.
- **Access**: only the jobs that need a secret run in its environment, and no job that installs or builds third-party
  code holds one (`.github/CLAUDE.md`, Stable releases).
- **Preference**: no long-lived secret when an alternative exists: nuget.org trusted publishing, Codecov through OIDC,
  short-lived GitHub App tokens minted per run.
- **Rotation**: GitHub App private keys are rotated every 12 months, and at once when a leak is suspected or a person
  with access leaves: create the new key, update the environment secret, run the workflow, then delete the old key.
  The release App is shared by the account's releasing repositories: its new key goes into each one's environment
  before the old key is deleted.

## Decisions

The maintainer decides. Decisions that are hard to reverse are recorded as [decision records](docs/adr) and
superseded by a new record, never edited. Proposals and questions are welcome in issues and Discussions.

## Continuity

There is no second admin. The MIT license lets anyone fork the repository and publish the packages under another
prefix; the packages already on nuget.org stay available, and the documentation site's source is in this repository.
