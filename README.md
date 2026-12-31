# Teddy

[![CI](https://github.com/jhonathann/Teddy/actions/workflows/ci.yml/badge.svg)](https://github.com/jhonathann/Teddy/actions/workflows/ci.yml)

A family budgeting app: shared monthly budget, a Category → Concept → Rubro tree, quick expense
logging, and automatic expense capture from Android bank notifications (in progress).

> **Status:** in use; what is done and what is left is in [`docs/README.md`](docs/README.md). The code is still named
> `BudgetManager`, the app's first name (#116). The earlier prototype (.NET MAUI + Azure Cosmos DB) is preserved
> at tag [`v0-prototype`](../../tree/v0-prototype).

## Stack

- **Backend:** ASP.NET Core API, EF Core, PostgreSQL, in Docker Compose
- **Web / Windows:** Blazor WebAssembly PWA
- **Android:** .NET MAUI Blazor Hybrid (UI shared with the web, plus a notification listener)

## Getting started

```sh
dotnet build
dotnet test
```

See [docs/development.md](docs/development.md) for the workflow.

## Docs

Vision, decisions and architecture live in [`docs/`](docs/README.md).
