# tests/Compat — the .NET compatibility island

The thirty-two packages exactly as packed, installed from `artifacts/packages` at one fresh version into `net11.0`
applications on .NET 11. It checks the packages, not the code. Runbook:
`docs/maintaining.md`, "The .NET compatibility island".

```bash
# From the repository root: pack at a fresh version, since NuGet reuses whatever ~/.nuget/packages holds at a version it has seen
v=0.0.0-compat.$(date +%s)
MINVERVERSIONOVERRIDE=$v dotnet pack src/AdCodicem.ValueObjects.Packages.slnf -c Release -o artifacts/packages
# Then from this folder
cd tests/Compat && dotnet test --project AdCodicem.ValueObjects.CompatTests.csproj -p:AdCodicemVersion=$v
# Without Docker, add --filter-not-trait "Requires=Docker": the container tests fail rather than skip
dotnet test --project Swashbuckle/AdCodicem.ValueObjects.CompatTests.Swashbuckle.csproj -p:AdCodicemVersion=$v   # no Docker
```

- Invisible to the root tooling: its own `global.json` (SDK 11.0.100, `rollForward: latestFeature` and no prerelease,
  so CI and a laptop take the latest 11.0 SDK), `Directory.Build.props`, `Directory.Build.targets`,
  `Directory.Packages.props` and `nuget.config`, in no solution. The root build and coverage never see it; `ci.yml`'s
  format job (`dotnet format whitespace . --folder`) checks its `.cs` files against the root `.editorconfig`. Run it
  from this folder, so that its own `global.json` selects the SDK.
- Renovate sees it: `:ignoreModulesAndTests` skips `tests/` for every manager but NuGet. `renovate.json`'s island rule
  titles its updates `build(deps)`, the packages the "Shipped" rule names included, since nothing here ships; a pin
  equal to the root's moves in the root's pull request, `fix(deps)` when the root's update ships.
- Tools that walk the repository do see it: CodeQL reads its sources (build mode `none`), and GitHub's dependency
  submission restores it from the root, which is why its project files leave themselves empty on an SDK that cannot
  target `net11.0`. The root now pins SDK 11, which can: watch the submission (`docs/maintaining.md`).
- Transitive pinning is off, so the packages' dependency floors meet the next major as an application's would.
- Its .NET 11 packages move with Renovate's ".NET servicing" group at each servicing release; the SDK follows by itself.
  Npgsql's provider takes EF Core `[11.0.0, 12.0.0)`, so EF Core's patches need no Npgsql release; the release
  candidates were pinned exactly.
- AutoFixture, Bogus and FsCheck are pinned at the test-data packages' floors, the root `Directory.Packages.props` pins:
  keep both equal, or the restore fails with NU1605. Renovate moves them in one pull request, since they share a
  version; a floor raised by hand moves here in the same change. So does the `xunit.v3` family:
  `AdCodicem.ValueObjects.Testing` takes its exact version (NU1608 otherwise).
- A behaviour change that updates the unit suite updates the island's test in the same pull request, since no pull
  request runs the island and the next preview fails on it: a package's own change (`TryApplyTo` stopping at the first
  failed operation, which `NewtonsoftMvcTests` missed until the preview), or a root bump of a library a package depends
  on, which reaches the island through that package's floor (HotChocolate 16.7 moved a refused variable's path to
  `extensions.inputPath`, which `GraphQLTests` missed until the move to .NET 11's release).
- `Swashbuckle/` is a second project, excluded from the main one's sources (`DefaultItemExcludes`): Swashbuckle 10 fails
  on the `Microsoft.OpenApi` 3 that `Microsoft.AspNetCore.OpenApi` 11 brings. `compat (.NET 11)` runs both, against the
  packages `heavy.yml`'s caller packed or, on `main` and on dispatch, the ones the job packs itself; documents are
  awaited with a timeout.
- This is the only place JSON Patch 11, MVC 11 and Components 11 run, and the only place EF Core 11 meets the packages
  as packed, at their dependency floors (the unit, integration and compiled-model runs on EF Core 11 build from
  source), so it is where a member removed or an `Internal` type changed upstream shows. It pins the .NET 11 side of the DataAnnotations hosts (`{Attribute}_Error`
  keys, an attribute's exception propagated, the member alone as display name) and of Blazor (messages read off the
  `EditContext`, never the markup; `ValidateAsync()`).
- MessagePack's analyzer and protobuf-net's generator run in the SDK 11 compiler here: the island has its own
  `MessagePackAssumedFormattable` list and its own `PBN9001` suppression.
- Its MongoDB tests run `mongo:7.0`, as the integration suite's do: MongoDB 8.x does not start on the runners' Linux
  kernel (SERVER-121912, `tests/AdCodicem.ValueObjects.IntegrationTests/CLAUDE.md`).
- Its MongoDB tests go through one static, strict registration first, as the suites' do (the driver's registry is
  process-wide). `librdkafka.redist` is referenced with `ExcludeAssets="native;build"`: Confluent's serdes never load the
  Kafka client's native library.
- The namespace rule of the root `CLAUDE.md` holds here too: `AdCodicem.ValueObjects.CompatTests` is an
  `AdCodicem.ValueObjects.*` namespace.
- `compat (.NET 11)` is a job of `heavy.yml`, not a required check, and never becomes one (ADR 0013). It gates every
  preview and stable release (`compat-blocks: true`); on `main` and on dispatch it only informs. It never runs on a
  pull request (`skip-compat`, ADR 0016): dispatch `heavy.yml` on the branch to run it before the merge. No coverage
  measures it.
