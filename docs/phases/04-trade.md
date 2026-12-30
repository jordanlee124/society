# Phase 4 — Connected settlements

[Roadmap](../roadmap.md) · [Architecture](../architecture.md) · [Testing](../testing.md) · [Workflow](../workflow.md)

Requires phase 3. This phase completes the proposed [v0.1 scope](../v0.1.md).

## Relevant specifications

[Regional trade and logistics](../systems/trade.md) · [Paths, roads and crossings](../systems/roads.md) · [People, households and migration](../systems/population.md) · [Organic towns and building placement](../systems/settlements.md) · [Settlement expansion and territorial control](../systems/territory.md) · [Player experience and inspection](../systems/observer.md)

## Tasks

- [ ] **P4.1 — Multiple markets** (after P3.6)
  - Found several towns with distinct endowments and local markets. Exchange dated price information using reachable connections.
  - **Verify** — Compare local prices and verify a distant market cannot consume source stock directly.

- [ ] **P4.2 — Freight and routes** (after P4.1)
  - Implement the [cart recipe and cargo limits](../systems/production.md), render loaded and stopped carts using recorded paths, and add loading, transit, unloading, costs, capacity and rerouting.
  - **Verify** — Inspect a halted cart and compare warm and cold route caches. Interrupt a journey and reconcile cargo after save and resume.

- [ ] **P4.3 — Merchant decisions** (after P4.2)
  - Select expected profitable trips. Buy, carry, offer, sell and report realised profit and unsold goods.
  - **Verify** — Exercise a profitable route, insufficient capital and a destination price fall.

- [ ] **P4.4 — Road investment** (after P4.2)
  - Compare traffic savings with construction cost. Fund upgrades and bridges from explicit contributors. Update routes and frontage.
  - **Verify** — Compare before and after a bridge. Remove the crossing and inspect delayed deliveries.

- [ ] **P4.5 — Migration and founding** (after P4.2)
  - Compare household opportunities, move people and supplies, and permit funded expeditions to suitable new sites.
  - **Verify** — Reconcile residents and travellers. Check an isolated site, blocked route and failed expedition.

- [ ] **P4.6 — First release verification** (after P4.3, P4.4, P4.5)
  - Complete starter content, trade and population views, time controls, history and save coverage. Run the release experiments.
  - **Verify** — Record century replay results and a separate 10,000-person benchmark. List any missed targets explicitly.

## Phase demonstration

Watch a regional economy develop. Inspect why towns specialise, why households move and which routes survive a disruption. Attach reproducible evidence to the release assessment.
