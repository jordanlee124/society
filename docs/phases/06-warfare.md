# Phase 6 — Warfare

[Roadmap](../roadmap.md) · [Architecture](../architecture.md) · [Testing](../testing.md) · [Workflow](../workflow.md)

Requires phase 5. Integrate campaigns with existing production, population, diplomacy and transport.

## Relevant specifications

[War, supply and recovery](../systems/warfare.md) · [Diplomacy and treaties](../systems/diplomacy.md) · [Regional trade and logistics](../systems/trade.md) · [Jobs and the labour market](../systems/employment.md) · [Settlement expansion and territorial control](../systems/territory.md)

## Tasks

- [ ] **P6.1 — War aims and mobilisation** (after P5.5)
  - Add the [smithy spear recipe](../systems/production.md) and issue records. Evaluate disputes, alternatives and costs. Recruit eligible people, assign leaders, suspend civilian shifts and requisition available equipment.
  - **Verify** — Compare output before and after a levy. Prevent duplicate recruits and unfunded purchases.

- [ ] **P6.2 — Supply and campaigning** (after P6.1)
  - Implement scouting, movement, payroll, morale, provisions, reinforcement, supply routes and attrition.
  - **Verify** — Block a route and follow reserves through shortages. Verify carried supplies cover only the expected duration.

- [ ] **P6.3 — Battles, raids and sieges** (after P6.2)
  - Resolve army-level engagements with terrain, leadership, fortifications, supply, seeded variation, losses and retreat.
  - **Verify** — Replay the same encounter and reconcile deaths, wounded, captives, survivors and equipment.

- [ ] **P6.4 — Occupation and peace** (after P6.3)
  - Evaluate war goals and peace offers. Distinguish occupation from sovereignty. Apply treaty changes and demobilise.
  - **Verify** — End a war without annexation. Verify returning workers and remaining obligations.

- [ ] **P6.5 — Recovery and records** (after P6.4)
  - Connect displacement, destroyed infrastructure, debt, reconstruction, campaign summaries and history.
  - **Verify** — Resume a siege from a save and compare its outcome. Audit refugees, damaged property and rebuilding costs.

## Phase demonstration

Explain a campaign from the original grievance through supply, battle, negotiations and civilian recovery. Compare the cost of victory with the pre-war economy.
