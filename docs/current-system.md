# The System Being Replaced

The family tracks money in a spreadsheet. This page describes the general structure
and logic the app has to reproduce. Real figures and personal details stay out of the repo
(see `docs/private/`, which is gitignored).

## Parts of the spreadsheet

| Part | Purpose |
| --- | --- |
| **Monthly tabs** (one per month) | Daily expense log |
| **Year summary** | Totals per rubro and month, actual vs target, accumulated carry-over |
| **Budget** | Monthly income, % allocation per category, target amounts |
| **Savings** | Monthly balance snapshots of savings and investment accounts, emergency-fund goals |
| **Net worth** | Monthly statement of assets and liabilities |

## Expense log

- Rows follow the **Category → Concept → Rubro** tree (a handful of categories, a few dozen rubros).
  Columns are the days of the month.
- Several purchases on the same day and rubro end up as one formula (e.g. `=45000+12000`), so
  merchant, account and payer are lost.
- Negative values are refunds.
- Savings contributions are logged as outflows under a dedicated savings category.

→ **App:** one `Movement` per purchase (date, amount, rubro, member, account, merchant, note,
source = manual / notification / import). When importing, `=a+b` formulas can be split into
separate movements.

## Budget

- Income is entered per month and per earner, plus other income.
- One **percentage per top-level category** per month, summing to 100%.
- Target per category = total income × percentage.

→ **App:** `IncomeEntry` (member, source, date, amount), `BudgetAllocation` (month, category, %).

## Year summary and carry-over

- A rubro × month matrix with yearly totals, monthly averages, and each category's share of the total.
- **Carry-over:** each month's target plus last month's difference (target − actual), per
  top-level category. Each year restarts from manually entered opening balances.

→ **App:** carry-over computed continuously, with no manual yearly reset. The year matrix is the
first dashboard.

## Savings and net worth

- Monthly balance snapshots per account. The month-over-month change mixes contributions and returns.
- Emergency-fund goals expressed as N months of spending.
- Net worth = liquid accounts + investments + fixed assets − liabilities, all entered by hand.

→ **App (phase 4):** `Account`, `Valuation` (account, date, balance), with contributions and
withdrawals as cash flows. XIRR per account and overall comes from cash flows plus the latest
valuation.

## Investments workbook

A second workbook, based on a common investment-tracker template:

- **One tab per investment account.** Each row is a date, an amount invested (negative = withdrawal)
  and the account's total value. Invested total, gain, % gain and XIRR are computed from those rows.
  A "value check" row (no contribution) is usually followed by a contribution row on the same day.
- **Summary:** per-account totals and XIRR, and a portfolio figure that is a value-weighted average of
  the per-account XIRRs.
- **Allocation helper:** splits the month's savings across providers and portfolios in proportion to
  their XIRR.
- **Goals:** money earmarked by purpose, checked against account balances; a planned large purchase
  broken into parts; a small loans section.

→ **App (phase 4):** `accounts` with their records (values and contributions, `account_entries`); XIRR computed per account and for
the true combined portfolio (from all cash flows together); no goals (D35); an allocation helper with
proportional-to-return and fixed-target options. See [data-model.md](data-model.md).

## Implications for the data model

1. Keep the three-level tree. Budgets attach to top-level categories (D14).
2. Movements need fields the spreadsheet never had: merchant, account, member, source.
3. A savings contribution is both a budget outflow and an investment cash flow (D14).
4. Carry-over is per top-level category and continuous (D14).
5. `Account` should be a first-class entity early: it's used for bank accounts, investments and
   net worth, and for detecting transfers between the family's own accounts.
