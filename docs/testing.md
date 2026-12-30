# Verification plan

[Architecture](architecture.md) · [First release](v0.1.md) · [Workflow](workflow.md)

P1.1 establishes the real build, xUnit and launch commands in the root README. Each task should add a check that would fail if its central rule were removed.

## Fast checks for each change

- Run the smallest relevant fixture, then the project tests. Report the commands, environment and failures.
- Compare two runs with the same seed, settings, definition versions and ordered commands. Compare canonical state in stable ID order, excluding frame timing and other presentation data.
- Once P1.6 exists, run an uninterrupted world and one saved and resumed at the same tick. Include a pending event, shipment or build when the feature exists. Compare state and event sequence at the same final tick.
- For the client, pause on a known tick, pan and zoom, inspect an entity and compare with the runner. Check display scaling, selection after movement and empty or missing entities.
- Check bad inputs, unavailable resources, empty populations and disconnected maps where relevant.

## Accounting checks

| Quantity | Reconciliation over a period |
| --- | --- |
| Residents | Opening residents + births + arrivals − deaths − departures |
| World population | Residents + travellers, counting each living person exactly once |
| Goods per item | Opening stock + extraction + recipe output − inputs − consumption − recorded losses, adjusted for boundary transfers |
| Cash | Opening balances + explicit issuance − retirement, including treasuries and escrow |
| Labour | Assigned hours cannot exceed available hours, including travel and military service |
| Land | Occupied footprints remain legal and exclusive except where infrastructure explicitly permits sharing |

Count cargo in transit and work in progress once. Reservations reduce spendable or available quantities while leaving physical totals unchanged. A market sale changes ownership. A delivery changes location. Test both transitions and a cancellation.

## Experiments by milestone

| Scenario | Compare | Evidence |
| --- | --- | --- |
| River valley | Same terrain with and without a crossing | Route cost, traffic, building sites |
| Failed harvest | Normal yields vs a recorded shock | Grain stock, food prices, unmet meals and migration |
| Mine opening | Equal skill pools at different offered wages | Farm labour, output, household earnings |
| Cut road | Remove one bridge during transit | Reroute, delay or stranded cargo with conserved totals |
| Mobilisation | Same town with and without a levy | Available workers, payroll, provisions and output |
| Loading history | Resume before a major event | One event with the correct cause and date on each timeline |

Use controlled fixtures for strict expectations. In an open world, check invariants and explain differences instead of forcing a particular winner or city layout.

## Long-run evidence

Maintain small fixed seeds and rotate exploratory seeds. At release time run the [century scenario](v0.1.md). Record configuration, seed, build, hardware, simulated dates, throughput, peak memory, population, stocks, prices and event counts. Capture the first divergent tick, minimal reproduction and relevant ledger entries on failure. Retain a regression fixture after a fix.

## Phase 1 replay matrix

Use the [canonical encoding](simulation-contract.md) and the [2 × 2 view](view-contract.md), plus a hand-built basin, plateau, disconnected islands and generated seeds 0, 42 and 8760. Compare repeated runs within one process, fresh processes and matching Windows and Linux x64 builds. Record unavailable combinations. For generated terrain commit reference digests after review. Explain and version any changed reference.

Before P1.6 compare uninterrupted runs and in-memory checkpoints. From P1.6 each authoritative feature includes its own serialisation, corruption checks and continuation test in the same change.

For P1.6 add a test-only system. Every tick it draws using the world seed, tick, subject 7, test domain 0, slot 0 and retry 0. XOR the result into a saved 64-bit accumulator. Allocate a test ID every third tick. At tick 19 schedule work for tick 25. Save at tick 23 and exit. In a fresh process compare tick 24's draw, next allocated ID, tick 25 event and tick 168 accumulator and hashes against the uninterrupted run. Omit the accumulator in a negative fixture and require rejection or detected divergence. Verify corrupt payloads, unknown versions and an interrupted temporary write leave the previous save loadable.

## Performance checkpoints

Provisional budgets are hypotheses. Record Release configuration, versions, CPU, RAM, OS, storage and settings. On the same machine warm up once and report five samples, median time, worst time and peak process resident memory. Separate generation, stepping, save and loading. Measure headless throughput without rendering or per-tick diagnostics.

| Checkpoint | Workload | Initial budget |
| --- | --- | --- |
| P1.6 | Seed 42, 512 × 512, local disk | Median generation ≤5 s, median save ≤1 s, peak ≤1 GiB |
| P2.6 | Same dimensions, synthetic 10,000 residents across five sites, 720 ticks with food and travel | Median ≥50 ticks/s, peak ≤2 GiB |
| P3.6 and P4.6 | Repeat with markets, then trade active | Report change against P2.6 and verify active population and work counts |

At P2.6 also time a smaller naturally growing population. Record residents, journeys and completed work so an idle or dying fixture cannot masquerade as a speedup. At P4.6 time the separate 876,000-tick century scenario. At 50 ticks/s that is about 4 hours 52 minutes. Keep long runs separate from fast checks. Replace estimates with reviewed baselines on named hardware and explain any target change.
