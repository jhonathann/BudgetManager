# Development Workflow

## Requirements

- .NET 10 SDK (`global.json` accepts any 10.0 feature band from 10.0.100 up)
- Git, and the GitHub CLI (`gh`) for pull requests

## Everyday commands

```sh
dotnet build                 # build everything (warnings fail the build)
dotnet test                  # run all tests
dotnet format                # fix formatting and style
dotnet run --project src/BudgetManager.Api   # start the API (http://localhost:5117/health)
```

## Repository layout

```
src/
  BudgetManager.Domain/   pure business rules (budget, carry-over); no infrastructure
  BudgetManager.Api/      ASP.NET Core API
tests/
  BudgetManager.Domain.Tests/   unit tests
  BudgetManager.Api.Tests/      in-memory HTTP tests of the API
docs/                     vision, decisions, architecture
```

More projects (EF Core infrastructure, shared UI, web PWA, Android app) are added when the roadmap reaches them.

## Shared configuration

| File | Purpose |
| --- | --- |
| `Directory.Build.props` | Settings for every project: target framework, nullable, warnings as errors, analyzers |
| `Directory.Packages.props` | Every NuGet version, in one place (central package management) |
| `global.json` | SDK version, and opts `dotnet test` into Microsoft.Testing.Platform (needed by xUnit v3) |
| `.editorconfig` | Formatting and code style. `dotnet format` and the build enforce it |
| `.gitattributes` | LF line endings everywhere, so Windows and the Linux CI agree |

## Making a change (GitHub Flow)

1. `git switch main && git pull`
2. `git switch -c feat/short-description` (prefixes: `feat/`, `fix/`, `chore/`, `docs/`)
3. Commit with [Conventional Commits](https://www.conventionalcommits.org/): `feat(budget): add carry-over`
4. `git push -u origin HEAD`, then `gh pr create` (or open the PR on GitHub)
5. CI runs: formatting check, build, tests. The PR can't merge until it's green.
6. **Create a merge commit**. Every commit from the branch is kept, the merge commit is titled after the PR, and the branch is deleted.

## Rules on `main`

- Changes only through pull requests; direct pushes are rejected.
- The `build-and-test` check must pass.
- No force-pushes, no deleting `main`, merge commits only (squash and rebase are disabled).

## Automation

- **CI** (`.github/workflows/ci.yml`) runs on every PR and on `main`. Test results and coverage are
  uploaded as the `test-results` artifact of each run.
- **Dependabot** (`.github/dependabot.yml`) opens weekly grouped PRs for NuGet packages and actions.
  New major .NET versions are ignored; upgrading .NET is a deliberate decision.
