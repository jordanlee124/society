# Phase 3 — Local economy

[Roadmap](../roadmap.md) · [Architecture](../architecture.md) · [Testing](../testing.md) · [Workflow](../workflow.md)

Requires phase 2. Agree on units, inventory reservations and settlement of transfers before parallelising production and markets.

## Relevant specifications

[Markets, businesses and wealth](../systems/economy.md) · [Goods and production chains](../systems/production.md) · [Jobs and the labour market](../systems/employment.md) · [Organic towns and building placement](../systems/settlements.md) · [Player experience and inspection](../systems/observer.md)

## Tasks

- [ ] **P3.1 — Ledger and ownership** (after P2.6)
  - Implement the [opening issuance and succession rules](../systems/economy.md), household and firm ownership, initial capital, wallets, stock transfers, reservations and receipts. Reuse phase 2 inventories.
  - **Verify** — Reject double spending, negative quantities and insufficient stock atomically. Reconcile opening balances.

- [ ] **P3.2 — Production chains** (after P3.1)
  - Load validated recipe definitions, tools, equipment and batch work. Persist lot ancestry and quantities through mixed batches. Implement grain to bread, timber to planks and ore to tools. Extend to the starter catalogue.
  - **Verify** — Test missing fuel, competing batches and a save during processing.

- [ ] **P3.3 — Local markets** (after P3.1)
  - Add leases, rent, arrears, household budgets, bids, offers, partial fills, local prices, shortages and unmet demand.
  - **Verify** — Reproduce both loaf purchases in the economy spec. Check an empty market and stock release.

- [ ] **P3.4 — Jobs and payroll** (after P3.1)
  - Model postings, worker matching, shifts, skills, wages, commutes and the option to retain subsistence work.
  - **Verify** — Change mine wages and inspect farm labour. Reject overlapping shifts and unfunded payroll.

- [ ] **P3.5 — Firms and investment** (after P3.2, P3.3, P3.4)
  - Connect hiring, costs, sales, profits, construction demand, business creation, expansion, closure and asset recovery.
  - **Verify** — Run a profitable bakery and a failing one. Test succession after an owner dies. Account for workers, cash and outstanding orders after closure.

- [ ] **P3.6 — Economic inspection** (after P3.5)
  - Add graphs for stocks, prices, wages and jobs. Expose transaction trails and save all commitments.
  - **Verify** — Follow one meal to a harvest and payroll. Reload with open orders and compare future fills. Repeat the P2.6 benchmark with active markets.

## Phase demonstration

Apply a harvest shock and explain the observed change in food affordability, employment and investment. Reconcile physical and financial balances.
