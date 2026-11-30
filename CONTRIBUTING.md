# Contributing

Thanks for considering a contribution. This project follows GitHub Flow: `main` is always releasable, work
happens on short-lived branches, and changes land through pull requests.

The long-form version of this guide — repository layout, how the generator is structured, how to read generated
code while debugging — lives on the documentation site:
**[Contributing](https://adcodicem.github.io/AdCodicem.ValueObjects/contributing)**. This file is the short
path to a first pull request.

## Setup

```bash
git clone https://github.com/AdCodicem/AdCodicem.ValueObjects.git
cd AdCodicem.ValueObjects
dotnet build -c Release
dotnet test -c Release
```

The integration suite starts real PostgreSQL, SQL Server and MongoDB containers, and the Azure Functions host, through
[Testcontainers](https://dotnet.testcontainers.org/), so Docker must be running. Without it, run the three suites
that do not need it, the unit suite as one project per package family, which `.github/ci-families.json` names in each
family's `tests` (the loop reads it with [jq](https://jqlang.org/)):

```bash
for name in $(jq -r '.families[].tests' .github/ci-families.json); do
  dotnet test --project "tests/$name"
done
dotnet test --project tests/AdCodicem.ValueObjects.GeneratorTests
dotnet test --project tests/AdCodicem.ValueObjects.RdgTests
```

The core family's project is `tests/AdCodicem.ValueObjects.UnitTests`, every other family's
`tests/AdCodicem.ValueObjects.UnitTests.<Family>`. To run one family, or one test on the project that holds it:

```bash
dotnet test --project tests/AdCodicem.ValueObjects.UnitTests.Text
dotnet test --project tests/AdCodicem.ValueObjects.UnitTests.Text --filter-method "*The_name_of_the_test*"
```

`TreatWarningsAsErrors` is on repository-wide — a warning fails the build, including in your editor.

## What a change usually touches

A value object's rules are declared once and carried into JSON, the database, model binding and the OpenAPI
document. That means a change to the surface a consumer writes against — an option on `[ValueObject<T>]` or
`[EntityId]`, a hook interface, a diagnostic, an error code, an extension method — is rarely a one-file change:

- `README.md` and the matching page under `website/docs/`. `DocumentationSnippetTests` compiles every published C#
  snippet through the real generator.
- The agent skill, in the [AdCodicem/skills](https://github.com/AdCodicem/skills) marketplace
  (`plugins/dotnet/skills/value-objects/`): a pull request there once a release ships the change.
- `AnalyzerReleases.Unshipped.md` for a new diagnostic, or RS2008 fails the build.

The pull request template lists this as a checklist; it is there because these genuinely do drift apart.

## Pull request titles — Conventional Commits

A pull request is squash-merged, and its title becomes the one commit that lands on `main`. Version numbers and the
changelog are computed from that history, so the title must follow
[Conventional Commits](https://www.conventionalcommits.org/) (the `pr-title` check); the commits inside a branch may
be anything:

```
<type>[optional scope]: <description>
```

`feat` bumps the minor version, `fix` bumps the patch. `docs`, `refactor`, `test`, `chore` and `ci` trigger no
release on their own, with two exceptions that bump the patch because they change what ships inside every
package: `build(pack)` for the package metadata, and `docs(readme)` for the README, which is also each package's
page on nuget.org. A breaking change is marked with `!` after the type, or a `BREAKING CHANGE:` footer. It bumps
the minor while the version is 0.x, and the major from 1.0 on: before 1.0.0, a minor release may break, deprecate
or remove part of the public API, and only from 1.0.0 on does a breaking change wait for a major.

```
feat(generator): emit a span-based TryParse for numeric underlying types
fix(descriptor): keep the rule that rejected the value instead of not_parsable
build(pack): point packages at the documentation site
feat!: drop the implicit conversion to the underlying type
```

Renovate's pull requests follow the same rule: one that bumps a dependency the packages ship
(`.github/shipped-dependencies`) is titled `fix(deps):`, and every other one `build(deps):`, which releases nothing.
A major update of a shipped dependency that breaks consumers is retitled `fix(deps)!:` before it is merged.

The pre-commit hooks check file hygiene and secrets, and a commit-msg hook keeps your own commit messages
conventional. Install them once:

```bash
pip install pre-commit && pre-commit install
```

## Sign off your commits (DCO)

Every commit must certify the [Developer Certificate of Origin](https://developercertificate.org): that you wrote
it, or otherwise have the right to submit it under the project's license. Sign off with `-s`, which adds a
`Signed-off-by` line with your name and email:

```bash
git commit -s -m "fix: handle an empty input"
```

The `DCO` check fails a pull request with an unsigned commit. To sign off the commits of a branch already pushed:

```bash
git rebase --signoff origin/main
git push --force-with-lease
```

Commits made by the project's GitHub Apps (Renovate, the release App) are exempt; merges made in GitHub's interface
are signed off by GitHub.

## Pull requests

1. Branch from `main`.
2. Keep it focused — one logical change, and one Conventional Commit title that describes it.
3. Add or update tests. The four suites, the unit suite split into a project per package family, have distinct jobs,
   described in [Testing](https://adcodicem.github.io/AdCodicem.ValueObjects/docs/testing); a defect confined to the
   descriptor is invisible to the typed-path unit tests, so check which surface your change actually touches. Codecov
   reports on each pull request that runs the suites: 95 % of the lines it changes covered, the project's coverage down
   by half a point at most. That is a floor, and 100 % of the patch is the aim — but coverage is a signal, not a goal: a
   defensive branch no test reaches stays, a private member is covered through its callers or not at all, and code goes
   only when no input can reach it. The full rule is in [ADR-0006](docs/adr/0006-coverage-is-a-signal-not-a-goal.md).
4. Run `dotnet format whitespace . --folder` before pushing — CI checks it with `--verify-no-changes`, and the build
   holds the code to the style rules.
5. Open the PR and fill in the template.

Five checks must pass before a pull request merges, and the branch must be up to date with `main`: **build and test**
(`ci.yml`), which fails unless every job of the run succeeds, the DCO and dependency review jobs included;
**workflows** (`lint.yml`), which runs [actionlint](https://github.com/rhysd/actionlint) and
[zizmor](https://docs.zizmor.sh/) over every workflow, the ones that never run on a pull request included, and checks
that `.github/workflows/actions.lock` is current; **pr-title** (`lint.yml`), the title's Conventional Commit;
**pre-commit** (`lint.yml`), every hook of `.pre-commit-config.yaml` over every file; and **CodeQL** (`codeql.yml`),
which fails on a new alert of error or high severity. Every pull request runs the whole of `ci.yml`, whatever it
changes ([ADR-0016](docs/adr/0016-run-every-job-on-every-pull-request.md)), in about six minutes: the build, every
test suite, the compiled model, the pack and its checks, and two jobs of `heavy.yml`. **native AOT** publishes the
applications of `tests/NativeAot` with native AOT and fails on a trimming or AOT warning, the known ones of
protobuf-net's generated code and of Microsoft.AspNetCore.Components aside (each application's `aot-warnings.allowed`),
or on any difference between the native binary and the JIT; **integration tests** runs the integration suite. `ci.yml`
also builds the documentation site, in a job that is worth a look when red but does not block the merge.

The packages in a .NET 11 application, `heavy.yml`'s third job, run after the merge on `main` and before every
preview and stable release, never on a pull request.
`CLAUDE.md` has the command to run actionlint locally, and `tests/NativeAot/CLAUDE.md` those of the native AOT scripts,
which need clang and zlib.

Releases are cut manually by the maintainer from `main`, so a merged pull request publishes nothing by itself: if it
changes what ships in a package, the next weekly preview carries it, and the next stable release ships it.
