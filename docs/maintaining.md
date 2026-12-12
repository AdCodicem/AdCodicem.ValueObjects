# Maintaining

One-time setup that lives in GitHub and nuget.org settings rather than in this repository, and the routines the
publishing workflows leave to a person. Several workflows here succeed while doing nothing until the matching switch
is on, so this list is worth checking if something looks wired up but never happens.

## Publishing a preview

`preview.yml` publishes a preview of every package to nuget.org every Monday at 07:15, Paris time, and whenever it is
dispatched (**Actions → preview → Run workflow**, from `main`: a dispatch from another branch stops at its first
job). It publishes only when a package input changed since the version nuget.org has from the nearest commit, and
then all thirty-two packages at one version, or none.
[ADR-0009](adr/0009-publish-previews-weekly-when-a-package-input-changed.md) has the reasoning.

Each run says what it decided. The **compute the version** job prints the version semantic-release would give the
next release, and **decide what to publish** writes a summary, *Preview: publish*, *repair* or *none*, with the
reason and the package inputs that changed:

- **publish**: the tests run on `HEAD`, the pack job packs it at `<next release>-preview.<commits since the last stable
  tag>`, `heavy.yml` runs native AOT and the integration suite on that commit, and the .NET 11 island over those
  packages, and the publish job attests and pushes it.
- **repair**: a previous push stopped midway, so nuget.org has the base version for some packages only. The run
  packs that commit again at that version, tests included, and pushes only the missing packages. Whatever `HEAD`
  changed since waits for the next run, so dispatch again once the repair is green.
- **none**: nothing that ships changed. The tests, the pack and the push are skipped.

Whatever it decided, a run whose jobs all succeeded redeploys the site, labelled with the version on nuget.org that
describes the commit it builds. A run with a failed or cancelled job deploys nothing.

### When a run is red

