# Stack and services

Everything the project uses or depends on, in one place: the technologies, the tools, and the outside
services and accounts. Each entry says what it's for, where it's configured, what it costs, and the
decision behind it. For *why* things are built the way they are, follow the decision links; for setup
steps, see [deployment.md](deployment.md) and [development.md](development.md).

**Keep it current:** when a PR adds, removes or replaces a technology or a service, update this page in
the same PR. Exact versions live in the files listed under "Source of truth", not here. This repository
is public: never add account emails, IDs, keys or passwords.

Last reviewed: 2026-12-12.

## At a glance

| Layer | What we use | Decision |
| --- | --- | --- |
| Language and runtime | C# on .NET 10 (LTS, supported to November 2028) | D16 |
| API | ASP.NET Core Minimal APIs, JWT access tokens, device pairing | D15, D25 |
| Data | PostgreSQL 18, EF Core 10 with Npgsql, snake_case names | D20 |
| Web app | Blazor WebAssembly PWA served by the API, MudBlazor | D4, D5, D28 |
| Android app | .NET MAUI Blazor Hybrid (`src/BudgetManager.Mobile`, D32) | D4, D5 |
| Server | Oracle Cloud Always Free Arm VM, Ubuntu 24.04, Docker Compose | D23, D26 |
| HTTPS and proxy | Caddy, with Let's Encrypt certificates | D26 |
| Name | `budget.jhonathann.com`, Cloudflare (registrar and DNS only) | D24, D26 |
| Backups | restic, to Backblaze B2 | D27 |
| Code, CI and images | GitHub: repository, Actions, Container Registry, Dependabot, CodeQL | D11, D18, D22 |

## Application

| Part | Technology | Notes |
| --- | --- | --- |
| Domain rules | Plain C# (no dependencies) | `src/BudgetManager.Domain`: entities and calculations (carry-over, …) |
| HTTP contracts | Plain C# records | `src/BudgetManager.Contracts`, shared with the apps; enums as snake_case strings (D25) |
| Data access | EF Core 10, Npgsql provider, EFCore.NamingConventions | `src/BudgetManager.Infrastructure`; migrations are an explicit deploy step (D20) |
| API | ASP.NET Core Minimal APIs, typed results | `src/BudgetManager.Api`; JWT bearer auth, rate limiting, forwarded headers from Caddy only |
| Admin tool | .NET console app | `src/BudgetManager.Admin`: migrations, first admin, members, pairing codes |
| Database | PostgreSQL 18 | Two limited roles in production: schema owner (admin tool), read/write (API) (D26) |
| Screens | Razor components, MudBlazor (MIT) | `src/BudgetManager.Ui`, in Spanish, shared with the Android app (D28) |
| QR codes | QRCoder (MIT), PNG output | Pairing codes on the Familia screen (D28) |
| Web app | Blazor WebAssembly PWA | `src/BudgetManager.Web`, served by the API; security policy (CSP) set by the API (D28) |
| Android app | .NET MAUI Blazor Hybrid | `src/BudgetManager.Mobile` (D32): the screens, signing in; capture comes in Phase 2 |

## Development and quality

| Tool | Used for | Where |
| --- | --- | --- |
| .NET SDK 10 | Building and running | `global.json` |
| xUnit v3 on Microsoft.Testing.Platform | Tests | `tests/` |
| Testcontainers | Real PostgreSQL in tests | `tests/BudgetManager.Testing` |
| bUnit | Rendering the screens in tests, no browser (D28) | `tests/BudgetManager.Ui.Tests` |
| Playwright for .NET (Chromium) | The real app in a headless browser: sign-in across tabs, reload on return (D31) | `tests/BudgetManager.Browser.Tests`; CI installs the browser |
| FakeTimeProvider | Testing time-dependent code | Test projects |
| Microsoft code coverage, ReportGenerator | The 100% coverage gate (D19) | `scripts/coverage.sh` |
| Stryker.NET | Mutation testing of the Domain (D21) | `tests/BudgetManager.Domain.Tests` |
| Roslyn analyzers, `dotnet format` | Warnings as errors, code style | `Directory.Build.props`, `.editorconfig` |
| Architecture tests | The code-structure rules (D25) and the `/api` prefix (D28) | `ArchitectureTests.cs` in the API and Admin test projects |
| ShellCheck | The bash scripts | CI |
| Docker Desktop | Local database (`compose.yaml`, port 5433) and image builds | Developer machine |
| Review agents | Code, security and design review before each PR (D18, D25) | `.claude/agents/` |

## Server software

