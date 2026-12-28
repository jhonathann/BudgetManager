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
2. Implement with tests. For each business rule, decided edge case or review fix, check that its test
   fails without it: revert only the production change (e.g. `git stash push -- src/…/File.cs`, then
   `git stash pop`, or edit the line), run the test, see it fail, restore. Then run `dotnet format`,
   `dotnet build` and `./scripts/coverage.sh`; all must pass, and coverage must stay at 100% (D19). If Domain
   code changed, also run mutation testing (`cd tests/BudgetManager.Domain.Tests && dotnet stryker`) and report
   surviving mutants as findings (step 3); don't add tests for them before the user decides.
3. **Review before the PR** (D18). **Docs-only PRs** (every changed file is under `docs/` or is `README.md`, D22;
   changes to `CLAUDE.md`, `.claude/` or `.github/` never count) skip the review agents: scan their diff yourself
   for real-looking data: names, amounts, account or card numbers, emails, phone numbers, addresses or server IPs, or pasted bank messages, and for secrets (D12), and say so in the PR.
   Two lighter tiers (D18), where "docs" means as for docs-only PRs (never `CLAUDE.md`, `.claude/` or `.github/`):
   - **Cosmetic PRs** (only the look): every changed file is `budget.css`, a `.css` file under
     `src/BudgetManager.Web/wwwroot/css`, a `.razor` file under `src/BudgetManager.Ui` whose C# doesn't change (not its
     `@code`, nor any `@` expression, event handler, binding, condition, loop or `@key` in its markup: only elements,
     classes, styles and look parameters such as `Variant`, `Size`, `Class` or `Typo`), `Shell/BudgetTheme.cs` with
     only theme values changed (colours, sizes, weights, and the names of fonts the app already bundles), their
     tests, or docs; nothing under an `Auth/`, `Updates/` or `Capture/` folder, nor `host.css`, nor anything that could hide,
     cover or move the update or error bars; no file added from outside (a font, an image, an icon set, a package);
     no address but a relative one inside the app, nor an SVG or HTML string given to a component (the three are
     defined in the security-relevant areas, below); nothing else in a security-relevant area; and nothing a screen
     shows, says, checks, links to or saves changes. They skip the review agents too: check the diff yourself against
     those limits, for text contrast of at least 4.5:1 (3:1 for a field's outline or an icon), for focus outlines and
     `aria-label`s kept, and for real-looking data and secrets as above, and write "Cosmetic: self-checked, no review
     agents" in the PR's Review section.
   - **Screen PRs** (what a screen does, not what the app trusts). Its two lists say what may be in one; anything not
     on them makes it a full-tier PR:
     - **Files:** `.razor` and `.cs` files under `src/BudgetManager.Ui`, but none under an `Auth/`, `Updates/` or `Capture/` folder
       and not `Shell/ApiClient.cs`, `Shell/UiServices.cs`, `Shell/Routes.razor`, `Shell/SiteAddress.cs` or
       `_Imports.razor`; `budget.css`; the `Branding/` SVGs and the PNGs rendered from them (`docs/development.md`, "The
       app's icon"); the `.cs` and `.razor` files of `tests/BudgetManager.Ui.Tests` outside its `Auth/`, `Updates/` and
       `Capture/` folders; cosmetic files; and docs. So no
       project, build, package, analyzer or SDK file (`.csproj`, `.props`, `.targets`, `NuGet.config`, `.editorconfig`,
       `global.json`), no script, and no other file in a `wwwroot`. Nor, in an allowed file, a part (`partial`) of a type
       declared in an excluded file or folder, or code in the `BudgetManager.Ui.Auth`, `BudgetManager.Ui.Updates` or
       `BudgetManager.Ui.Capture` namespaces.
     - **What the screens' code uses** (their tests aside): `System` basics (collections, LINQ, text, dates,
       globalization), ASP.NET Core's `Microsoft.AspNetCore.Components` namespaces (components, forms, routing, web),
       MudBlazor's components with `ISnackbar` and `IDialogService`, `BudgetManager.Contracts`, `BudgetManager.Domain`,
       and the Ui's own code (not the types of the excluded files). From `Auth/` and `Updates/`, only `DeviceSession`'s
       `Me`, `IsAdmin`, `State` (with `SessionState`) and `Changed` (the rest reads or changes the device's sign-in); from
       `Capture/`, only `ICaptureDevice.Available` (the rest reads the captured notifications or saves files).
       Uses already in the code that the change doesn't touch may stay (the JavaScript calls in `MoneyField` and
       `AppFocus`, `MoreSheet`'s sign-out). In the Android app the screens' code runs natively,
       outside the page's content security policy (D32), so the list leaves out on purpose every network, file,
       process, interop or reflection API, `IServiceProvider`, JavaScript from C# (`IJSRuntime`, MudBlazor's other
       services), and `unsafe` or `extern` code.
     - **What the change adds or changes:** no raw HTML (`MarkupString`, `AddMarkupContent`, or an SVG or HTML string
       given to a component), no link or navigation built from data, no address but a relative one inside the app, an
       API path only as a literal `api/…` whose segments hold only typed values (an id, a number, or a date or month
       through the app's formatters) and whose query holds text only escaped (`Uri.EscapeDataString`), nothing that
       could hide, cover or move the update or error bars (security-relevant areas, below), and nothing written to the
       console or a log.
     - Nothing else is in a security-relevant area below. Changing what a role sees or may do (`Session.IsAdmin`) is
       authorization. A field's check on a screen counts as screen work, not "input validation", only when the API
       already enforces the same rule (check it); a check the API lacks is input validation.

     They run `code-reviewer` and `design-reviewer` only.
   - **Any other PR** runs the `code-reviewer`, `security-performance-reviewer` and `design-reviewer` agents in
     parallel on the branch.

   A PR's tier is judged on its final diff (`git diff main...HEAD --stat`), and when unsure, the larger tier
   applies. If fixes take a PR into a larger tier, that tier's missing agents review the whole branch (their first
   review: the re-review round and the security pass then follow the rules below as usual). Present every finding
   (severity, location, scenario, recommendation) in one table.
   - **The user decides, and you wait,** for:
     - blockers and majors;
     - anything that needs a decision: a design choice, a trade-off, an accepted risk, a repo or settings change;
     - what users can do or see, or what data is kept: a screen's flow, a field on a screen or in a Contracts
       record, a stored value, input that saves today and would be refused (unless a rule already written in
       the docs forbids it);
     - the API contract for valid requests: status codes, response or request shape;
     - who may do what: authorization, roles, device or token handling;
     - surviving mutants.

     **If a finding fits this list and the next one, the user decides.**
   - **Apply the recommended fix without waiting, and report it** (in the reply and the PR), when there is one
     clear best option, for minors and nits that need no decision: tests, docs, comments, refactors, and fixes
     for input that already fails today (a 500, a database error, a crash) or that breaks a rule already
     written in the docs.
   - **After applying fixes, repeat step 2** (the fail-without-fix check for new tests, format, build, coverage,
     and Stryker if Domain changed) before any re-review and before committing.
   - **One re-review round, plus at most one security pass.** Re-review only when the fixes were a redesign (a
     rule moved to another layer or feature, a type or endpoint added or removed, or classes depending on each
     other differently; any fix for a design-reviewer major counts) or touched data integrity, concurrency or a
     security-relevant area (below). `code-reviewer` always runs in it; add `design-reviewer` for a redesign and
     `security-performance-reviewer` when the fixes' diff touches a security-relevant area, judged by the files
     and lines changed, not by who raised the finding. Ask for everything but nits; its findings follow the
     bullets above. After that round, a fix touching a security-relevant area goes to
     `security-performance-reviewer` once more, on that fix's diff only; what that pass finds goes to the user
     instead of another review. Nothing else is reviewed again; list the fixes made after that pass in the PR's
     Review section as "not reviewed by an agent" (in general terms), so the user can read those lines before
     merging. In a screen PR this rule is replaced: re-review only after fixing a blocker or major, with
     `code-reviewer`, plus `design-reviewer` when the finding was its own; the fixes not re-reviewed are listed the
     same way.
   - **Security-relevant areas** (used above):
     - authentication and authorization (roles, tokens, pairing, devices): any file under an `Auth/` folder, the Ui's
       `Shell/ApiClient.cs` (it sends the device's token to any of the API's own `api/` paths it is given: an API path built from data is
       here too), `Shell/UiServices.cs`, `Shell/Routes.razor` and `Shell/SiteAddress.cs` (where the pairing links,
       which carry a code, point), and any query that filters by role, member or device;
     - the Android app (D32, D33): every file under `src/BudgetManager.Mobile` (its manifest and platform files, its
       page and that page's content security policy, `MauiProgram.cs`, `App.cs`, its SDK pin, its token store and its
       installer), any file under an `Updates/` folder (what the app downloads and hands to the installer), any file
       under a `Capture/` folder (D7: the bank notifications the phone keeps, how they are masked, and what is saved to
       the phone's Downloads), and the
       update and error bars (`.update-bar`, `#update-bar`, `#blazor-error-ui`): `host.css`, and anything else that
       could hide, cover or move them (a rule naming or matching them, by element, attribute or universal selector; a
       z-index above 1101, a `--mud-zindex-*` variable other than the drawer's, or the theme's `ZIndex`; a MudBlazor
       layer above the drawer left showing, such as an app bar, popover, overlay or dialog; a rule on `html`, `body` or
       `:root` that creates a containing block or clips, such as `transform`, `filter`, `backdrop-filter`,
       `perspective`, `contain`, `will-change` or `zoom`; `--tabbar-h` and the new-version bar's `--update-bar-lift`,
       `--update-bar-room` and `--update-bar-card` (where it sits and the room kept for it); `--touch-min`, which also
       sizes the bars' buttons; `.pinned-actions`, which hides the update bar);
     - what a page loads, runs or opens: both apps' pages (`index.html`) and their content security policies; any
       address but a relative one inside the app, in markup, CSS or code, tests aside, and any `target="_blank"`
       (relative, judged after removing leading and trailing spaces and control characters and every tab and newline:
       no scheme and not starting with `//`, `/\` or `\`, so `movements`, `/budget`, `@page` routes and the
       URIs `NavigationManager` builds on the app's own address are relative, and `https://`, `data:`, `javascript:`,
       `intent:`, `tel:`, `mailto:` or an app's own scheme are not; the API reached through `ApiClient` is the app's
       own); raw HTML (`MarkupString`, `AddMarkupContent`, or an SVG or HTML string given to a component, such as an
       `Icon` that isn't one of MudBlazor's `Icons.*`);
       JavaScript (any `.js`, and calls from C# through `IJSRuntime`); links or navigation built from data;
     - secrets and configuration, logging, error responses, CORS, forwarded headers and other HTTP setup, and input
       validation;
     - any SQL text (`FromSql*`, `ExecuteSql*`, `SqlQuery*` including the `Raw` variants, `migrationBuilder.Sql`, a
       hand-built `NpgsqlCommand`);
     - dependencies and the build (`*.csproj`, `Directory.Build.props`, any `.props` or `.targets`, `NuGet.config`,
       `.editorconfig` (analyzer severities), `Directory.Packages.props`, `.config/dotnet-tools.json`, every
       `global.json`, and any file taken from outside: fonts, images, icons);
     - deployment (`Dockerfile`, `compose.yaml`, `deploy/`) and the repository's own tooling (`.github/`, `.claude/`,
       `CLAUDE.md`, `scripts/`);
     - fixture or doc data that looks real (names, amounts, account or card numbers, emails, phone numbers, addresses
       or server IPs, or pasted bank messages; D12).

     The apps' icons and the Android splash screen are drawn from the Ui's `Branding/` SVGs: changing their art (and
     the PNGs rendered from them) is screen work; an address inside one is not.
   - Findings left unfixed go in the PR with the reason. Only something outside this branch's change becomes a
     follow-up issue, and only with the user's agreement for a blocker or major. **An unfixed security finding
     is never described in detail anywhere public** (issue, PR, commit message, code comment, test name or
     `docs/`; the repo is public, D12): give it in general terms and keep the details in `docs/private/` (not in
     the repo, so back it up with your own files). A risk the user accepts goes in `docs/decisions.md` only at
     the level needed to explain the decision.
4. Commit with Conventional Commits (`feat(budget): …`), push, and open a PR using the template. The PR
   title follows Conventional Commits too: it becomes the merge commit (the `pr-title` check enforces it).
   Include the **Review** section with the agents' results (security findings in general terms, step 3), and
   `Closes #<issue>`.
5. The required checks must pass (`build-and-test`, CodeQL and `pr-title`; the list is in
   `docs/development.md`, "Rules on `main`"). The user merges with a merge commit.

**Dependabot PRs** (D22): patch and minor updates are merged once CI is green, except the developer tools
in `.config/dotnet-tools.json` and `Microsoft.Playwright` (they run on developer machines; Playwright downloads a
browser, D31), whose release notes get a look first, and MAUI (`maui` group, D32) and the Android app's .NET SDK
(`dotnet-sdk`): they go with MAUI's workload, so they are updated by hand, the three together, not merged as is.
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
