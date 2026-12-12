# .github — workflows, scripts, release mechanics

The runbook (one-time settings, routines, dependency updates) is `docs/maintaining.md`; the reasoning is ADR 0003
(stable track), 0009 (previews) and 0004 (supply chain). This file holds what an edit here must not break.

## Previews (`preview.yml`)

- Runs Mondays at 07:15 Europe/Paris and on dispatch from `main`; the `nuget` environment deploys from `main` only.
- `scripts/preview-gate.sh` decides `publish`, `repair` or `none` against the version nuget.org has from the nearest
  commit, and fails the run rather than guess when a lookup fails. All thirty-two packages go out at one version, or
  none. Its `abandoned` list names the partial previews no run can repair, never a base: `0.3.0-preview.403`, pushed
  for `Abstractions` alone by the release trains' last preview (ADR 0014). Add one only for such a version.
- The version: `scripts/next-version.mjs` runs semantic-release's commit analyzer with `.releaserc.json`, without a
  token, and suffixes `-preview.<commits since the last stable tag>` (`0.3.0-preview.172` leads to `0.3.0`; with no
  commit that releases anything, the next patch). It needs `fetch-depth: 0`.
- MinVer receives it through `MINVERVERSIONOVERRIDE`. An empty override silently falls back to MinVer's own version,
  which `scripts/verify-packages.sh` refuses (only `X.Y.Z-preview.N` passes unless `ALLOW_ANY_VERSION=true`).
- `scripts/verify-packages.sh` also refuses a package whose README does not open with `# <id>` or keeps a
  `{{placeholder}}` of `src/PackageReadme.md`, which `_WritePackageReadme` (`src/Directory.Build.targets`) fills with
  the package's id and description: nuget.org shows a package's README instead of its description, never both.
- Order: the `suites` job runs every family's project of the unit suite, then the generator and RDG suites, on that
  exact commit; a job of its own packs `src/`; `heavy.yml` runs on that commit too, its compat job installing the
  packed set by the artifact's id; the `publish` job, which needs all of them, rechecks the set (`verify-packages.sh`)
  and nuget.org (`preview-gate.sh --recheck`) before logging in, so re-running an old run cannot publish a stale
  version, attests, then pushes.
- `scripts/push-packages.sh` pushes dependencies first and only what nuget.org lacks, in up to three passes, then waits
  until nuget.org lists every package. A push stopped midway is completed by those passes, by **Re-run failed jobs**, or
  by the next run (`repair`).
- Every run that decides, publishing or not, redeploys the site (`website/CLAUDE.md`); a run in which a job failed
  deploys nothing.

## Stable releases (`release.yml`)

- `heavy.yml` runs on the dispatched commit and the packages the `pack` job uploaded, compat blocking
  (`compat-blocks: true`), and the `release` job needs it: it may run without it only on a dry run or when nothing was
  packed, the two cases that skip it. The `nuget-stable` reviewer is asked once it has passed.
- Dispatch `preview.yml` first and start the release once that run is green: the `was it previewed` job
  (`preview-gate.sh --report`) only warns, never blocks, when the release ships package inputs no nuget.org version
  carries.
- The `pack` job holds no credential: it computes the version with `next-version.mjs`, packs `src/` through
  `scripts/release-pack.sh` and freezes the documentation through `scripts/docs-snapshot.sh`. Once the `nuget-stable`
  reviewer approves, the `publish` job checks those files against the digests the pack job output, and semantic-release
  refuses to go on unless its version is the one packed, writes `CHANGELOG.md`, commits it with the snapshot, tags,
  pushes through `push-packages.sh`, and the site is redeployed. No build code runs beside the NuGet key, the App token
  or the OIDC token.
- MinVer and semantic-release read the same `v*` tags; `MINVERVERSIONOVERRIDE` hands MinVer the stable version.
- `CHANGELOG.md` opens with its title, which ends with the line `<!-- Releases are prepended below this line. -->`,
  every release below it. `.releaserc.json`'s `changelogTitle` is that title, verbatim: `@semantic-release/changelog`
  keeps a title on top only when the file starts with it, and otherwise writes the title, the notes, then the whole
  file. Change the title and the option together; `scripts/release-config.test.mjs` holds them equal.
