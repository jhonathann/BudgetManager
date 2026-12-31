# Teddy — Project Docs

Planning and decision records for Teddy (BudgetManager until #116; the code still has that name).
The goal: replace the family's Google Sheets budget with an app that makes day-to-day expense logging
effortless and turns the data into useful dashboards and, later, insights.

| Doc | What it covers |
| --- | --- |
| [vision.md](vision.md) | Goals, users, scope, and the phased roadmap |
| [decisions.md](decisions.md) | Decision log: what was decided, why, and what is still open |
| [architecture.md](architecture.md) | Target stack, components, hosting and security |
| [stack.md](stack.md) | Inventory: every technology, tool and outside service, with costs, status and where it's configured |
| [current-system.md](current-system.md) | How the spreadsheet being replaced works, and how each part maps to the app |
| [data-model.md](data-model.md) | Database tables, relationships, and what is calculated rather than stored |
| [development.md](development.md) | How to build, test and ship a change: commands, layout, GitHub Flow, CI |
| [deployment.md](deployment.md) | The production server: setup from a new VM, deploys, rollbacks, troubleshooting |

## Status (2026-12-31)

- In use, on the web and on Android. Phases 0, 1 and 4 are done, and phase 3 but for per-member views and
  longer trends (D34). What is left of phase 2 is mostly turning the bank notifications the phones capture into
  movements; its milestone has the rest ([vision.md](vision.md) has the phases).
- The earlier MAUI + Cosmos DB prototype is preserved at tag `v0-prototype`. Its domain ideas
  (category tree, soft deletes, carry-over) carry over into the rebuild.

## Conventions

- Domain terms keep the family's vocabulary: **Category → Concept → Rubro** (three-level tree),
  **Movement** (a single expense or income entry).
- This repo is public. Never commit real financial data or personal details: `*.xlsx`, `*.csv` and
  `docs/private/` are gitignored. Test fixtures use made-up values.
- The prototype is preserved at tag `v0-prototype`.
