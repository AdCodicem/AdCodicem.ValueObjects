## What changed

<!-- One or two sentences: the diff says how, say why. -->

## Checklist

- [ ] The unit projects of the families you changed (`dotnet test --project tests/<tests>`, each family's `tests` in
      `.github/ci-families.json`) and `dotnet test --project tests/AdCodicem.ValueObjects.GeneratorTests` pass (the
      integration suite needs Docker).
- [ ] Codecov's patch check holds, under the rule in `docs/adr/0006-coverage-is-a-signal-not-a-goal.md`: what stays
      uncovered is a defensive branch, a compiler branch or a private member no input reaches, and the pull request says so.
- [ ] A change to the surface a consumer writes against — an option on `[ValueObject<T>]` or `[EntityId]`, a hook
      interface, a diagnostic, an error code, an extension method — is reflected in `README.md` and the matching page
      under `website/docs/`, and noted for the agent skill in AdCodicem/skills (`plugins/dotnet/skills/value-objects/`).
- [ ] A new diagnostic is listed in `AnalyzerReleases.Unshipped.md`, or RS2008 fails the build.
- [ ] A benchmark claim in the documentation still matches a run, or it was updated.
- [ ] The pull request holds 100 commits or fewer (`git rev-list --count origin/main..HEAD`): GitHub rebases no more,
      and *Rebase and merge* is how its commits reach the changelog.
