# AdCodicem.ValueObjects.IntegrationTests

Real servers through Testcontainers, and the sample API of `samples/` end to end. Needs Docker.

- It targets net10.0 and net11.0: EF Core 10, the packages' floor, and EF Core 11, whose versions the conditioned
  `Entity Framework Core 11` group of `Directory.Packages.props` sets (ASP.NET Core's test host included). The net11.0
  target leaves out the Dapper, MongoDB and Functions tests and their fixtures (`Compile Remove` in the `.csproj`),
  which reach no EF Core; a new test of those goes into that list. A test whose expectation EF Core 11 changes says why
  under `#if NET11_0_OR_GREATER` (EF Core 11 leaves the no-op casts out). `heavy.yml` runs one framework at a time
  (`--max-parallel-test-modules 1`), so that the SQL Server containers of both do not start together; each framework
  writes its own `integration.cobertura.xml`.
- Images: `postgres:17-alpine`, `mssql/server:2022-latest`, `mssql/server:2025-latest` (`SqlServer2025Fixture`, the only
  one that runs `REGEXP_LIKE`), `mongo:7.0`, Azurite, and `azure-functions/dotnet-isolated:4-dotnet-isolated10.0`, which
  exists for amd64 alone.
- `mongo:7.0`, not 8: every MongoDB 8.x refuses to start on a Linux kernel 6.19 or later (SERVER-121912), which GitHub's
  runners now run, so a job fails or passes by the runner it lands on. Move back to `mongo:8.0`, with
  `tests/Compat/MongoDbTests.cs` and the support table, once an 8.x starts there.
- SQL Server's images crash on a few starts in a hundred, more often when several containers start at once ("Failed to
  load LSA", microsoft/mssql-docker#974): `SqlServerFixture.StartAsync` replaces a container that exits while it starts
  (`ContainerNotRunningException`) by a new one, up to three starts, never restarting the crashed one. The island's
  `SqlServerFixture` (`tests/Compat/DatabaseTests.cs`) and the compiled model's `Program.cs` do the same. Remove the
  three once `2022-latest` and `2025-latest` carry the fix (SQL Server 2022 CU29, 2025 CU12).
- Assert column types against `information_schema` (`format_type` for a PostgreSQL array, whose element length only it
  shows), never against what EF Core says it mapped.
- `Domain/UnderlyingTypes.cs` is linked from the unit suite's core project, `tests/AdCodicem.ValueObjects.UnitTests`: a
  value object added there is stored through a real MongoDB too.
- MongoDB.Driver's registry is process-wide: every MongoDB test class goes through `MongoDbFixture`'s one static, strict
  registration (`ValueObjectBson.Register`, then `EntityIdBson.Register`) before it touches the driver.
- Azure Functions: the worker's protocol with the host is internal, so no host runs in process. This project builds
  `tests/Fixtures/AdCodicem.ValueObjects.Fixtures.Functions` without referencing its assembly, finds it through an
  `AssemblyMetadata`, and copies it into the host's image beside Azurite. Three hosts share one `FunctionsHostFixture`
  (a collection), and all but one disable their queue triggers (`AzureWebJobs.<name>.Disabled`), so that each message is
  read once.
- Assert on the host's statuses, the bodies and the package's own log lines, never on the host's wording, which a new
  image may change.
- `SqlServerCheckConstraintScriptTests` holds the SQL Server checks that need no server (the text, the script, names kept
  apart per schema, each name read back to its rule).
