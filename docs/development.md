# Development Workflow

## Requirements

- .NET 10 SDK (`global.json` accepts any 10.0 feature band from 10.0.100 up)
- Git, and the GitHub CLI (`gh`) for pull requests
- Only for the Android app (D32): see "The Android app" below

## Everyday commands

```sh
dotnet build                 # build everything (warnings fail the build)
dotnet test                  # run all tests
dotnet format                # fix formatting and style
dotnet run --project src/Teddy.Api   # the API and the web app: open https://localhost:7050
```

## Local database

The API and the migration tool use a local PostgreSQL 18 in Docker (`compose.yaml`), on port **5433**.

```sh
docker compose up -d                    # start the database (data is kept in a Docker volume)
dotnet tool restore                     # once per machine: installs dotnet-ef and reportgenerator
dotnet ef database update --project src/Teddy.Infrastructure   # apply migrations ("migrate")
docker compose down                     # stop it (add -v to also delete the data)
```

The development connection string lives in `src/Teddy.Api/appsettings.Development.json`, with a
local-only password. Outside Development, the API needs `ConnectionStrings__Budget` from the environment
and refuses to start without it.

### Pairing a device locally

The API needs at least one paired device before anything else works (D15). Locally:

```sh
dotnet run --project src/Teddy.Admin -- bootstrap-admin "Your name"   # prints a code like K7QM-2XPF
dotnet run --project src/Teddy.Api                                    # then redeem the code:
curl -X POST http://localhost:5117/api/pairing/redeem -H "Content-Type: application/json" \
     -d '{"code":"K7QM-2XPF","deviceName":"My laptop","platform":"android"}'
```

The response contains a `deviceToken`. To pair the web app instead, open https://localhost:7050 and type the
code there: its token goes into a `__Host-` cookie, which browsers accept only over HTTPS, so the API runs on
HTTPS by default (the .NET development certificate; trust it once with `dotnet dev-certs https --trust`). Exchange it for an access token, then call protected endpoints:

```sh
curl -X POST http://localhost:5117/api/auth/token -H "Content-Type: application/json" -d '{"deviceToken":"<deviceToken>"}'
curl http://localhost:5117/api/me -H "Authorization: Bearer <accessToken>"
```

Each sign-in returns a **new** device token; the one you sent stops working (D15). Use the newest one next time.

`add-member "<name>"` and `pair-device "<name>"` issue codes for other members and devices; `set-role "<name>"
admin|member` makes a member an admin or not (never leaving no admin). The development
keys in `appsettings.Development.json` (the pairing code key, in both the API and the admin tool, and the API's
access token key) are for local use only and never published; production reads `Auth__PairingCodeKey` and
`Auth__AccessTokenKey` from the environment.

### Changing the schema

1. Change an entity (`src/Teddy.Domain`) or its configuration
   (`src/Teddy.Infrastructure/Persistence/Configurations`).
2. Create a migration ("makemigrations"):
   `dotnet ef migrations add <Name> --project src/Teddy.Infrastructure --output-dir Persistence/Migrations`
3. Read the generated migration, then apply it: `dotnet ef database update --project src/Teddy.Infrastructure`
4. Update `docs/data-model.md`. The test `Migrations_match_the_current_model` fails if step 2 was skipped.

Tests don't use this database: they start their own throwaway PostgreSQL with Testcontainers, so Docker
must be running for `dotnet test`.

### Browser tests

