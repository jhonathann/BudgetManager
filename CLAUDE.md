# BudgetManager: working agreement

A family budgeting app: ASP.NET Core API, EF Core, PostgreSQL, Blazor (WASM PWA + MAUI Android).
Read `docs/README.md` first. Decisions live in `docs/decisions.md`, and the schema in `docs/data-model.md`.

## Rules

- **Public repo.** Never commit real financial data, names, account details or secrets. Test data is
  made up. Spreadsheets, `.csv` files and `docs/private/` are gitignored and must stay that way.
- **.NET 10 (LTS).** Don't move to a newer major .NET version without a recorded decision.
- **Money** is `decimal` / `numeric(14,2)`. Derived values are calculated, never stored.
- **Docs follow decisions.** When a decision changes, update `docs/decisions.md` (and the affected doc)
  in the same pull request.

## Workflow (every change)

1. Branch from an up-to-date `main`: `feat/`, `fix/`, `chore/` or `docs/` prefix. Never commit to `main`;
   the ruleset rejects it anyway.
2. Implement with tests. Run `dotnet format`, `dotnet build` and `./scripts/coverage.sh`; all must pass,
   and coverage must stay at 100% (D19).
3. **Review before the PR.** Run the `code-reviewer` and `security-performance-reviewer` agents in
   parallel on the branch. **The user decides what gets fixed:** present every finding (severity,
   location, scenario, recommendation) and wait for their decision before changing anything. Findings
   left unfixed go in the PR with the reason.
4. Commit with Conventional Commits (`feat(budget): …`), push, and open a PR using the template.
   Include the **Review** section with the agents' results.
5. CI (`build-and-test`) and CodeQL must pass. The user merges with a merge commit.

## Commands

```sh
dotnet build
dotnet test
dotnet format
dotnet run --project src/BudgetManager.Api
```
