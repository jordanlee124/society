# Phase 2 — First settlements

[Roadmap](../roadmap.md) · [Architecture](../architecture.md) · [Testing](../testing.md) · [Workflow](../workflow.md)

Requires phase 1. P2.4 comes before P2.3 to support physical deliveries. Every task owns its save fields and replay check. Begin with one settlement and household subsistence. Paid work and regional trade come later.

## Relevant specifications

[People, households and migration](../systems/population.md) · [Organic towns and building placement](../systems/settlements.md) · [Paths, roads and crossings](../systems/roads.md) · [Environmental change](../systems/environment.md) · [Goods and production chains](../systems/production.md) · [History and the passage of time](../systems/history.md)

## Tasks

- [ ] **P2.1 — Founders and site selection** (after P1.6)
  - Create households with initial people and supplies. Choose legal sites using a scored breakdown. Emit a founding record.
  - **Verify** — Reproduce a viable river start and an all-water rejection. Sum founders and stock.

- [ ] **P2.2 — Food, fuel and seasons** (after P2.1)
  - Implement manual gathering, fishing, planting, harvesting, logging, reserves, meals and seasonal variation. Add basic inventories and work allocation.
  - **Verify** — Compare normal and dry seasons. Ensure stocks never go negative and a tool-free start can eat.

- [ ] **P2.4 — Walking and paths** (after P2.1)
  - Connect founding camps and resource sites over passable land. Track movement, wear and [within-hour routes](../view-contract.md).
  - **Verify** — Repeat trips, compare a used and unused path, and check unreachable destinations.

- [ ] **P2.3 — Plots and construction** (after P2.2, P2.4)
  - Use traffic in siting, connect new homes to routes and evaluate shelter and storage demand. Reserve legal plots and inputs, deliver materials and advance builder hours.
  - **Verify** — Compete for one site and delay a timber delivery. Verify beds appear only on completion.

- [ ] **P2.5 — Demography and household needs** (after P2.2, P2.3)
  - Model ageing, dependants, births, household formation, health and death. Persist kinship and resource claims.
  - **Verify** — Reconcile births and deaths. Test a death during construction and sustained hunger.

- [ ] **P2.6 — Village inspection and continuity** (after P2.4, P2.5)
  - Render growing buildings, paths and walking residents. Connect household and town inspectors, event history and the [early 10,000-person benchmark](../testing.md).
  - **Verify** — Follow a missed meal to its cause. Resume an unfinished house and compare completion dates. Inspect a walk around a corner and record throughput and peak memory.

## Phase demonstration

Run favourable and difficult sites from small founding groups. Show the conditions that support growth towards several hundred residents or explain decline. No scripted population increases.