- GitHub refuses a release body above 125,000 characters, and the notes grow with the range (about 160 characters a
  commit): `releaseBodyTemplate` cuts them at the last line below 100,000 characters and links `CHANGELOG.md` at the
  tag, which holds them whole.
- `package.json` overrides the `split2` of git-log-parser, through which semantic-release lists a range's commits
  (`lib/git.js`, `getCommits`), with 4.x: split2 1.0.0, the one git-log-parser asks for (`~1.0.0`), splits each read of
  `git log`'s output alone, so a record separator two reads cut joined two commits into one and semantic-release lost
  the second, without a word, more often the longer the range and the busier the runner. Keep the override while
  git-log-parser asks for 1.0.0; `release-config.test.mjs` cuts a separator between two writes of a `git` it puts
  alone on `PATH`. `next-version.mjs` reads `git log -z` itself.
- `release tooling` runs every `scripts/*.test.mjs` through a quoted glob, `node --test '.github/scripts/*.test.mjs'`,
  never a directory argument, which fails from Node 21 on ("Cannot find module"): a new script's tests need no step.
- The GitHub Release links every package to nuget.org from `RELEASE_PACKAGE_IDS`, which the pack job evaluates with
  `scripts/package-ids.sh` and passes in semantic-release's starting environment: the body renders from it, so a prepare
  step cannot feed it. `release-pack.sh` fails before any push when the packed set differs from it.
- `attest provenance` signs the packages and every assembly inside them with a Sigstore SLSA provenance attestation.
  nuget.org re-signs each `.nupkg`, so its digest changes, but leaves the assemblies as packed, which therefore verify
  (`SECURITY.md`). `preview.yml` attests the same subjects before its push.
