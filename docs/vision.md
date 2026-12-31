# Vision and Scope

## Problem

The family tracks income, budget allocation, expenses and savings in a Google Sheet (one tab per
month, rubros as rows, days as columns). It works, but:

- Logging an expense means opening the sheet, finding the right row and day, and editing a formula.
- Individual purchases are lost: a cell like `=45000+12000` keeps the amounts but not the merchant,
  the account used, or who paid.
- Analysis is limited to what the formulas were built for.

## Goal

An app that:

1. Makes logging an expense take seconds — and, on Android, happen **automatically** from bank
   notifications.
2. Keeps the familiar Category → Concept → Rubro structure, editable at any time.
3. Ties every expense to the family budget (percent of income per category, with carry-over).
4. Grows into dashboards, net-worth tracking, investment tracking (XIRR) and actionable insights.

## Users

- One **household**, up to 3 members, all on **Android**, plus browser/Windows access.
- **One shared family budget**: all income goes into one pot, all allocations come from the total
  income, all expenses come out of it. Each movement records who logged it.

## Non-goals (for now)

- iOS support.
- Multi-household / public product. This is a family tool.
- Full offline-first sync with conflict resolution (an outbox is enough, see decisions).

## Roadmap (draft)

| Phase | Scope |
| --- | --- |
| **0. Foundations** | Repo restructure, Postgres schema, API skeleton, auth for 3 users, Docker Compose, deployment, backups |
| **1. MVP — replace the sheet** | Category tree CRUD, income entries, monthly budget %, manual movements, carry-over, monthly view, import of the existing spreadsheet history |
| **2. Android app + capture** | MAUI Android head sharing the UI; offline outbox; notification listener in "record raw" mode for all banks; first bank parser; review inbox; merchant → rubro memory; signed APK releases with in-app update check |
| **3. Dashboards** | Year view (rubro × month, averages, shares), budget vs actual, trends, per-member views |
| **4. Wealth** | Accounts and balances, net-worth statement, investment accounts with contributions + valuations and XIRR (per account and for the combined portfolio), monthly savings allocation helper |
| **5. Smarts** | Fast text classifier for categorization (trained on own data), optional self-hosted LLM, insights and alerts |

Phases 3–5 are intentionally loose and will be refined once the MVP is in daily use. Phase 3 starts with
«Resumen» and its year view (D34). Phase 4 is «Patrimonio» (D35): the net-worth statement and the investments tracker
first, the savings allocation helper last; goals and earmarked money aren't built (the user's choice, D35).