| Software | Used for | Kept up to date by |
| --- | --- | --- |
| Ubuntu 24.04 LTS (Arm) | The VM's operating system | Unattended security upgrades, reboot at 4 a.m. when needed |
| Docker Engine and Compose | Running the containers | Unattended upgrades (Docker's own repository) |
| Caddy 2 | HTTPS, reverse proxy, security headers | Dependabot (image digest in `deploy/compose.yaml`) |
| PostgreSQL 18 | The database | Dependabot for patches; a new major is a decision (dump and restore) |
| API image (`ghcr.io/jhonathann/budgetmanager`) | The API and admin tool, chiseled and non-root | Built from `main`; base images pinned and updated by Dependabot |
| restic | Encrypted, deduplicated backups | Manually (`restic self-update`, signed) |
| systemd timers | Nightly backup at 3 a.m., weekly backup check | `deploy/systemd/` |
| `deploy-budget`, `backup-budget`, `restore-budget` | Deploying by digest; backing up; restoring | `deploy/` (copied to the server by hand, deployment.md step 6a) |

## Outside services and accounts

| Service | Used for | Plan and cost | Status | Notes |
| --- | --- | --- | --- | --- |
| GitHub | Repository, Actions (CI and deploys), Container Registry (the API image, public), Dependabot, CodeQL | Free (public repository) | Active | Ruleset "Protect main": PR, `build-and-test`, CodeQL and `pr-title` required; `production` environment (main only) holds the deploy key |
| Oracle Cloud | The server (Arm VM in Bogotá, 2 OCPU / 12 GB) | Always Free; Pay As You Go upgrade so idle VMs aren't reclaimed, with a $1 budget alert | Running since 2026-12-15 | Fallback host: Hetzner (D23) |
| Cloudflare | Domain registration and DNS for `jhonathann.com` | About $11/year, at cost; DNS free | Active, auto-renew on | DNS only, no proxy (D26); 2FA on |
| Let's Encrypt | HTTPS certificates | Free | Through Caddy, automatic | Needs port 80 open and DNS pointing at the server |
| Backblaze B2 | Off-site backups | First 10 GB free; daily caps of $0 | Active since 2026-12-15 (US East) | Server key without delete rights; pruning from the PC (D27) |
| Microsoft Container Registry | .NET base images | Free | In use | Pinned by digest |
| Docker Hub | Caddy and PostgreSQL images | Free | In use | Pinned by digest |
| nuget.org | .NET packages | Free | In use | Vulnerable packages fail the build (NuGet audit) |
| Tailscale | Not used | | Considered for SSH, not chosen (D26) | |
| Azure Cosmos DB | Not used | | Retired: the prototype's account was deleted | |

## Costs

| Item | Cost |
| --- | --- |
| Domain (`jhonathann.com`) | About $11 per year |
| Everything else | $0, within free tiers (Oracle Always Free, GitHub public, B2's first 10 GB) |

## Where configuration and secrets live (never in the repository)

| What | Where |
| --- | --- |
| Database passwords, API keys | On the server, in `/etc/budget/*.env` (root only, generated there, D26) |
| Backup password | On the server (`/etc/budget/restic-password`) and in the user's password manager (D27) |
| Backblaze keys | Server key in `/etc/budget/backup.env`; the master key isn't kept (generate one when needed); pruning keys exist only during a prune |
| Deploy SSH key | In GitHub's `production` environment (deployment.md, step 10); the server only accepts it for `deploy-budget` |
| Local development settings | `appsettings.Development.json` (development-only keys, never published) and `compose.yaml` |

## Source of truth for versions

| What | File |
| --- | --- |
| .NET SDK | `global.json` |
| NuGet packages | `Directory.Packages.props` |
| Developer tools (EF, ReportGenerator, Stryker) | `.config/dotnet-tools.json` |
| Base images | `Dockerfile` |
| Server images (Caddy, PostgreSQL) | `deploy/compose.yaml` |
| GitHub Actions (pinned by commit SHA, D22) | `.github/workflows/*.yml` |
| What Dependabot updates, and what it doesn't | `.github/dependabot.yml` |

## Recurring chores

| When | What |
| --- | --- |
| As Dependabot PRs arrive | Merge patch and minor updates once CI is green; majors need a decision (D22) |
| After a merged change to `deploy/` | Copy the files to the server (deployment.md, Everyday operations) |
| Every few months | Prune old backups from the PC (deployment.md); update restic (`restic self-update`) |
| Yearly | Check the domain renewed (auto-renew) and the Oracle budget alert still exists |
