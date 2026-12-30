# Target Architecture

```
 Android phone                          Browser / Windows
 ┌──────────────────────────────┐       ┌──────────────────────────────┐
 │ MAUI Blazor Hybrid app       │       │ Blazor WebAssembly PWA       │
 │  • shared Razor UI           │       │  • shared Razor UI           │
 │  • notification listener     │       │  • outbox (IndexedDB)        │
 │  • outbox (a file)           │       └──────────────┬───────────────┘
 └──────────────┬───────────────┘                      │
                │            HTTPS (JSON API)          │
                └──────────────────┬───────────────────┘
                                   ▼
 VM (cloud or home) — Docker Compose
 ┌─────────────────────────────────────────────────────────────────────┐
 │ Caddy (reverse proxy, automatic HTTPS)                              │
 │   └─► ASP.NET Core API (+ serves the PWA files)                     │
 │          ├─► PostgreSQL (internal network only)                     │
 │          ├─► background jobs (recurring tasks)                      │
 │          └─► Ollama (optional, later: local AI model)               │
 │ Host (not a container): nightly backup, restic → off the VM (D27)   │
 └─────────────────────────────────────────────────────────────────────┘
```

## Components and their Django-world equivalents

| Role | Our choice | Django equivalent | Why this one |
| --- | --- | --- | --- |
| Reverse proxy + HTTPS | **Caddy** | Nginx + Certbot | Gets and renews certificates automatically; tiny config |
| App server | **Kestrel** (built into ASP.NET Core) | Gunicorn / Uvicorn | Comes with .NET |
| Web framework / API | **ASP.NET Core Minimal APIs** | Django + DRF | Same language as the clients; shared DTOs |
| ORM + migrations | **EF Core** + migrations | Django ORM + `makemigrations` / `migrate` | Standard in .NET |
| Auth | **ASP.NET Core Identity** or Google OAuth | `django.contrib.auth` / django-allauth | Pending (O3) |
| Admin panel | none built in | Django admin | Known gap; maybe a small admin page or direct SQL client |
| Background jobs | **`BackgroundService`**, later **Hangfire** if needed | Celery workers | Start without extra infrastructure |
| Scheduled jobs | Hangfire recurring jobs / **Quartz.NET** | Celery Beat | Month rollover, recurring bills (backups run on the host: D27) |
| Message broker | none (Hangfire can store jobs in Postgres) | Redis / RabbitMQ | One less container |
| Realtime (optional) | **SignalR** | Django Channels | Live updates between family devices |
| Frontend | **Blazor** (WASM + Hybrid) | Django templates / HTMX / React | One UI for web and Android |
| Containers | **Docker Compose** | same | Host-agnostic |

## Code structure (D25)

```
src/
  BudgetManager.Domain/          entities and rules, no dependencies       ≈ models.py (fields + methods)
    Categories/  Budgeting/  Movements/  Members/  Accounts/  Wealth/
  BudgetManager.Contracts/       requests/responses (HTTP; import files, D30) ≈ DRF serializers (the shape only)
    Auth/   <feature>/
  BudgetManager.Infrastructure/  EF Core, Postgres, services using them   ≈ managers, querysets, services.py
    Persistence/ (DbContext, migrations)   Auth/   <feature>/
  BudgetManager.Api/             endpoints                                 ≈ urls.py + views
    Hosting/ (host setup, middleware)   Auth/   <feature>/
  BudgetManager.Admin/           server-side tool                          ≈ management commands
  BudgetManager.Import/          local reader for the spreadsheet import   ≈ a one-off script (D30), never deployed
  BudgetManager.Ui/              shared screens (Razor, MudBlazor)         ≈ templates
    Shell/ (layout, navigation, routes, the app-wide pieces: D29's return, D6's connection and device memory)   <feature>/
  BudgetManager.Web/             the browser app (PWA): mounts Ui           ≈ the site that serves the templates
  BudgetManager.Mobile/          the Android app (MAUI): mounts Ui (D32)    ≈ the same templates, in a phone app
```

A request flows Api → Infrastructure service → Domain rules, and the database is touched only in
Infrastructure. The apps' screens (Ui, Web) reference Contracts and Domain, never Infrastructure or Api (the Android app, Mobile, only Ui), and the API serves the web app's files (D28). The architecture tests fail CI (`build-and-test`) when code breaks these rules, much like
`import-linter` contracts in a Django project.

## Data portability

Postgres is standard. Moving hosts = `pg_dump` on the old VM, `pg_restore` on the new one (minutes at
our size), or move the Docker volume. With our own domain, clients don't notice the move: point the
DNS record at the new IP.

## Hosting options (researched 2026-12-11; re-check before deciding)

| Option | Cost | Specs | Caveats |
| --- | --- | --- | --- |
| Oracle Cloud Always Free (Arm) | Free | Reportedly cut in mid-2026 from 4 OCPU / 24 GB to **2 OCPU / 12 GB** (sources conflict) | Idle instances can be reclaimed (low CPU/network/memory over 7 days, which describes our app); reports of sudden account bans; Bogotá region exists (single availability domain), capacity unknown; home region is fixed at signup |
| Google Cloud e2-micro | Free | 2 shared vCPU, **1 GB RAM**, US regions only | Tight for API + Postgres; no room for a local AI model |
| AWS | Credits only | — | Since mid-2025, new accounts get credits for up to 6 months, not a permanent free VM |
| Hetzner Cloud | ~€5.50–6/month | 2 vCPU / 4 GB (CX23 / CAX11) | Prices raised June 2026; reports of limited availability for new customers (late 2026) |
| Home server | Hardware + power | Whatever you own | Your uptime and backups; expose with Cloudflare Tunnel (free, needs a domain on Cloudflare DNS) or keep private with Tailscale |

**Decision (D23):** Oracle Cloud Always Free (Arm VM, home region Bogotá), upgraded to Pay As You Go
with a $1 budget alert, and **nightly off-site backups** (D27, to Backblaze B2), so losing the free VM is a short
restore rather than a disaster. Hetzner is the fallback.

## DNS and domain

- **DNS** maps a name to the server's IP. The DNS service itself is free (e.g. Cloudflare).
- **The domain name** is rented yearly. **Decision (D24): `jhonathann.com`** at Cloudflare Registrar
  (~$11.17/year), DNS on Cloudflare's Free plan. **D26:** the app and API share `budget.jhonathann.com`,
  DNS only (no Cloudflare proxy).
- A name is required for HTTPS certificates, and installing a PWA requires HTTPS.

## Security baseline

1. HTTPS everywhere (Caddy, Let's Encrypt).
2. Firewall: only 80/443 and SSH public; SSH locked down as in D26 (deploys come over SSH).
3. Postgres only on the internal Docker network.
4. Real authentication, every endpoint authorized, only the 3 family accounts allowed.
5. Secrets only on the server (env file), never in client builds.
6. Automatic OS security updates; images rebuilt periodically.
7. Request bodies are limited to 64 KB (`RequestLimits`, #20): the API takes small JSON contracts, and pairing
   is anonymous. An endpoint that takes uploads one day raises its own limit.
8. Encrypted nightly backups stored off the VM (restic to Backblaze B2, D27), with a tested restore.
9. ~~Retire the prototype's Cosmos DB account~~. Done: the account was deleted (#17), so the key in old builds is dead.
