# Phase 2 — First settlements

[Roadmap](../roadmap.md) · [Architecture](../architecture.md) · [Testing](../testing.md) · [Workflow](../workflow.md)

Requires Phase 1. Keep task IDs stable. Implement in the order below. Every task owns its save fields, validation, inspection and fresh-process replay check. Start with one camp and household subsistence. Paid work and regional trade come later.

## Relevant specifications

[Founding rules](../founding.md) · [Balance and roster](../phase-2-balance.md) · [People](../systems/population.md) · [Towns](../systems/settlements.md) · [Paths](../systems/roads.md) · [Environment](../systems/environment.md) · [Production](../systems/production.md) · [History](../systems/history.md)

## Tasks

- [x] **P2.1 — Founders and site selection** (after P1.6)
  - Implement the [founding scenario](../founding.md), its versioned catalogue, household stocks, typed family links, scored selection and tick-zero history. Include the runner query and both hosts' save and load paths.
  - **Verify** — Run the [founding checks](../testing.md#p21-founding-checks), including failure, replay and conservation. Confirm the settlement and history records agree. [GitHub Actions](../../.github/workflows/checks.yml) runs the tests on Linux x64 and Windows x64 and continues each system's founded and failed saves on the other. `Checks/FoundingCheck.tscn` passed in a rendered Linux window. The Windows window is still to be tested.

- [x] **P2.4 — Walking, paths and first visible camp** (after P2.1)
  - Follow the [walking contract](../walking.md) for two daily woodland surveys, fords, time budgets, path wear and saves. Show [within-hour routes](../view-contract.md). P2.2 replaces the surveys with subsistence work. Until then leave goods untouched.
  - **Verify** — Compare used and unused paths, blocked access and a resumed journey. Demonstrate the [camp and walkers](../view-contract.md#p24-first-camp) in a rendered window before integrating subsistence. The automated tests cover the [evidence list](../walking.md#evidence-before-p22), and the cross-platform comparison continues trips saved part-way. `Checks/WalkCheck.tscn` follows the seed 7 walkers in a rendered Linux window until the first path forms at tick 106. The Windows window is still to be tested.
  - **Follow-ups** — From Codex's review of PR 9. The review gave the three topics. The details below are Claude's reading of the code, to be checked against Codex's findings.
    - Ford rendering. `MapCanvas` draws the path layer above the river layer, so a path that fords a river covers the water like a bridge. Show the water at the crossing and add a rendered check, since no capture has one yet.
    - Premature path discount. Fixed in P2.2. Trips are priced by the paths that existed at dawn, which are [saved](../subsistence.md#saved-records), so the reader can check the price even when passes reach the cap.
    - Population indexing. Reads by area stay local, but `MovementIndex` compares every person with the last tick whenever anyone moves, and `WorldState.Move` checks every ID. Pass on only the people who changed, and measure it in the P2.6 benchmark with 10,000 residents.

- [ ] **P2.2 — Food, fuel and seasons** (after P2.4)
  - Follow [subsistence](../subsistence.md) and the [version 3 catalogue](../phase-2-balance.md#p22-catalogue-for-implementation). Replace surveys with household trips for gathering food, fishing, gathering firewood and farming. Charge travel and waiting. Track cargo, seed, meals, fuel, spoilage and seasonal changes.
  - **Verify** — Reconcile the [worked camp](../subsistence.md#worked-camp), dry and tool-free variants, a longer commute, fresh-process saves and the [two-year trials with and without sowing](../subsistence.md#acceptance-runs-and-handoff). Keep all stocks nonnegative.
  - **Status** — Built and awaiting review. The worked camp matches at every checkpoint and the [observed runs](../subsistence.md#observed-runs) record all five regions. Linux windows are checked. The Windows window is still to be tested.

- [ ] **P2.3 — Plots and construction** (after P2.2 and P2.4)
  - Respect [field claims](../subsistence.md#fields) and introduce logs with their first construction use. Use traffic in siting, connect homes to routes and evaluate shelter and storage demand. Reserve legal plots and inputs, deliver materials and advance builder hours. Draw construction progress and completed buildings as they appear.
  - **Verify** — Compete for one site and delay a timber delivery. Verify beds appear only on completion. Compare rendered footprints with saved reservations.

- [ ] **P2.5 — Demography and household needs** (after P2.2 and P2.3)
  - Extend existing family records with births, household formation, health changes and death. Persist kinship and resource claims.
  - **Verify** — Reconcile births and deaths. Test a death during construction and sustained hunger.

- [ ] **P2.6 — Village inspection and continuity** (after P2.5)
  - Connect household and town inspectors, event histories and the [early 10,000-person benchmark](../testing.md). Review the whole growing village in motion.
  - Revisit the 3,000 m² field cap and the [households that stay poor on seed 0](../subsistence.md#what-the-runs-show) using household seed reserves, missing meals and harvest labour from P2.2.
  - Future improvement. Beside the recorded runner-up, which is often the next cell, show the best alternative at least 2 km from the camp. The founding decision and its saved evidence stay as they are.
  - **Verify** — Follow a missed meal to its cause. Resume an unfinished house and compare completion dates. Inspect a walk around a corner and record throughput and peak memory.

## Parallel work on P2.1

The coordinator first publishes the record types, immutable view shape, factory signature, catalogue path and a small expected result. Agree on file ownership before simultaneous edits. The coordinator integrates the combined work and hands the diff and results to review.

| Owner | Scope |
| --- | --- |
| Coordinator | Shared Core types, ID allocation, tick-zero entry point, canonical writer and reader, versions, project files, host wiring, headless CLI and CI |
| `society-simulation` | Founding and ranking under `Settlements/`, roster and household creation under `Population/` and `Households/`, catalogue validation and `data/phase2.json` |
| `society-tests` | Independent fixtures, refusal cases, conservation and continuation tests under `tests/Society.Tests/` |
| `society-client` | After the view is agreed, Godot scenario feedback and checks. At P2.4 add camp, walkers and selection. Leave the main scene and project settings with the coordinator |
| `society-review` | Read the complete diff and supplied test results. Check the two start outcomes, record ordering, ownership and replay |

The [balance checklist](../phase-2-balance.md#later-additions-to-the-same-catalogue) identifies decisions due before each later task. Resolve those in their own briefs. Keep all boxes open until implementation passes its checks.

## Phase demonstration

Run favourable and difficult sites from small founding groups. Show the conditions that support growth towards several hundred residents or explain decline. No scripted population increases.
