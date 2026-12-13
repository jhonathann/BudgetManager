# BudgetManager: working agreement

A family budgeting app: ASP.NET Core API, EF Core, PostgreSQL, Blazor (WASM PWA + MAUI Android).
Read `docs/README.md` first. Decisions live in `docs/decisions.md`, and the schema in `docs/data-model.md`.

## Rules

- **Public repo.** Never commit real financial data, names, account details or secrets. Test data is
  made up. Spreadsheets, `.csv` files and `docs/private/` are gitignored and must stay that way.
- **.NET 10 (LTS).** Don't move to a newer major .NET version without a recorded decision.
- **Money** is `decimal` / `numeric(14,2)`. Derived values are calculated, never stored.
- **Code structure (D25):** layers × features; thin endpoints with typed results; the API and admin tool
  never use EF Core; HTTP contracts live in `BudgetManager.Contracts` and never carry entities; no
  abstraction without a second use. The architecture tests enforce the mechanical part.
- **Screens are in Spanish** (MudBlazor, tested with bUnit); code, docs and commits stay in English (D28).
- **Pinned dependencies (D22, D26):** workflow actions use `owner/action@<commit SHA> # vX.Y.Z`, images a
  `@sha256:` digest; `scripts/check-pins.sh` enforces it in CI.
- **Docs follow decisions.** When a decision changes, update `docs/decisions.md` (and the affected doc)
  in the same pull request.

## Workflow (every change)

0. **Work comes from an issue.** Pick it from the current phase's milestone; create one if it's missing.
   Keep PRs small: one thin, reviewable slice (e.g. "category tree: API + tests", then "…: UI").
1. Branch from an up-to-date `main`: `feat/`, `fix/`, `chore/` or `docs/` prefix. Never commit to `main`;
   the ruleset rejects it anyway.
2. Implement with tests. Run `dotnet format`, `dotnet build` and `./scripts/coverage.sh`; all must pass,
   and coverage must stay at 100% (D19). If Domain code changed, also run mutation testing
   (`cd tests/BudgetManager.Domain.Tests && dotnet stryker`) and report surviving mutants as findings
   (step 3); don't add tests for them before the user decides.
3. **Review before the PR.** Run the `code-reviewer`, `security-performance-reviewer` and `design-reviewer`
   agents in parallel on the branch, then present every finding (severity, location, scenario,
   recommendation) in one table.
   - **The user decides** blockers and majors, and any finding that needs a decision (a design choice, a
     trade-off, a repo or settings change) or changes the app's behaviour (responses, status codes, data,
     what users see). Wait for their answer before changing those.
   - **Minors and nits that need no decision and don't change behaviour** (tests, docs, comments,
     refactors, tighter checks) get the recommended fix without waiting; say what was done.
   - Findings left unfixed go in the PR with the reason. Surviving mutants are findings too.
   - **Docs-only PRs** skip the review agents. Docs-only means every changed file is under `docs/` or is `README.md` (D22).
     Changes to `CLAUDE.md`, `.claude/` or `.github/` are always reviewed.
4. Commit with Conventional Commits (`feat(budget): …`), push, and open a PR using the template. The PR
   title follows Conventional Commits too: it becomes the merge commit (the `pr-title` check enforces it).
   Include the **Review** section with the agents' results, and `Closes #<issue>`.
5. The required checks must pass (`build-and-test`, CodeQL and `pr-title`; the list is in
   `docs/development.md`, "Rules on `main`"). The user merges with a merge commit.

**Dependabot PRs** (D22): patch and minor updates are merged once CI is green, except the developer tools
in `.config/dotnet-tools.json` (they run on developer machines), whose release notes get a look first.
Major updates need a recorded decision first.

## Commands

```sh
dotnet build
dotnet test
dotnet format
dotnet run --project src/BudgetManager.Api
./scripts/coverage.sh                                   # tests + 100% coverage gate
cd tests/BudgetManager.Domain.Tests && dotnet stryker   # mutation testing (Domain)
```
