# Security assessment

The most likely and most damaging security problems for this project, and what addresses each. Reviewed at each
minor release and whenever a new kind of component or external interface is added. Last review: 2026-11-30.

## What is at stake

The packages generate code, and ship adapters, that run inside a consumer's application: every value that crosses
its boundaries (HTTP, JSON, a database, a message, a gRPC call) is checked by the rules a value object declares. A
defect lets a value through that its declaration forbids, or makes a request cost the application more than it
should. A compromise of the repository or of a release would put code into every application that restores the
packages, with that application's privileges.

## Threats

| # | Threat | Likelihood, impact | Controls |
| --- | --- | --- | --- |
| 1 | A malicious change reaches `main` (compromised account) | Low, high | Rulesets (pull requests only, required checks, no force push or deletion); multi-factor authentication; CODEOWNERS on `.github/`; DCO sign-off |
| 2 | Supply chain: a compromised action, tool or dependency | Medium, high | Actions pinned by full SHA (enforced by policy) and locked (`actions.lock`); Renovate's three-day release age; downloaded tools checked against their digest; least-privilege tokens; no secret where third-party code runs; NuGet audit at every severity; dependency review; zizmor and CodeQL on workflows |
| 3 | A tampered release | Low, high | Packs without credentials, digests checked before publishing, artifact attestations of every package and assembly, approval in the `nuget-stable` environment, immutable releases, nuget.org trusted publishing |
| 4 | Leaked credentials | Low, high | Secrets only in environments limited to `main`; gitleaks; secret scanning with push protection |
| 5 | Workflow injection through pull request metadata | Low, high | No `pull_request_target`; untrusted values through `env:` only; zizmor |
| 6 | A vulnerability reported but left unfixed | Low, medium | Private vulnerability reporting, 14-day first answer, 90-day coordinated disclosure (SECURITY.md) |
| 7 | A validation rule bypassed: a value object holds a value its declaration forbids | Medium, high | Normalize, then validate, then assign in every generated path; every integration goes through `TryCreate` or `TryParse`; `CreateUnchecked` reserved to reads of the application's own writes and documented; the contract kit (`ValueObjectContract`) and descriptor tests over every value object of the test domain |
| 8 | Denial of service through a pattern (catastrophic backtracking) | Medium, medium | Patterns are the consumer's `[GeneratedRegex]`; `VO0026` warns on one without `matchTimeoutMilliseconds`; patterns leaving .NET go through `ValueObjectPatternSyntax`, which refuses what it cannot read with certainty |
| 9 | Unsafe deserialization through a store or peer another program writes (MongoDB, MessagePack, protobuf-net) | Medium, medium | Validation on read unless the application opts into trust; `null` and unreadable values refused whatever the trust |
| 10 | A generated member that does not compile in a consumer's project, or binds to the consumer's own types | Low, medium | Every name fully qualified in generated code; generator tests compile every published snippet |

## Attack surface and critical paths

Every way untrusted input reaches code that runs with someone's privileges.

| Entry point | Input | Runs with | Critical path and protection |
| --- | --- | --- | --- |
| Generated `Create`, `TryCreate`, `Parse`, `TryParse` and conversions | Any value an application hands them | The consumer's application | Normalize, validate, assign; fail-fast validation; unit and contract tests over the test domain |
| ASP.NET Core binding, JSON converters, OpenAPI and JSON Schema writers | HTTP requests and bodies | The consumer's application | `TryCreate` or `TryParse`, refusals as problem details with the rule's code; RDG and integration tests |
| EF Core, Dapper, MongoDB, MessagePack, protobuf-net, gRPC adapters | Database rows, documents, messages | The consumer's application | Validation on read except the application's own EF Core and Dapper writes; integration tests against real servers |
| Pull requests (`ci.yml`, `lint.yml`, `codeql.yml`) | Untrusted code, titles, branch names | A read-only token, no secret | No `pull_request_target`; untrusted values through `env:` only; zizmor, CodeQL and dependency review; `build and test` required before merge |
| Release (`release.yml`) and previews (`preview.yml`) | A dispatch or a schedule on `main` | The release App and nuget.org's OIDC, after approval for a stable release | Packs in a credential-free job; digests checked; approval in `nuget-stable`; attestations; immutable releases |
| Renovate | Package registries' metadata | The Renovate App | Three-day release age, required checks before its merges, dependency review |

## Residual risks

- A solo maintainer reviews their own changes: nobody else reads a change before it lands.
- The code the generator emits lives in the test assemblies and is audited by hand, not measured by coverage.
- A consumer may call `CreateUnchecked`, or opt into trust on a store another program writes, and so skip validation by
  choice.