- The `pack` job also writes a CycloneDX SBOM per package (`scripts/package-sboms.sh`, the `cyclonedx` local tool of
  `.config/dotnet-tools.json`) into `artifacts/sbom/`, an artifact and a digest of their own beside the packages, so
  that `verify-packages.sh` and every `*.nupkg` glob still see packages alone; semantic-release attaches them
  (`.releaserc.json`'s `assets`) and `attest provenance` attests them with the packages. The tool names a project
  reference at `1.0.0`, MinVer not having run: the script writes the release version in its place and fails when
  another version of an AdCodicem.ValueObjects package is left. `ci.yml`'s `build` job runs it on every pull request,
  and fails when the SBOMs are not one per package. Previews carry none (no GitHub Release).
- Releases are immutable on this repository, so semantic-release creates a draft (`draftRelease`) and
  `attest provenance` publishes it once the bundle is attached; never publish the draft by hand.
- `release.yml`'s `complete` input (a tag) skips every job but `resume`, `attest provenance` and `publish
  documentation`, which attest and publish that tag's draft from its own assets: the way back from a release that failed
  after semantic-release's publish step, which neither a re-run nor a new dispatch reaches (`docs/maintaining.md`).
- `@semantic-release/github` comments on no pull request or issue (`successCommentCondition` and
  `failCommentCondition` false): its success step reads
  every pull request a released commit came from, GitHub answers 422 for one with too many files changed (#227), and
  the failure, after the push and the draft, skips `attest provenance` and the documentation (the 0.3.0 release).
- `v0.1.0` is a baseline tag placed by hand, not a release (no `0.1.0` package exists): semantic-release ignores
  prerelease tags on a stable branch and would otherwise have started at `1.0.0`.

## Package inputs and shipped dependencies

- `scripts/preview-gate.sh`'s `inputs` lists what changes a package: `src/` (the solution filter and the package
  READMEs included; `src/**/AnalyzerReleases.*.md` and `src/**/CLAUDE.md` excluded), `icon.png`, the root
  `Directory.Build.*` files, `global.json`, `nuget.config`, `.gitattributes`, `scripts/release-pack.sh`, and
  `Directory.Packages.props`: any change outside its `<PackageVersion>` elements, and the `<PackageVersion>` of any
  package in the restore graph of `src/`, build-time ones included (MinVer, PolySharp, Roslyn). That is wider
  than `shipped-dependencies`, so a `build(deps)` bump of MinVer still publishes a preview. Add anything else that
  changes a package's bytes or metadata, or it never reaches a preview.
- `shipped-dependencies` must match the packed nuspecs, and the root `renovate.json`'s packageRule whose description
  starts with "Shipped" must name the same IDs: `ci.yml` (`scripts/shipped-dependencies-check.sh`) fails on a nuspec
  dependency the list lacks, a line matching nothing, or a difference between the two. Renovate titles an update of a
  listed package `fix(deps):`, every other `build(deps):`; a major of a shipped package that breaks consumers is
  retitled `fix(deps)!:` by hand before it merges. Every pull request is squash-merged, its title the commit
  semantic-release reads.
- Never give a `renovate.json` group a `semanticCommitType`: Renovate titles a pull request with the highest type among
  its updates (`fix` over `build`), so a group is `fix(deps)` exactly when it moves a shipped package, and a type set on
  the group titles its test-only updates `fix(deps)` too, a release for nothing. The island rule (`tests/Compat/**`,
  after "Shipped") titles the compatibility island's pins `build(deps)`, shipped names included: Renovate's NuGet
  manager reads `tests/`, which `:ignoreModulesAndTests` skips for every other manager.
- A Renovate vulnerability update pinning a transitive dependency the list does not name yet opens as `build(deps)` and
  fails `build`, so `build and test`. Push the line to the list and to `renovate.json`'s "Shipped" rule on its branch,
  then retitle it `fix(deps): …`: Renovate titled it from the base branch's configuration. Never land the line in a pull
  request of its own: nothing on `main` ships that ID yet, so the check fails there too.
- `renovate.json`'s ".NET servicing" group moves ASP.NET Core, EF Core, the `Microsoft.Extensions.*` packages and
  Npgsql's provider together, so that an update needing a later `Microsoft.Extensions.Options` or
  `Microsoft.Extensions.DependencyInjection.Abstractions` (transitive pins) brings them along instead of failing with
  NU1109. Keep a family that must move together in one group: a partial bump fails the restore (NU1608, #189).
- The majors of the frameworks and of the libraries the packages are built on are disabled in `renovate.json`
  (ADR 0010), and the Roslyn minors too: never re-enable one to take an update; move it as a decision.
- `renovate.json`'s `constraints.npm` (`^11`) keeps Renovate's npm off 12, whose `allow-remote=none` default refuses
  the registry tarball of `npm` (a dependency of `@semantic-release/npm`, with bundled dependencies) while it rebuilds
  the root `package-lock.json` (EALLOWREMOTE), so lock file maintenance failed there. Lift it once an npm 12 rebuilds
  that lock: `npm install --package-lock-only` in a copy of the root without it.

## Workflows

- Pin every third-party action to a commit SHA with the release as a same-line comment
  (`uses: actions/checkout@3d3c42e… # v7.0.1`): Renovate derives the version from the comment, and the "require actions
  pinned to a full-length commit SHA" policy refuses a tag. Every workflow starts from `permissions: {}`, each job
  granting what it needs, and every checkout that pushes nothing sets `persist-credentials: false` (zizmor).
- `workflows/actions.lock` locks every action a workflow uses, those of third-party composite actions included, and
  `lint.yml`'s `workflows` job fails when it is stale. Regenerate it after any `uses:` change with
  `gh actions-lock --no-narrow` (extension `github/gh-actions-lock`): without `--no-narrow` the tool rewrites every SHA
  pin into a tag, which the policy above refuses. Never edit the file by hand; a Renovate pull request that leaves it
  stale stays red until someone runs the command.
- The runner checks every action a job runs against its workflow's entry in the lockfile, the repository's "Require
  lockfile" setting off or not, and the tool cannot fill that entry for the actions a `./` action uses: keep
  `./.github/actions/build-site` to `run:` steps, its callers setting up .NET and Node (the `$/` form the tool offers,
  actionlint 1.7.12 rejects). An action used inside it failed every deployment of the site from #277 on, `ci.yml`
  passing only because it uses the same actions itself. Never pass `--ignore-local-actions`, which reports that as a
  warning.
- `codecov/codecov-action`, `ossf/scorecard-action` and `github/codeql-action` publish annotated tags: re-pin with
  `git ls-remote <repo> 'refs/tags/vX.Y.Z^{}'`. Without `^{}` you get the tag object's SHA, which GitHub refuses.
- A local reusable workflow (`./.github/workflows/deploy-docs.yml`) or action (`./.github/actions/build-site`) stays
  unpinned: GitHub rejects `@ref` on either.
- actionlint is a downloaded binary, not an action: bump `ACTIONLINT_VERSION` and `ACTIONLINT_SHA256` together in
  `lint.yml`'s `workflows` job, the digest taken from the release's checksums file; Renovate never updates it (no
  `# renovate:` comment, since it would move the version without the digest). `zizmor.yml` disables one audit, with
  its reason: fix any other finding rather than silence it.
  `actionlint.yaml` silences `queue: max`, which actionlint does not know yet, in `deploy-docs.yml` and `preview.yml`.
- Trusted Publishing is keyed on a workflow file and an environment (`preview.yml` with `nuget`, `release.yml` with
  `nuget-stable`): change the nuget.org policy before renaming either file or moving its publish job.
- Required checks are job names: `build and test` (`ci.yml`), `pr-title`, `workflows` and `pre-commit` (`lint.yml`),
  and `CodeQL`, the code scanning check of `codeql.yml`. Two rulesets require them: `main`, for everyone, not strict,
  and `main-human-gates`, strict (branch up to date), which the Renovate and release Apps are exempt from. Never rename
  a job without updating both. No job of `heavy.yml` is one, nor ever becomes one (ADR 0013).
- `lint.yml` runs on `edited` too, so that a retitled pull request is checked again: `pr-title` holds the title to a
  Conventional Commit, since the squash commit takes it.
- Every run of `ci.yml`, a pull request's as a push's, runs every job (ADR 0016): no plan, no path rule, no label. A
  job that only some changes need still runs on all of them; never add a path filter or an `if` on the files changed.
- `build and test` is `ci.yml`'s `gate` job, an aggregator (ADR 0013, 0016): `if: always()` and `needs` on
  `families`, `format`, `unit` (a matrix over the families, `unit (<family>)` restoring, building and testing that
  family's project of the unit suite alone; `needs` reads the matrix as one job), `build` (every project of the
  solution but the unit suite's, through a solution filter in the runner's temporary folder, then the generator and
  RDG suites, the compiled model, the pack and their checks), `release-tooling`, `heavy`, `dco` (every commit of a pull
  request signed off, GitHub Apps' aside) and `dependency-review` (`dependency-review-config.yml`), failing unless each
  succeeded, `heavy` aside on a push, which skips it. It counts its `needs` and fails when they are not eight: change the
  count with the list. Never give it an `if` that can skip it, or let it pass a job that failed, was cancelled or was
  skipped: a required check that is skipped reads as a success.
- `preview.yml` and `release.yml` never call `ci.yml`: they run every suite whole, the integration suite through
  `heavy.yml` and the others in their `suites` job, the unit suite as each family's project from the table's `tests` in
  turn, its step failing once all have run when any failed.
- Every run first checks `ci-families.json` against the repository, without a build
  (`scripts/ci-families-check.sh`, the `families` job): every project under `src/` in exactly one family; every
  family's `tests` a project of the unit suite, and every `tests/AdCodicem.ValueObjects.UnitTests*/` project one
  family's; every tracked project but `tests/Compat/`'s in `AdCodicem.ValueObjects.slnx`, which `build` builds; every
  `Compile` item of `tests/UnitTests.props` or of a unit project's `.csproj`, whatever its `Link`, matching a file; no
  source taken from another project's folder holding a `[Fact]`, a `[Theory]` or a `ValueObjectContract<…>` class,
  since its tests would run in two projects, but `RuntimeClosingTests.cs` and `DescriptorTests.Registered.cs`, which
  every project runs over its own family; and `codecov.yml`'s flags as `ci-families-check.sh --codecov-flags` prints
  them. It then hands the matrices the families, the projects `build` builds and the Codecov flags.
- The `coverage` matrix job, which the gate does not need, downloads the `coverage-*` artifacts
  (`coverage-unit-<family>`, `coverage-build`) and uploads one flag each: every unit report of the run under each
  family, so that the lines of a family's packages another family's tests reach still count, and the
  generator and RDG reports under their own. One flag per upload: Codecov drops a carried-forward upload whole when
  an upload sharing any of its flags arrives, so an upload carrying several flags would lose the other families' lines
  on the next commit.
- `scripts/coverage-modules.sh <report> <family>` fails each `unit (<family>)` job whose report misses a package of its
  family, or covers no line of one, the generator and the code fix aside: `build` holds those two to the generator
  suite's report with `--generator`.
- A job that must block a merge goes into the `gate` job's `needs`, never into the rulesets: a check per job
  would touch the ruleset at every rename (ADR 0013, Rejected).
- `heavy.yml` holds `native AOT`, `integration tests` (with `compiled-model.sh jit`, the SQL Server round trip; the
  suite and the round trip on EF Core 10, then on EF Core 11) and `compat (.NET 11)`. It runs by itself on every push to
  `main` and on dispatch, and is called by `ci.yml` on every pull request with `skip-compat: true`, and by `preview.yml`
  and `release.yml` before their publish job. `ci.yml` never calls it on a push: heavy.yml's own push run is the one main gets.
- `skip-compat` skips every step of compat, never the job, which stays green (see below). It is negative because a
  push and a dispatch leave `inputs` empty, and an empty input compares equal to `false` in an expression: an input
  `compat` defaulting to true would read false on main and skip compat there.
- `heavy.yml`'s jobs set their concurrency each, `heavy-<github.ref on a push, the run's id otherwise>-<job>`, so that
  a push to `main` cancels only an older push's heavy jobs: in a called workflow `github.workflow` is the caller's name,
  and a workflow-level group could match the caller's.
- compat only informs unless the caller passes `compat-blocks: true`: `release.yml` and `preview.yml` do
  (`docs/maintaining.md`). Informing, the install of the island's SDK and its test steps take
  `continue-on-error`, each test step has a time limit below the job's, and a warning says it failed, so the job stays
  green: how a caller reads a job that fails under job-level `continue-on-error` is not documented. With no
  `packages-artifact-id`, it packs the commit under test itself; a caller's packages come by the artifact's id, never
  by name, and never with an empty id, which downloads every artifact of the run.
- Every job of `heavy.yml` runs, its conditions on its steps: a called job skipped by its own `if` can skip the
  caller's jobs that need the call even when the rest succeeded (a GitHub bug), and `preview.yml` would publish
  nothing. `preview.yml`'s `publish` and `release.yml`'s `release` jobs check `needs.heavy.result` explicitly.
- A run's artifacts share one namespace with the workflows it calls: `ci.yml`'s `coverage-unit-<family>` and
  `test-results-unit-<family>` (one per `unit` job), `coverage-build`, `test-results` and `packages`, `heavy.yml`'s
  `native-aot`, `integration-test-results` and `compat-test-results`, uploaded with
  `overwrite: true` for **Re-run all jobs**. Another job's name used twice fails the second upload, so a matrix job's
  names carry its family; the `coverage` job downloads `coverage-*` by pattern, a prefix no other artifact takes.
- No workflow but `ci.yml` names a job `build and test` (`preview.yml` and `release.yml` run theirs as `suites`): a
  ruleset matches a check by its name, and GitHub advises job names unique across workflows.
- After a red `unit (<family>)`, `build` or `heavy` job, **Re-run failed jobs** re-runs `build and test` with it; after
  a cancelled run, re-run all jobs or push again. A re-run of a green run keeps the previous `build and test` until the
  jobs it needs end.
- `scripts/ecmascript-patterns.mjs`, run by `ci.yml`'s `unit (text)` job, holds the Blazor package's pattern table
  (`Forms/EcmaScriptPatterns.json` of `tests/AdCodicem.ValueObjects.UnitTests.Text`) to Node's v-flag engine, as
  `EcmaScriptPatternTests` holds it to .NET: change both together.
- `deploy-docs.yml` is `workflow_call` only, called by `preview.yml` and `release.yml`: redeploy the site by dispatching
  `preview.yml`.