`tests/Teddy.Browser.Tests` runs the real app in a headless Chromium (D31): the sign-in across tabs
(`src/Teddy.Ui/wwwroot/auth.js`, D15), the screens' reload on return (`focus.js`, D29), an amount field's caret and its operators (`money.js`, #91, #224),
the offline outbox, the connection coming back and what the device remembers (`outbox.js`, `connection.js`,
`memory.js`, D6), the field typed in kept in view when the window shrinks and the tabs stepping aside for the keyboard
(`keyboard.js`, #143, #139), Ctrl+Enter for «Nuevo movimiento» on a computer (`new-movement-key.js`, #135), the look chosen
on the device (`theme.js`, #212), the
loading screen's ring with reduced motion and its words while signing in (`host.css`, #127) and the published
offline worker's checks (#58, on a small site of its own). They run apart,
after the other tests: `./scripts/coverage.sh` does both, and a plain `dotnet test` lists them as skipped. To run
only them (Docker must be running):

```sh
BROWSER_TESTS=1 dotnet test --project tests/Teddy.Browser.Tests          # Git Bash
$env:BROWSER_TESTS=1; dotnet test --project tests/Teddy.Browser.Tests; Remove-Item Env:BROWSER_TESTS    # PowerShell
```

A new browser test of the app derives from `BrowserTest` (the app on its own database, a fresh browser profile); every
test there is marked `[BrowserFact]`, and one without it fails (`ConventionTests`). The tests run in parallel, so what the
app loads or draws a moment later is waited for, never assumed (#157): an amount field's caret only once `money.js`
watches it (`WatchedAsync`: until it loads, the field works with the caret left at the end), the caret itself
(`CaretAtAsync`), and an image by its `naturalWidth` and `complete`: Playwright's own waits (`WaitForFunctionAsync`,
`ToHaveJSPropertyAsync`), not loops of our own.

Chromium must be installed once per machine, and again when the Playwright package is updated, after a build:

```sh
pwsh tests/Teddy.Browser.Tests/bin/Debug/net10.0/playwright.ps1 install --only-shell chromium
# Without PowerShell 7, in Git Bash: powershell -File tests/Teddy.Browser.Tests/bin/Debug/net10.0/playwright.ps1 install --only-shell chromium
```

If it's missing, the tests stop with a message pointing here. To look into one, run it alone (add
`-- --filter-method "*Signing_out*"`) and take a screenshot where you need to see the page
(`await tab.ScreenshotAsync(new() { Path = "page.png" })`).

## Container image

The `Dockerfile` builds one image with the API and the admin tool (D26). The API is the entrypoint
(port 8080). The admin tool is at `/app/admin/Teddy.Admin` (production runs it by its
older name, a link: D28). The runtime is chiseled (no shell) and runs as a non-root user.

```sh
docker build -t budgetmanager:local .                               # for this machine's CPU
docker build --platform linux/arm64 -t budgetmanager:arm64 .         # for the server (cross-compiled, no emulation)

# Schema migrations are an explicit deploy step (D20), run with the admin tool before the API starts.
# Settings come from an env file (never -e with real values: they'd land in the shell history).
docker run --rm --env-file local.env --entrypoint /app/admin/Teddy.Admin budgetmanager:local migrate
```

In Git Bash, set `MSYS_NO_PATHCONV=1` first, or it rewrites `/app/...` into a Windows path. On a brand-new
database the first `migrate` logs two "Failed executing DbCommand" errors while EF looks for its history
table; they're expected. The API needs `ConnectionStrings__Budget`, `Auth__PairingCodeKey`,
`Auth__AccessTokenKey` and, outside Development, `ReverseProxy__Network`; the admin tool needs the first two.
Env files are gitignored (`*.env`). Only images built by CI are published. How the image runs in
production, and the production settings, are in [deployment.md](deployment.md).

## Repository layout

```
src/
  Teddy.Admin/            server-side admin tool: first admin, members, pairing codes, the imports
  Teddy.Import/           local reader for the spreadsheet imports (D30, D35): never in the image
  Teddy.Domain/           entities and business rules (budget, carry-over); no infrastructure
  Teddy.Contracts/        requests and responses (HTTP, and the import files, D30), shared with the apps (D25)
  Teddy.Infrastructure/   EF Core + PostgreSQL: DbContext, configurations, migrations, and the services using them
  Teddy.Api/              ASP.NET Core API: endpoints under /api, and it serves the web app (D28)
  Teddy.Ui/               the screens (Razor, MudBlazor), shared with the Android app; Branding/ holds
                          the icon's source drawings (D28)
  Teddy.Web/              the web app (Blazor WebAssembly PWA) that shows them
  Teddy.Mobile/           the Android app (MAUI Blazor Hybrid) that shows them too; not in the solution (D32)
tests/
  Teddy.Domain.Tests/           unit tests
  Teddy.Infrastructure.Tests/   tests against a real PostgreSQL (constraints, migrations, round trips)
  Teddy.Api.Tests/              in-memory HTTP tests of the API, with a real PostgreSQL
  Teddy.Browser.Tests/          the real app in a headless Chromium (sign-in across tabs, reload on return, D31)
  Teddy.Admin.Tests/            the admin tool's commands against a real PostgreSQL
  Teddy.Import.Tests/           the import reader, on a made-up workbook it writes itself
  Teddy.Ui.Tests/               the screens, rendered by bUnit without a browser
  Teddy.Testing/                shared test support (PostgreSQL fixture, test settings, the D25 architecture rules); not a test project
deploy/                   the production server's files: Compose, Caddyfile, deploy script (deployment.md)
scripts/                  coverage gate and PR title check
docs/                     vision, decisions, architecture, deployment
Dockerfile                the production image: API + admin tool (see "Container image")
```

### The Android app

`src/Teddy.Mobile` (D32) isn't in the solution, so `dotnet build` and the tests don't need any of this. Run
every command for it **from its folder**, as CI does: `dotnet` takes the SDK from the `global.json` of the folder it
runs in, and the app's pins the SDK and MAUI's workload set (D32). From anywhere else the build stops and says so. To
build it, once per machine (on Windows):

```sh
cd src/Teddy.Mobile
dotnet workload install maui-android                # as an administrator; the set global.json pins
winget install --id Microsoft.OpenJDK.17 --exact    # the Java MAUI documents for Android builds
dotnet build -t:InstallAndroidDependencies \
  -p:AndroidSdkDirectory="$LOCALAPPDATA/Android/Sdk" -p:AcceptAndroidSDKLicenses=True   # the Android SDK, in your user folder
```

Then `dotnet build` there (the SDK and the JDK are found in those places on their own). If it asks for the pinned .NET
SDK, install that version (side by side with the others).

To try it on a phone, by USB:

1. On the phone, turn on developer options (on Xiaomi's HyperOS: tap «Betriebssystem-Version» / «OS version» seven
   times), then in them «USB debugging» and, on Xiaomi, «Install via USB» and «USB debugging (Security settings)»
   (without the last, MIUI refuses an install with no prompt; it may ask for the Xiaomi account and a SIM).
2. Connect it with a cable that carries data (a charging-only cable shows nothing), choose file transfer if it asks, and
   accept «Allow USB debugging?» (always, from this computer). `adb devices` (in the SDK's `platform-tools`) lists it.
3. In the app's folder, `dotnet build -t:Run -f net10.0-android` installs a Debug build and opens it (`-c Release`, what the family
   gets, only on a phone without Teddy: below). A Debug build is «Teddy dev» (`com.jhonathann.budget.dev`): a separate app
   next to Teddy, which it doesn't touch, so a family phone can try a change without losing Teddy's sign-in. Pair it
   once with a code from Familia (it shows as another device). It gets no updates, and the icon's shortcut doesn't work
   in it (it names Teddy's, which only Teddy may open); use its widget. A debug build can be inspected over USB while
   it is installed, so after trying a change, revoke it in Familia and uninstall it (that deletes what it kept). On Xiaomi, accept the phone's install prompt within a few seconds; if the
   install is refused (`INSTALL_FAILED_USER_RESTRICTED`), turn on «USB debugging (Security settings)», or install the
   built APK yourself and accept the prompt: `dotnet build -f net10.0-android -p:EmbedAssembliesIntoApk=true`, then
   `adb install -r bin/Debug/net10.0-android/com.jhonathann.budget.dev-Signed.apk` (a Debug build otherwise loads its
   code over USB and won't start from the file alone). A `-c Release` build from this machine never goes on a phone
   with Teddy: it would have to replace it (below).
4. When done, revoke and uninstall «Teddy dev», and turn «USB debugging» (and «Install via USB», «USB debugging
   (Security settings)», and wireless debugging if it was on) off again.

What the tests can't reach, and the phone shows: pairing (the token store), an update (the installer), the outbox, and
the keyboard.
For the outbox, with the app signed in, turn on airplane mode and add a movement: it shows «Sin enviar»; turn airplane
mode off, and it is sent within seconds (the tag goes: the WebView's online event, D6; if it only goes after about
30 seconds, or when you leave the app and come back, the event didn't come). Then add one in airplane mode again, close the app (swipe it
away), turn airplane mode off and open the app: it is sent once it signs in. And open the app in airplane mode: it
opens as you, not «Sin conexión» (screens that need the server say they couldn't load), and turning airplane mode off
signs it in for real. In airplane mode, Movimientos says it couldn't load and still lets you add a movement (from the
categories the phone keeps, once it has loaded them online); turning airplane mode off loads the month and sends it.

From the home screen (#126): a long press on Teddy's icon offers «Nuevo movimiento» (its icon a purple circle with a +),
and it and the round + widget (added from the launcher's widgets) open Teddy on the form, with the app closed (not running, swiped away from Recents, and left with Back, #142) and with
it open on another screen (with logcat open: no `Unexpected exception in DisconnectHandler` after Back, #142); the form opens once, what was on that screen is still there behind it (the app didn't
restart), and pressing back from it leaves Teddy as usual. With a dialog open in Teddy (a half-typed «Nuevo
movimiento») or the budget being edited, either only brings Teddy back, as it was. Tapped on «Sin conexión» or the
pairing screen, then Teddy left and signed in later, no form opens by itself; nor when Teddy is reopened from Recents
after a reboot. A movement deleted, then Teddy left with Back before «Deshacer» runs out, is still there
when Teddy is reopened (#142).

A pairing link (#122): «Teddy dev» isn't the app the site names, so Android won't give it a scanned QR; send it the link
instead, with a made-up code:
`adb shell am start -a android.intent.action.VIEW -d "https://budget.jhonathann.com/pair#K7QM-2XPF" com.jhonathann.budget.dev`.
Not paired yet, with the app closed and with it open: «Vincular este dispositivo» shows the code. Paired: a message says «Este
dispositivo ya está vinculado» and the screen stays, also with the app closed before. Left with Back and reopened from
Recents, the code doesn't come back. In Recents there is one Teddy dev, not two. In Teddy itself,
`adb shell pm get-app-links com.jhonathann.budget` says `verified` for the site.

Notification capture (D7, #111), in «Teddy dev» or Teddy: «Más» → «Notificaciones» asks for access («Dar acceso»
opens the phone's setting; once given, the banner goes when you come back). A sideloaded app may find that switch
greyed out (Android's restricted settings): in the app's info, the ⋮ menu → «Allow restricted settings», then try
again; Play Protect may warn about a sideloaded app that reads notifications (it is Teddy's own build: allow it). On
Xiaomi, also allow «Autostart» and no battery restrictions for it, or the phone stops it in the background and it
misses notifications. Force-stopped (`adb shell am force-stop`), its listener is disconnected until Teddy is opened
again: a few seconds later it reconnects by itself (`dumpsys notification`, "Live notification listeners", lists it).
In «Teddy dev» use only made-up notifications (`adb shell cmd notification post -t Title tag
Text`): real bank ones are collected in Teddy (D7), and the capture file is never read from the phone. Then
every app showing a notification when Android connects Teddy (access given, or Teddy started again), or that posts one later, appears, switched off; switch one on and its
next notifications are counted («1 guardada»); switch it off and what it kept goes. A switched-on app with some kept
shows a download button: it says how many went to Descargas and the file's name (`adb shell ls /sdcard/Download/`): in
«Teddy dev» its made-up lines show their numbers as # and the signed-in member's name as [nombre] (quote the whole
command, `adb shell 'cmd notification post -t "Compra aprobada" tag "Hola …, compra por \$12.000"'`, or the phone's
shell splits it at its spaces). Exporting an app again replaces its file (one per app), and signing out deletes them;
delete it afterwards anyway. To see the 30-day delete work (tried 2026-12-27), export a file, then run a Debug build
whose cutoff in `CapturedNotifications.ForgetAgedSamplesAsync` is a day ahead (`+ TimeSpan.FromDays(1)`) for this try
only: once it opens signed in, the file is gone from `adb shell ls /sdcard/Download/`; put the cutoff back. The samples for a parser come from Teddy's export, copied to `docs/private/`.

For the keyboard (#136), in the app and in the site in Chrome on the phone: in «Nuevo movimiento», with the amount being
typed, the form sits above the keyboard and «Agregar» stays in view; typing in «Comercio» or «Nota», the field stays in
view while the keyboard opens, without the form jumping (#143); the rubro search's list opens above the field; no
gap shows between the form and the keyboard; and once the keyboard closes, the form and the tabs sit as before. In the
budget editor, a field typed in stays above the «Cancelar / Guardar» bar. In Movimientos' search (#139), the tabs hide
while the keyboard is up and come back when it closes, by the back gesture too.

For the light and dark looks (#212): with «Automático» on «Mi perfil», changing the phone's setting (`adb shell cmd
uimode night no`, and `yes`) changes the open app at once, with the time and battery above it and the strip under it,
and nothing typed is lost. With «Claro» and the phone dark, and with «Oscuro» and the phone light, all of it stays as
chosen, and after closing Teddy and opening it again the splash screen is in that look too, the coin with no square
around it. Back on «Automático», it follows the phone at once; and with Teddy left with Back, the phone changed and Teddy
opened again, the bars above and below match the page.

If Windows asks whether `adb` may use the network, choose Cancel: USB doesn't need it. Builds from this machine are
signed with its debug key: a Debug build is «Teddy dev», next to Teddy; a `-c Release` one is Teddy itself, so a phone
with a release (D33) would have to uninstall Teddy first (losing its sign-in and what it kept), and the other way round.

### The app's icon

Teddy's icon is drawn once, as `src/Teddy.Ui/Branding/teddy.svg` (and `teddy-square.svg`, the same edge to
edge), and the PNGs are made from it. Android's icon and splash screen come from two halves of it, `teddy_background.svg`
(the gradient) and `teddy_foreground.svg` (the coin): change them with it, and MAUI draws the app's images from them
at build time. Where the system tints every icon in one colour (themed icons), Android uses a silhouette instead,
`teddy_monochrome.xml` in the Android app's `Resources/drawable`: redraw it too. After changing the icon, render the PNGs again with Edge, headless, from Git Bash. Each
size is the SVG shown at that size with a transparent background:

```sh
EDGE="/c/Program Files (x86)/Microsoft/Edge/Application/msedge.exe"
render() { # source, size, output
  printf '<body style="margin:0"><img src="file:///%s" width="%s" height="%s">' "$(cygpath -m "$PWD/$1")" "$2" "$2" > /tmp/icon.html
  "$EDGE" --headless=new --disable-gpu --hide-scrollbars --default-background-color=00000000 \
    --window-size="$2,$2" --screenshot="$3" "file:///$(cygpath -m /tmp/icon.html)"
}
B=src/Teddy.Ui/Branding W=src/Teddy.Web/wwwroot
render $B/teddy.svg 192 $W/icon-192.png;  render $B/teddy.svg 512 $W/icon-512.png;  render $B/teddy.svg 48 $W/favicon-48.png
render $B/teddy-square.svg 512 $W/icon-maskable-512.png;  render $B/teddy-square.svg 180 $W/apple-touch-icon.png
render $B/teddy.svg 96 src/Teddy.Ui/wwwroot/teddy-96.png;  render $B/teddy.svg 256 src/Teddy.Ui/wwwroot/teddy-256.png
```

## Shared configuration

| File | Purpose |
| --- | --- |
| `Directory.Build.props` | Settings for every project: target framework, nullable, warnings as errors, analyzers |
| `Directory.Packages.props` | Every NuGet version, in one place (central package management) |
| `global.json` | SDK version, and opts `dotnet test` into Microsoft.Testing.Platform (needed by xUnit v3) |
| `.editorconfig` | Formatting and code style. `dotnet format` and the build enforce it |
| `.gitattributes` | LF line endings everywhere, so Windows and the Linux CI agree |

## Planning: issues and milestones

- Every piece of work is a **GitHub issue**. Each roadmap phase is a **milestone** ("Phase 0 — Foundations",
  …), so the milestone page shows what's left in the phase.
- Labels say what kind of work it is: `feature`, `chore`, `docs`, `security`, `ci`, and `decision` for
  issues that need a decision before work starts.
- A PR closes its issue with `Closes #N` in the description.
- **Keep PRs small:** one thin slice that can be reviewed in one sitting, e.g. "category tree: API +
  tests", then "category tree: UI". Large foundations (like the first database PR) are the exception.

## Making a change (GitHub Flow)

1. Pick (or create) the issue. `git switch main && git pull`
2. `git switch -c feat/short-description` (prefixes: `feat/`, `fix/`, `chore/`, `docs/`)
3. Implement with tests, then run `dotnet format` and `./scripts/coverage.sh`. Coverage must stay at 100%.
   If Domain code changed, run mutation testing too (see below).
4. Run the review agents (`code-reviewer`, `security-performance-reviewer`, `design-reviewer`), and handle their findings
   as `CLAUDE.md` step 3 says. **Docs-only PRs skip this step** (every changed file is under `docs/` or is `README.md`, never `CLAUDE.md`,
   `.claude/` or `.github/`); their diff is scanned for real-looking data (names, amounts, account or card numbers, contact details, server
   addresses, pasted bank messages) and secrets instead (D12, D22).
5. Commit with [Conventional Commits](https://www.conventionalcommits.org/): `feat(budget): add carry-over`.
   The PR title follows the same format, because the merge commit takes it; the `pr-title` check enforces
   it (`./scripts/check-pr-title.sh "<title>"` checks one locally). To revert a merged PR, retitle GitHub's
   `Revert "…"` PR as `revert: <original title>`. Don't change the title in the merge dialog: the check
   can't see that edit.
6. `git push -u origin HEAD`, then `gh pr create` (or open the PR on GitHub). Fill in the template's Review
   section and `Closes #N`.
7. CI runs: formatting check, build, tests and the coverage gate, plus CodeQL and the PR title check. The
   PR can't merge until the required checks (see "Rules on `main`") are green.
8. **Create a merge commit**. Every commit from the branch is kept, the merge commit is titled after the PR, and the branch is deleted.

## Rules on `main`

- Changes only through pull requests; direct pushes are rejected.
- The `build-and-test`, `CodeQL` and `pr-title` checks must pass.
- No force-pushes, no deleting `main`, merge commits only (squash and rebase are disabled).

## Automation

- **CI** (`.github/workflows/ci.yml`) runs on every PR and on `main`. Besides the build and tests, it checks
  that actions and images are pinned (`scripts/check-pins.sh`, D22), the scripts (ShellCheck) and the
  server's Compose file and Caddyfile, and builds the production image. To add an action, pin the commit
  of its release: `gh api repos/OWNER/REPO/commits/vX.Y.Z -q .sha`, then
  `uses: OWNER/REPO@<sha> # vX.Y.Z`. Run `./scripts/check-pins.sh --verify` to check it before pushing.
  Test results and coverage are uploaded as the `test-results` artifact of each run.
- **Dependabot** (`.github/dependabot.yml`) opens weekly grouped PRs for NuGet packages, actions, the
  Dockerfile's base images and the server's Compose images (`deploy/`). A merged update to `deploy/` reaches
  the server only when the admin copies the files over ([deployment.md](deployment.md#everyday-operations)).
  New major .NET versions are ignored; upgrading .NET is a deliberate decision. **Patch and minor updates
  are merged once CI is green**, except the `developer-tools` group (local tools that run on your
  machine, and `Microsoft.Playwright`, whose update downloads a new browser, D31), whose release notes get a look first,
  and the Android app's MAUI (`maui`) and .NET SDK (`dotnet-sdk`), updated together by hand (D32). **Major updates
  need a recorded decision first** (D22).
- **Mutation testing** (`.github/workflows/mutation.yml`), see below.
- **Deploy** (`.github/workflows/deploy.yml`): after CI passes on `main`, publishes the image and deploys
  it to the server ([deployment.md](deployment.md), step 10).
- **Release** (`.github/workflows/release.yml`): a `vX.Y.Z` tag on `main` builds the Android app, signs it with the
  release key and publishes it as a GitHub release (D33; [deployment.md](deployment.md#android-releases)).
- **PR title** (`.github/workflows/pr-title.yml`) checks that the PR title follows Conventional Commits, and
  runs again whenever the title is edited.
- **CodeQL** (GitHub code scanning, default setup) analyzes C# and the workflows on every PR and on
  `main`. Alerts appear in the PR and under the repo's Security tab.

## Reviews before every PR

Three review agents live in `.claude/agents/` and run on the branch before a PR is opened, except for
docs-only PRs (D22), cosmetic PRs (none run) and screen PRs (only `code-reviewer` and `design-reviewer`); the
limits of each tier are in `CLAUDE.md`, step 3 (D18):

| Agent | Checks |
| --- | --- |
| `code-reviewer` | Correctness bugs and data integrity: money types, calculated-vs-stored values, dates and month boundaries, idempotent writes, archiving, constraints and migrations, test coverage |
| `security-performance-reviewer` | Auth and authorization, secrets and personal data, input handling, SQL injection, HTTP setup, what pages load or open (content security policies), the Android app and its updates (D32, D33), vulnerable packages; N+1 queries, missing indexes, unbounded queries |
| `design-reviewer` | Code design (D25): the right layer and feature folder, thin endpoints, one job per class, rules in one place, duplication, domain naming, consistency with existing patterns, no needless abstraction |

Their findings are presented to the user in one table and handled as D18 and `CLAUDE.md` (step 3) say: who decides, what is fixed without asking, and at most one re-review. Results go in the PR's **Review** section. They complement CI and CodeQL; they don't replace tests
or database constraints, which are what actually guarantee data integrity.

To run one by hand in Claude Code: ask it to "use the code-reviewer agent on this branch".

## Test coverage

Production code is held at **100% line and branch coverage**. CI fails the build if it drops (D19).

```sh
./scripts/coverage.sh        # tests + coverage report, then open coverage/index.html
```

- Measured on production code only: test projects and generated code (EF migrations, `*.g.cs`) are excluded.
- `[ExcludeFromCodeCoverage(Justification = "...")]` is allowed only for code that can't reasonably be
  exercised by a test, always with a justification. The `code-reviewer` agent checks every use.
- Coverage shows which code ran, not that it's right. Tests still need meaningful assertions and edge cases.
- In CI, the coverage table appears in the run's summary, and the HTML report is in the `test-results` artifact.

## Mutation testing

[Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) plants small bugs ("mutants")
in the Domain code, such as `<` changed to `<=` or a statement removed, and runs the tests against each one.
A mutant the tests catch is **killed**; one they miss **survives** and points at a missing test. The
**mutation score** is the share of mutants killed (D21).

```sh
cd tests/Teddy.Domain.Tests
dotnet stryker                 # all Domain code -> StrykerOutput/reports/mutation-report.html
dotnet stryker --since:main    # only code changed since main (fast)
```

When it runs in CI:

| Trigger | What's mutated | Effect |
| --- | --- | --- |
| A PR that changes Domain code, its tests, or the mutation setup | The changed code (all Domain code if the test project's csproj or config changed) | Report on the run's summary page; never blocks |
| Every Monday on `main` | All Domain code | Fails below the break threshold (80%) |
| On demand (Actions → Mutation testing → Run workflow) | All Domain code | Fails below the break threshold (80%) |

Thresholds live in `tests/Teddy.Domain.Tests/stryker-config.json`. Surviving mutants are presented
with the review findings, and you decide which get a test (never added before that).