- **A heavy job failed** (`heavy / native AOT`, `heavy / integration tests`): nothing was
  published. The same job on `main`, run by `heavy.yml` after the merge, has usually shown it first. Fix it on `main`
  and dispatch again; **Re-run failed jobs** helps only with a job that died before its tests ran. A **repair** run
  tests the base commit, whose code no fix on `main` changes: complete that version instead, with **Re-run failed jobs**
  on the publish job of the run that stopped midway, or by pushing the missing packages of its `packages-<version>`
  artifact by hand, dependencies first, then dispatch again. `heavy / compat (.NET 11)` blocks too, a failed test or its
  .NET 11 SDK failing to install ([below](#the-net-compatibility-island)): fix the island, or the packages, on `main`.
- **The publish job failed.** Use **Re-run failed jobs** on that run. It pushes the same bytes, already tested and
  attested, and only what nuget.org still lacks. If a newer run has published since, its recheck refuses ("something
  was published since"): dispatch `preview.yml` instead, which decides again.
- **The wait for nuget.org timed out.** The push succeeded, but nuget.org had not listed every package, or served
  every symbol package, within 30 minutes. Re-run the failed job once nuget.org has caught up; it pushes nothing
  that is already there.
- **A symbol package is still missing.** Re-run the failed job, which pushes it. If nuget.org's validation rejected
  it, and e-mailed the account to say so, a re-run cannot help: the version stays without symbols, which blocks
  nothing, since the gate does not look for them. Uploading the `.snupkg` from the run's `packages-<version>`
  artifact through nuget.org's upload page is the manual way.
- **The plan failed right after a stable release** ("v… is tagged, but nuget.org has no version of these packages
  from … on"). nuget.org has not listed the release yet: wait, and dispatch again.
- **The plan failed because the version "is already on nuget.org (…), packed from another commit".** A preview left
  above a later, lower stable release, after a revert, holds the number this one computed. The next commit on `main`
  moves the number.
- **The pack failed on the API baseline (`CP0001` and the like).** The commits since the last release are typed as
  fixes, so the preview is held to that release's API. A breaking change typed `fix` is the usual cause: it needs a
  `!`.

### The version

The version is the next release's, as semantic-release would compute it, suffixed `-preview.<N>`, where `N` counts
the commits since the last stable tag: `0.3.0-preview.172` is the 172nd commit after `v0.2.1`, leading to `0.3.0`.
After a feature is reverted the next preview can be lower than one already published; the plan warns, and NuGet keeps
offering the higher one as the latest prerelease until a higher version ships.

### Routines

- **After a merge**, `heavy.yml` runs on `main`: native AOT, the integration suite and the .NET 11 island, the first
  two of which the pull request already ran, so that a commit landed through the ruleset's bypass is tested too. A
  newer push cancels an older one's run, so a red run names the tip of the push it tested, which may be later than the
  commit that broke it; it also holds back the next preview, which runs the same jobs. The island runs on no pull
  request: dispatch `heavy.yml` on the branch to run it before the merge.
- **On a pull request**, `ci.yml` runs every job, whatever the pull request changes (ADR 0016): each family's project
  of the unit suite in a job of its own, the build, the generator and RDG suites, the compiled model, the pack and its
  checks, the release tooling, the site, and `heavy.yml`'s native AOT and integration jobs. A push to `main` runs the
  same, `heavy.yml` running by itself. A pull request adding a project adds it to `AdCodicem.ValueObjects.slnx`. One under `src/` also goes into
  a family's `projects` in `.github/ci-families.json`, and that family's project of the unit suite references it; a new
  family's project, `tests/AdCodicem.ValueObjects.UnitTests.<Name>`, imports `..\UnitTests.props`
  (`tests/AdCodicem.ValueObjects.UnitTests/CLAUDE.md`) and goes into the family's `tests` and the `InternalsVisibleTo`
  entries of `src/Directory.Build.props`. Either then replaces `codecov.yml`'s flags between its `ci-families` markers
  with what `.github/scripts/ci-families-check.sh --codecov-flags` prints, or the `families` job fails; it checks neither the import
  nor the `InternalsVisibleTo` entry, and the entry changes every package's bytes (`src/Directory.Build.props` is a
  package input), so the next preview publishes. A folder added to a project of the unit suite needs none of this.
- **Before a stable release**, dispatch `preview.yml` if package inputs changed since the last preview, and start the
  release once that run is green (see [Cutting a stable release](#cutting-a-stable-release)).
- **After merging a security update of a dependency the packages ship**, dispatch `preview.yml` rather than wait for
  Monday, and consider a release: previews receive no fixes of their own (`SECURITY.md`). A release is possible only
  if the update landed as `fix(deps)` ([Dependency updates](#dependency-updates)): a `build(deps)` commit gives
  semantic-release nothing to release.
- **When an advisory is published on a package of the NuGet graph**, every restore turns red once nuget.org's audit
  data carries it, on `main`, on every pull request that builds and in `preview.yml`, and in the island
  ([below](#the-net-compatibility-island)): NuGetAudit reads
  every package of the graph, transitive ones included, from level `low`, and its warnings (`NU1901` to `NU1904`) are
  errors here, as every warning is (`TreatWarningsAsErrors`). nuget.org updates those files a few times a day at most,
  after GitHub's advisory database, so the Dependabot alerts and the push message show the advisory first: fix it
  then, before restores fail; Renovate opens the fix at once ([Dependency updates](#dependency-updates)).
- **On Microsoft's patch day**, the second Tuesday of the month, Renovate's ".NET servicing" group brings every
  Microsoft package of the patch, `dotnet-ef` and the `Microsoft.Extensions.Options` and
  `Microsoft.Extensions.DependencyInjection.Abstractions` pins in one `fix(deps)` pull request, three days later, or at
  once for a vulnerability fix ([Dependency updates](#dependency-updates)). If its restore still fails, move what it
  missed on its branch.
- **After 60 days without activity in the repository**, GitHub disables the schedule of a public repository's
  workflow. Turn it back on with `gh workflow enable preview.yml`.
- **Failures of a scheduled run are notified to whoever last changed its cron line**, not to whoever dispatches it.
  If the run page names an actor other than you, push a commit of your own that touches the cron line, or watch the
  workflow.

### Checking a run's provenance

The first time `preview.yml` publishes, and after any change to its publish job, dispatch it rather than wait for
Monday, and check:

1. the thirty-two packages are on nuget.org at the version the run printed, and the publish job finished its wait for
   the listing;
2. an assembly restored from nuget.org verifies, and the certificate comes from Sigstore's public-good instance:

   ```sh
   gh attestation verify ~/.nuget/packages/adcodicem.valueobjects.json/<version>/lib/net10.0/AdCodicem.ValueObjects.Json.dll \
     --repo AdCodicem/AdCodicem.ValueObjects \
     --signer-workflow AdCodicem/AdCodicem.ValueObjects/.github/workflows/preview.yml --format json
   ```

3. `/docs/preview/` reads `Preview (<version>)`.

Once the first publish from `preview.yml` has succeeded, delete the Trusted Publishing policy of `ci.yml` on
nuget.org (see [Secrets and external services](#secrets-and-external-services)). Check the next Monday's run too:
it should decide *none* if nothing changed, redeploy the site, and name you as its actor.

## Cutting a stable release

`v0.1.0` is the version baseline: a stable tag placed by hand on `main`, so semantic-release counts from `0.1.0`
instead of starting at `1.0.0`. It is not a release — no `0.1.0` package exists, and nuget.org then had only the two
previews. The reasoning and the measurements are in
[ADR-0003](adr/0003-hybrid-release-manual-stable-continuous-preview.md).

Before releasing, make sure what ships has been previewed: if package inputs changed since the last preview,
dispatch **preview** from `main` and wait until it is green. Its publish job ends only once nuget.org lists every
package, and nuget.org needs minutes for that, so a release started earlier would compare against a nuget.org that
has not caught up.

Then run **Actions → release → Run workflow** with `dry_run` ticked and read the version it computes before running
it for real. Publishing to nuget.org cannot be undone — a package can be delisted, never unpublished. The **was it
previewed** job warns on the run page when the release ships package inputs that no version on nuget.org carries;
it never blocks the release, and it runs before the release job so that its warning is there when the `nuget-stable`
reviewer approves. The **suites**, **pack** and **heavy** jobs must pass: the release job waits for all three. The
pack job, which holds no credential, packs only the packable projects under `src/` and freezes the documentation;
**heavy** runs `heavy.yml` on the same commit, native AOT and the integration suite built from it and the
.NET 11 island over the packed packages, compat blocking the release whatever .NET 11 it targets, and is skipped on a
dry run; the release
job builds nothing, checks what the pack job produced against its digests, and pushes it.

The pack job freezes the documentation on every run, the dry run included. A real run commits
`website/versioned_docs/` along with the changelog, then redeploys the site from the new tag
([ADR-0005](adr/0005-version-the-documentation-site.md)). After the first real release, check four things on the
site:
- `/docs/` names the new line in the version selector, for example `0.2.x (0.2.0)`;
- the **Preview** button leads to `/docs/preview/`;
- the "no stable release yet" bar is gone;
- the release commit contains `website/versioned_docs/version-<line>/api/`.

If the pack or the snapshot fails, the pack job fails and the release job never starts, so nothing is published:
correct it and dispatch again. If the release is published but its **publish documentation** job fails, use **Re-run
failed jobs** on that run: it keeps the tag the release job computed. Dispatching **preview** from `main` works too:
it redeploys the site, labelled with the version on nuget.org, once nuget.org lists the release; before that, its
plan fails on purpose.

If semantic-release fails in its publish step, after it has tagged, nothing completes the release by itself.
semantic-release tags and pushes the changelog commit before it pushes the packages, and creates the GitHub Release
after them. `push-packages.sh` pushes in dependency order, with retries, so what reached nuget.org is a prefix of the
set that can be restored; the rest is in the run's `release-packages` artifact. Push the missing packages by hand, in
the order the log prints ("Push order: …"), then create the GitHub Release from the tag by hand, with that artifact's
`.nupkg` and `.snupkg` files as its assets. That release carries no provenance attestation and cannot get one. The
**attest provenance** job runs only when the release job reports a tag, which a failed semantic-release never does,
and a re-run releases nothing. Only a run of `release.yml` signs as `release.yml`, which is what the
`--signer-workflow` check in a release's notes requires. Say in its notes that it is not attested, rather than
copying the verification commands a release normally carries. Until the release is complete, `preview.yml` refuses
to publish ("complete it by hand").

If semantic-release fails after its publish step, every package pushed and the draft created, as 0.3.0 did in its
success step, dispatch **release** from `main` with `complete` set to the tag (`v0.3.0`). Every other job is
skipped; the `resume` job, in the `nuget-stable` environment, checks that the tag is on `main` and that its GitHub
Release is still a draft, then **attest provenance** attests the draft's own `.nupkg` and `.snupkg` and their
assemblies, attaches the bundle and publishes the release, and **publish documentation** deploys the site at the tag.
The draft's assets are the files semantic-release attached from the pack job's checked artifact, and the attestation
signs as `release.yml`, so the release reads like any other. It refuses a tag whose release is published already, and
one with no release at all, which the procedure above creates by hand.

After a stable release, move every rule of `src/AdCodicem.ValueObjects.Generators/AnalyzerReleases.Unshipped.md` into
a `## Release <version>` section at the end of `AnalyzerReleases.Shipped.md`, under `### New Rules`, `### Changed
Rules` or `### Removed Rules` as the release did, leaving the unshipped file its two comment lines. The release
tracking analyzer then asks for a `### Changed Rules` entry when a shipped rule changes severity or category, and the
shipped file records which version brought each identifier. Neither file is a package input, so the `chore` commit
publishes no preview.

The GitHub Release ends with a table linking each package to its version page on nuget.org, and carries the
`.nupkg` and `.snupkg` files as assets, signed by a SLSA build provenance attestation that the **attest
provenance** job adds (`AdCodicem.ValueObjects.<version>.sigstore.json`). Its subjects are the packages and every
assembly inside them, so a package restored from nuget.org, whose `.nupkg` nuget.org has re-signed, is checked
through its assemblies (`SECURITY.md`). That holds from `0.3.0-preview.<N>` and `0.3.0` on, the first versions
published since the assemblies became subjects; earlier releases attest at most their `.nupkg` and `.snupkg`, and
earlier previews nothing. After a release, check that its attestation covers the assemblies, with
`gh attestation verify` on a restored DLL and
`--signer-workflow AdCodicem/AdCodicem.ValueObjects/.github/workflows/release.yml`.

Releases are immutable on this repository, and a published release refuses any new asset, so semantic-release only
creates a **draft** (`draftRelease` in `.releaserc.json`): the attest provenance job attaches the bundle to it and
then publishes it. Until that job succeeds, the release exists only as a draft, even though nuget.org already has the
packages. If it fails, use **Re-run failed jobs**: dispatching the release again would find nothing to release and
skip it. Do not publish the draft by hand either, or the release freezes without its bundle. The table is not written
by hand: `.github/scripts/package-ids.sh` reads every packable project under `src/` in the pack job, which hands the
list to semantic-release, and `release-pack.sh` fails the pack job, before anything is pushed, if that list does not
match the packages it built. The links can answer 404 for a few minutes after the release, until nuget.org has
indexed the push. In the other direction, each package's release notes on nuget.org point to its GitHub Release, or
to `CHANGELOG.md` for a preview, which has no release of its own (`src/Directory.Build.props`).

## GitHub settings

| Setting | Where | Without it |
|---|---|---|
| Allow auto-merge | Settings → General → Pull Requests | Nothing in this repository queues it any more: Renovate merges its own pull requests. Keep it for queuing your own. |
| Squash merging only, with the pull request title and description as the commit; merge commits and rebase merging off | Settings → General → Pull Requests | A pull request lands as its branch's commits rather than its title, which `pr-title` checked and semantic-release reads ([ADR-0017](adr/0017-squash-merge-renovate-and-layered-rulesets.md)). |
| Ruleset **`main`**: no deletion, no force push, linear history, changes through a squash-merged pull request with its review threads resolved, no approval, required checks **`build and test`** (`ci.yml`), **`pr-title`**, **`workflows`** and **`pre-commit`** (`lint.yml`) and **`CodeQL`** (`codeql.yml`), not strict; the release App bypasses it always, the Admin role through a pull request only | Settings → Rules → Rulesets | A red build, or one that breaks native AOT, can merge, and a red `fix(deps)` would then release a broken patch. The checks are job names: renaming any of these jobs leaves every pull request waiting for a check that never reports. **`build and test`** is `ci.yml`'s aggregator, which fails unless every job it needs succeeded: `families`, `format`, a `unit (<family>)` job per family, the `build` job (the build, the generator and RDG suites, the compiled model and the pack), `release tooling`, `DCO`, `dependency review`, and on a pull request `heavy.yml`'s native AOT and integration jobs ([ADR-0016](adr/0016-run-every-job-on-every-pull-request.md)). A job that must block a merge goes into its `needs`, never into this list. The jobs of `heavy.yml` (`native AOT`, `integration tests`, `compat (.NET 11)`) never join them: they run inside `build and test` on a pull request, compat aside, after the merge, and gate every preview and stable release. No workflow reports coverage to GitHub, so no code coverage rule: Codecov's `codecov/patch` and `codecov/project` are the coverage signal ([ADR-0006](adr/0006-coverage-is-a-signal-not-a-goal.md)). No "code scanning results" rule either: it blocks while an analysis runs; the `CodeQL` check gates instead. |
| Ruleset **`main-human-gates`**: the same checks, strict (branch up to date with `main`); the Renovate and release Apps exempt, the Admin role bypassing through a pull request only | Settings → Rules → Rulesets | Two pull requests that each passed can break `main` together. Without the Apps' exemption, Renovate's updates wait for a rebase and a person, and the release job cannot push its changelog commit. |
| Sign-off on web-based commits required | Settings → General | A merge or an edit made in GitHub's interface carries no `Signed-off-by`, which the `dco` job would refuse on the next pull request touching it. |
| Actions must be pinned to a full-length commit SHA | Settings → Actions → General | A tag moved upstream changes what runs. Leave "Require lockfile" off until Renovate's support for `actions.lock` is stable. |
| Allow GitHub Actions to create and approve pull requests: off | Settings → Actions → General | No workflow here opens or approves a pull request. |
| Dependabot alerts on, Dependabot security updates off | Settings → Code security | Renovate opens the vulnerability pull requests from the alerts; Dependabot's would wait for a rebase and a person. |
| Discussions | Settings → General → Features | `.github/DISCUSSION_TEMPLATE/q-a.yml` and the issue-template link to Discussions go nowhere. |
| Pages source: GitHub Actions | Settings → Pages | `deploy-docs.yml` uploads an artifact that is never served. |
| `github-pages` environment limited to `main` (the default) | Settings → Environments | Nothing breaks, but a deployment from another branch could replace the live site. Every deployment this repository makes runs from `main`: `preview.yml`, whose first job stops a dispatch from any other branch, and `release.yml`. `deploy-docs.yml` can no longer be dispatched, and `ci.yml`'s **documentation site** job, which builds the site on a pull request reaching it and on `main`, deploys nothing. |
| Immutable releases | Settings → General → Releases | Nothing breaks, but release assets and tags could be altered after publication. With it on, a published release takes no new asset, which is why `release.yml` publishes a draft only after the attest provenance job has attached its bundle; turning it off does not require undoing that. |
| Code scanning: **default setup off** | Settings → Code security → Code scanning | `codeql.yml` runs the advanced setup, whose `CodeQL` check the rulesets require; GitHub refuses an advanced configuration's results while default setup is on (*"CodeQL analyses from advanced configurations cannot be processed when the default setup is enabled"*). |
| GitHub Sponsors | Account settings | `.github/FUNDING.yml` has no effect. |

`@semantic-release/git` pushes the changelog commit and the tag to `main`, which the ruleset on `main` rejects
(*"GH013: Changes must be made through a pull request"*). A ruleset's bypass list takes repository roles,
teams, GitHub Apps and deploy keys, but not the `GITHUB_TOKEN` a workflow runs with, so `release.yml` pushes
as a dedicated GitHub App instead:

1. Create a GitHub App (Settings → Developer settings → GitHub Apps → New), with no webhook, repository
   permissions **Contents**, **Issues** and **Pull requests** set to *Read and write*, installable on this
   account only. Generate a private key.
2. Install it on this repository only.
3. Add the App to the bypass list of the ruleset on `main` (Settings → Rules → Rulesets), mode *Always allow*.
4. On the `nuget-stable` environment, add the variable `RELEASE_APP_CLIENT_ID` (the App's Client ID) and the
   secret `RELEASE_APP_PRIVATE_KEY` (the whole `.pem`). Keeping them on the environment rather than the
   repository means the key is only readable once the required reviewer has approved the run.

Without them the release job stops at its first step, before anything is published.

## Dependency updates

Renovate, self-hosted by the private `AdCodicem/renovate` runner with the account's GitHub App (`adcodicem-renovate`),
updates every ecosystem: the NuGet packages of `Directory.Packages.props`, the SDK of `global.json`, the local tools,
the release tooling, the site, the pre-commit hooks, pre-commit's hash-pinned requirements and the actions. The policy
is the shared preset `AdCodicem/renovate-config`; `renovate.json` adds what is particular to this repository
([ADR-0017](adr/0017-squash-merge-renovate-and-layered-rulesets.md)). Dependabot keeps the alerts only: its version
and security updates are off.

- **Three days of release age.** A version is proposed once it has been public for three days, so that a broken or
  compromised release has time to be pulled first. Vulnerability fixes skip it and open at once.
- **Renovate merges non-majors itself.** Minor, patch, digest and lock file updates merge as soon as the checks of the
  `main` ruleset pass, by Renovate's App, which the `main-human-gates` ruleset exempts: no rebase, no review. Majors
  wait for you: read the release notes, then squash-merge.
- **`fix(deps)` for what ships.** `renovate.json`'s "Shipped" rule titles an update of a package of
  `.github/shipped-dependencies` `fix(deps): …`, in a pull request of its own, so that merging it releases a patch;
  every other update is `build(deps): …` and releases nothing. The list holds the dependencies the nuspecs name, plus
  `Microsoft.CodeAnalysis.CSharp` and `PolySharp`, compiled into the generator; a step of `ci.yml` fails when it no
  longer matches the packed nuspecs, or when `renovate.json`'s rule names other packages. A major of a shipped package
  that breaks consumers is retitled `fix(deps)!: …` before it merges, which releases a minor while the version is 0.x.
  A group sets no type of its own: Renovate titles a pull request with the highest type among its updates (`fix` over
  `build`), so a group is `fix(deps)` only when it moves a shipped package, and `build(deps)` when it moves test-only
  packages or the compatibility island alone. The island ships nothing: its rule titles its pins `build(deps)`, those
  the "Shipped" rule names included.
- **No framework major.** The majors of `Microsoft.EntityFrameworkCore*`, `Microsoft.AspNetCore.*`,
  `Microsoft.Extensions.*`, `Microsoft.OpenApi`, `Npgsql.EntityFrameworkCore.PostgreSQL`, `HotChocolate*`,
  `NJsonSchema*` and the packages whose majors follow them (`dotnet-ef`, `NSwag.*`, `Swashbuckle.AspNetCore*`,
  `Serilog.Extensions.Logging`, `System.Security.Cryptography.Pkcs`), of every other shipped dependency and of the
  test-only packages of their families, are disabled in `renovate.json`, and so are the minors of
  `Microsoft.CodeAnalysis.CSharp*`: its `major.minor` is the oldest compiler that loads the generator (#190). A new
  major is supported by a decision, a dependency floor or a target framework
  ([ADR-0010](adr/0010-version-every-package-in-lockstep-independently-of-dotnet.md)), never by a bump, so check the
  shipped dependencies for one before each stable release. A vulnerability fixed only on a new major opens no pull
  request, and its alert stays open: treat it as a deliberate migration under ADR-0010. `Microsoft.Agents.AI`,
  test-only, holds at 1.28.x for the same reason: 1.29 requires `Microsoft.Extensions.AI.Abstractions` and
  `Microsoft.Extensions.DependencyInjection.Abstractions` 11 (NU1109 on the 10.x pins, #283); lift the rule with the
  move to `Microsoft.Extensions.AI` 11.
- **Families in groups of their own.** `xunit.v3*`, `Microsoft.CodeAnalysis*`, `HotChocolate*`,
  `ModelContextProtocol*`, `Microsoft.Azure.Functions.Worker*`, `protobuf-net*`, `NJsonSchema*` with `NSwag.*`, and
  Confluent's packages with `librdkafka.redist`, require one another at one version, so a bump of some without the rest
  fails the restore (NU1608, #189; NU1605). Each family comes in a pull request of its own, `fix(deps)` when it moves a
  shipped package.
- **Microsoft's servicing in one pull request.** The ".NET servicing" group moves ASP.NET Core, EF Core, the
  `Microsoft.Extensions.*` packages, Npgsql's provider, `System.Security.Cryptography.Pkcs` and `dotnet-ef` together,
  the `Microsoft.Extensions.Options` and `Microsoft.Extensions.DependencyInjection.Abstractions` pins among them: an
  update asking for a later version of either no longer fails its restore with NU1109, as the .NET advisories of
  2026-10-13 did under Dependabot.
- **A vulnerability update that pins a new transitive dependency.** Renovate can fix a vulnerable transitive dependency
  of a shipped package by adding a `<PackageVersion>` to `Directory.Packages.props`, which transitive pinning makes a
  dependency of the package. If `.github/shipped-dependencies` does not name it yet, the pull request opens as
  `build(deps)` and the `build` job, so **build and test**, fails on the list. Push the line to the list and to
  `renovate.json`'s "Shipped" rule on its branch, then retitle the pull request `fix(deps): …`: Renovate titled it from
  the base branch's configuration. Never land the line in a pull request of its own: nothing on `main` ships that ID
  yet, so the check fails there too.
- **The workflow lockfile.** Renovate moves an action's SHA pin and its comment, and tries to regenerate
  `.github/workflows/actions.lock`, a support still experimental. A pull request that leaves the lockfile stale fails
  `workflows`: check it out, run `gh actions-lock --no-narrow`, commit the lockfile (signed off), and push.
- **Audit warnings stay errors.** An advisory published anywhere in the graph breaks this build overnight
  ([Routines](#routines)), and that red build is the earliest signal, so `NU1901` to `NU1904` are deliberately not in
  `WarningsNotAsErrors`, which would leave the alerts as the only one. An advisory that has no fix, or that cannot
  reach this repository's use of the package, is silenced one at a time, with
  `<NuGetAuditSuppress Include="https://github.com/advisories/GHSA-…" />` in `Directory.Build.props`, or the island's
  own, and a comment saying why and when to remove it: the documented, reviewable way.
- **Alerts GitHub dismisses on its own.** Every package of the root `package-lock.json`, the release tooling, is
  development-scoped, and GitHub's preset rule "Dismiss low impact issues for development-scoped dependencies", on by
  default for a public repository, dismisses the alerts on them whose weaknesses all lie in its list. The push
  message's count leaves those out; the alerts page lists them as dismissed.
- **protobuf-net and the native AOT job.** The application of `tests/NativeAot/AdCodicem.ValueObjects.NativeAot.ProtobufNet`
  publishes the model protobuf-net's generator writes, which warns at each call into a serializer; the job lets through
  the warnings its `aot-warnings.allowed` lists, one extended regular expression per line, and fails on any other. A
  protobuf-net update whose generated code or annotations warn otherwise fails the job, naming the new warning: read
  it, and move the list with the update when the warning is protobuf-net's own, never one of this library's code.
- **Microsoft.AspNetCore.Components and the native AOT job.** The main application of `tests/NativeAot` renders Blazor
  components, and Components warns for itself at assembly level, `IL2104` and `IL3053`, which that application's
  `aot-warnings.allowed` lists. Those warnings come from the runtime pack the SDK resolves, so an SDK or ASP.NET Core
  patch that makes Components, Microsoft.JSInterop or another framework assembly warn otherwise fails the job, naming
  the warning: add the line when the warning is the framework's own, never one of this library's assemblies.

Some versions are bumped by hand, because Renovate never sees them:

- actionlint, which `lint.yml` downloads as a binary: change `ACTIONLINT_VERSION` and `ACTIONLINT_SHA256` together,
  taking the digest of `actionlint_<version>_linux_amd64.tar.gz` from the release's checksums file.
- the Azurite image the integration suite's Functions fixture names at an exact version
  (`tests/AdCodicem.ValueObjects.IntegrationTests/Fixtures/FunctionsHostFixture.cs`). The Functions host's image,
  `mcr.microsoft.com/azure-functions/dotnet-isolated:4-dotnet-isolated10.0`, is a moving tag, as `mongo:7.0` is, and
  moves to the next .NET's tag with the target framework.
- `mongo:7.0`, which the integration suite and the compatibility island run in place of `mongo:8.0`: every MongoDB 8.x
  refuses to start on a Linux kernel 6.19 or later ([SERVER-121912](https://jira.mongodb.org/browse/SERVER-121912)),
  which GitHub's runners run since their image of 2026-10-18. Once an 8.x starts there, move both fixtures back to
  `mongo:8.0` and the support tables of `README.md` and `website/docs/packages.md` back to MongoDB 8, removing their
  footnote.

## Supply chain and the OpenSSF scorecard

`scorecards.yml` publishes to the OpenSSF API weekly, which is what backs the README badge. Most of what it
measures is settled in this repository — see
[ADR-0004](adr/0004-pin-the-supply-chain-by-digest-not-nuget-lock-files.md) — but four things live in settings
or in another service and cannot be fixed by a commit.

| What | Where | Why it matters |
|---|---|---|
| **Private vulnerability reporting**, left enabled | Settings → Code security | `SECURITY.md` links straight to `/security/advisories/new`. With reporting disabled that link 404s and the policy tells a reporter to do something they cannot. |
| **OpenSSF Best Practices entry** | [bestpractices.dev](https://www.bestpractices.dev/) → sign in with GitHub → add `https://github.com/AdCodicem/AdCodicem.ValueObjects` | The `CII-Best-Practices` check is looked up by repository URL. Creating the entry scores *InProgress*; answering the questionnaire honestly reaches *Passing*, which is the realistic ceiling for a single-maintainer project. |
| **Renovate's action updates**, left enabled | `renovate.json`, the runner `AdCodicem/renovate` | GitHub raises **no security alerts for actions pinned to a SHA**, only for ones on a floating version. Renovate's updates, three days after a release, are what replaces that alerting, so removing the App from this repository silently removes the safety net the pinning depends on. |
| **Branch protection**, before handing Scorecard a token that can read it | Settings → Rules | The `Branch-Protection` check currently errors and is *excluded from the average*. Giving `scorecards.yml` a `repo_token` with `Administration: Read-only`, or creating an ACTIVE ruleset on `main`, makes it readable — and it then enters the average at the heaviest weight. Its tiers are hard-gated: without "block deletions" and "block force-pushes" nothing above them counts, so enabling the read before the protection exists *lowers* the score rather than raising it. |

One more pin lives in a workflow rather than in Renovate's reach: actionlint, which `lint.yml` downloads at the
version `ACTIONLINT_VERSION` names and checks against `ACTIONLINT_SHA256` before running it. It is bumped by hand
([Dependency updates](#dependency-updates)).

One check stays low on purpose. `Code-Review` counts changesets approved by someone other than their author,
which a single maintainer cannot honestly produce — auto-approving pull requests with a bot would move the
number without moving the thing it measures.

`Signed-Releases` looks for signatures or SLSA provenance among the GitHub Release assets of the most recent
releases. Each stable release now attaches a Sigstore provenance bundle, but releases cut before that carry
none, so the score climbs as new releases replace them rather than all at once.

## Secrets and external services

| What | Where | Used by |
|---|---|---|
| **NuGet Trusted Publishing policies**, one per workflow file, each bound to its environment: `preview.yml` with `nuget`, `release.yml` with `nuget-stable`. Owner `AdCodicem`, repository `AdCodicem.ValueObjects`, package glob `AdCodicem.ValueObjects*`, new packages and new versions allowed. | nuget.org → your user name → Trusted Publishing | The OIDC exchange of `preview.yml`'s publish job and `release.yml`'s release job (`NuGet/login`, `user: AdCodicem`). No stored API key. |
| **`nuget` environment** — deployment branches limited to `main`, no required reviewer | Settings → Environments | `preview.yml`'s publish job. A required reviewer here would hold every weekly preview until someone clicks; use `nuget-stable` for that instead. |
| **`nuget-stable` environment** — deployment branches limited to `main`, required reviewer(s) | Settings → Environments | `release.yml`'s release job. This is the approval gate: `workflow_dispatch` starts the workflow, but the job waits for a reviewer before the OIDC exchange and `npx semantic-release` run. |
| `RELEASE_APP_CLIENT_ID` (variable) and `RELEASE_APP_PRIVATE_KEY` (secret) on `nuget-stable` | Settings → Environments → `nuget-stable` | `release.yml`, to push the release commit and tag past the ruleset on `main` as a GitHub App. See [Repository settings](#github-settings) for creating the App. |
| `CODECOV_TOKEN` | codecov.io → link the repository, then Settings → Secrets → Actions | The coverage uploads of `ci.yml`'s `coverage` job, one per Codecov flag, and of `heavy.yml`'s integration job on `main` and on every pull request, which `ci.yml` hands the secret to. A public repository uploads without it — CI run 128 logged `Token length: 0` and the report still arrived —, so the secret is read only if it exists, which a private repository, or Codecov refusing tokenless uploads, would need. `fail_ci_if_error: false` keeps CI green when an upload is refused. Codecov posts `codecov/patch` and `codecov/project` on each pull request that uploads coverage, against the floors in `codecov.yml` ([ADR-0006](adr/0006-coverage-is-a-signal-not-a-goal.md)). |

Trusted Publishing is set at the account level on nuget.org, not per package, and a policy names a workflow file
and an environment: a run of any other file, or of the same file in another environment, is refused at the OIDC
exchange. Renaming `preview.yml` or `release.yml`, or moving a publish job to another environment, therefore needs
the policy changed on nuget.org first. After adding a policy, check that it reads *active*, not *temporarily active*,
and that `user: AdCodicem` in the workflows names the user who created it.

`ci.yml` published previews until `preview.yml` replaced it, under a policy of its own bound to `nuget`. Add the
`preview.yml` policy before that change merges, and delete the `ci.yml` one once `preview.yml` has published its first
preview ([Checking a run's provenance](#checking-a-runs-provenance)).

## Retired packages

Six packages are retired without a stable release ([ADR-0015](adr/0015-retire-six-satellites.md)):
`AdCodicem.ValueObjects.Marten`, `AdCodicem.ValueObjects.Wolverine.Http`, `AdCodicem.ValueObjects.HotChocolate.Data`,
`AdCodicem.ValueObjects.Orleans`, `AdCodicem.ValueObjects.CommandLine` and `AdCodicem.ValueObjects.CsvHelper`. Their
previews stay on nuget.org, and no workflow publishes them again. Deprecate each one by hand, once: nuget.org → the
package → **Manage package** → **Deprecation**, every version selected, reason *Legacy*, no alternate package, and a
custom message linking ADR 0015. Never unlist them: a deprecation shows in the NuGet package manager and in
`dotnet list package --deprecated`, where unlisting only hides a package from search.

## The .NET compatibility island

`tests/Compat` installs the packages a commit packs into `net11.0` applications on .NET 11, and
`heavy.yml`'s `compat (.NET 11)` job runs it after every push to `main`, before every preview and stable release, on
the packages they publish, and on dispatch, never on a pull request
([ADR-0010](adr/0010-version-every-package-in-lockstep-independently-of-dotnet.md),
[ADR-0013](adr/0013-run-a-targeted-pull-request-ci-and-the-heavy-jobs-before-a-release.md),
[ADR-0016](adr/0016-run-every-job-on-every-pull-request.md)). It holds two projects: the
main one, and `tests/Compat/Swashbuckle`, which installs `AdCodicem.ValueObjects.Swashbuckle` apart, since Swashbuckle
10 fails on the `Microsoft.OpenApi` 3 the main project's `Microsoft.AspNetCore.OpenApi` 11 brings; the job runs both,
the second also when the first fails. The second takes Swashbuckle and `Microsoft.OpenApi` at the package's floors,
so it has no version to move with .NET 11's. Renovate moves the island: `config:recommended`'s
`:ignoreModulesAndTests` skips `tests/` for every manager but NuGet, so it reads `tests/Compat/Directory.Packages.props`
and `tests/Compat/global.json` like the root's, and titles their updates `build(deps)` (`renovate.json`'s compatibility
island rule):

- **At each servicing release of .NET 11** (Microsoft's patch day), the ".NET servicing" group moves the island's
  .NET 11 packages (`Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.SqlServer`,
  `Microsoft.AspNetCore.Mvc.NewtonsoftJson`, `Microsoft.AspNetCore.OpenApi`, `Microsoft.AspNetCore.TestHost`,
  `Microsoft.AspNetCore.SignalR.Protocols.MessagePack`, `Microsoft.AspNetCore.SignalR.Client`,
  `Npgsql.EntityFrameworkCore.PostgreSQL`) to their new patch: in the root's pull request when the root moves too,
  `fix(deps)` then, in a `build(deps)` one of its own otherwise. `compat (.NET 11)` does not run on a pull request, so
  such an update merges on the other jobs and is checked on `main`. Npgsql's provider takes EF Core `[11.0.0, 12.0.0)`,
  so EF Core's two packages move without it, and Npgsql's provider when Npgsql publishes its own patch; its release
  candidates pinned EF Core's exact build, which held the island on mixed release candidates until the general
  availability. `tests/Compat/global.json` needs no change: `"version": "11.0.100"` with `"rollForward":
  "latestFeature"` and `"allowPrerelease": false` lets `setup-dotnet` install the latest 11.0 SDK by itself; Renovate
  moves its `version` with the root's.
- **When an advisory names one of the island's packages**, the island's restore fails (NuGetAudit, its warnings errors
  as everywhere), on `main` and before the next preview or stable release, which it blocks; GitHub raises no alert, the
  island being out of its graph. Move the package to its fixed patch.
- **Since .NET 11 shipped** (2026-11-10), the island runs its SDK and its `11.0.0` packages, and `compat (.NET 11)`
  blocks previews as it blocks stable releases (`compat-blocks: true` on `preview.yml`'s `heavy` job). It stays out of
  the required status checks and off pull requests, and informs only on `main`
  ([ADR-0013](adr/0013-run-a-targeted-pull-request-ci-and-the-heavy-jobs-before-a-release.md)).
- **When .NET 12 previews arrive**, moving the island to the next major, or adding a second one, is a decision of its
  own. Renaming the job changes the name of its check, which no ruleset requires.
- **AutoFixture, Bogus and FsCheck move with the root `Directory.Packages.props`**, where their pins are the test-data
  packages' dependency floors: the island references them directly at those floors, so a root pin left behind here
  fails the island's restore (NU1605, a downgrade), as FsCheck 3.5.0 did the release of 2026-10-29. Renovate moves both
  pins in one pull request, since they share a version; a floor raised by hand moves the island's in the same change.
- **`librdkafka.redist` moves with `Confluent.SchemaRegistry.Serdes.Json`**, in the island as in the repository's
  `Directory.Packages.props`, where `renovate.json`'s Confluent group moves them together: the island and the unit suite's
  `tests/AdCodicem.ValueObjects.UnitTests.Serialization` reference the Kafka client's native library only to leave it
  out of their output, and `Confluent.Kafka` asks for its own version of it or later, so a pin left behind fails the
  restore (NU1605).

Two services walk the repository rather than the solution, and do see it. CodeQL (`codeql.yml`, build mode `none`)
reads every C# file, the island's included, without restoring anything. GitHub's automatic dependency submission
restores every project file from the root and fails on the first restore that fails: on the .NET 10 SDK each of the
island's project files left itself empty, being unable to target `net11.0`, so that restore succeeded with nothing to
submit. Since the root moved to SDK 11 the island's projects target `net11.0` there too, and their restore needs the
packed packages of `artifacts/packages`, which the submission does not have: check the dependency graph's submission
after the first push to `main`, and watch both after a change to one of them.
