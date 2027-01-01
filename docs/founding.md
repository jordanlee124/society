# P2.1 · Founders and site selection

[Phase 2](phases/02-settlements.md) · [Balance and roster](phase-2-balance.md) · [Simulation rules](simulation-contract.md) · [Save contract](save-contract.md)

P2.1 answers one question. Given a surveyed region and one arriving group, where can they make camp, and why? This is a specification for the first Phase 2 implementation. Phase 1 on `b890234` implements terrain, site data and saves.

## When the world starts

Use an explicit `--scenario founders` for the runner and the same game user argument after Godot's `--`. Allow generated terrain options. Reject combinations with `--load` or `--fixture`. Keep ordinary terrain generation, the tiny fixture and the replay probe free of automatic settlement. Both hosts call `WorldState.CreateFounders(ulong seed, TerrainMap terrain, TerrainSettings? settings)` before `WorldSimulation.CreateStandard`. The factory accepts hand-built terrain for tests. Publish the result paused at tick 0 in Godot. P2.4 makes this start visible.

The group surveyed the region before play. Evaluate the whole bounded map once. Its first in-world position is the winning cell centre, `(column × 10000 + 5000, row × 10000 + 5000)` cm. There is no earlier on-map position, travel, work, free path wear or elapsed hour. Later expeditions must travel from their real origins.

Build the candidate world privately before exposing it to a host. On success create one settlement with a temporary camp, households, people, stock and one founding event as a single initialisation. A camp is a point of assembly. The camp cell is occupied for later founding attempts. It grants no finished house or permanent plot. On failure keep the terrain with zero population, empty stock and a single failure event. Show the reason. Never reroll or place a fallback camp. Only the event consumes an ID on failure. Both results are valid, saveable starts. Loading restores them directly. No initialiser runs during load, host attachment or stepping.

## One decision rule

1. Use the merged `SiteMap.Of(terrain)` once. The [geography score](systems/world.md) remains the source for water, food, ground, trade and flood risk. Keep its integer rounding and its published `SiteScore.TotalPpm` unchanged. The founder decision below uses that total exactly once.
2. Estimate access to wood with a multi-source breadth-first search from every walkable `forest` cell. Traverse cells with non-null `WalkSeconds` north, east, south, west at 10,000 cm per step. No diagonals or wrapping. A forest source has distance 0. Unreachable distance is null. This uses the same coarse connectivity as Phase 1 freshwater distance. P2.4 checks actual crossings and trip time before anyone can collect wood. An estimate never transfers goods.
3. Reject each cell once, at the first matching condition below. Count every reason, including zero counts. The occupied set is empty for the first group. A test can reserve a cell before selection.
4. Rank the survivors by descending `foundingPpm`. For exact ties use the lowest unsigned `KeyedRandom.Draw(seed, 0, cellIndex, 7, 1, 0)`, then the lowest row-major index on a draw collision. Register domain 7 as `FoundingSiteTies`. Slot 1 identifies this first group. Do not allocate IDs while evaluating candidates.
5. Keep the first two distinct cells in rank order and the rejection counts. If there are no survivors emit `founding-failed` with reason `no-viable-site`. Otherwise emit `settlement-founded` with reason `best-viable-site`.

| Reason | First matching condition |
| --- | --- |
| `water` | Open sea or lake |
| `ground` | Salt pan, rock, wetland, no walking access or `GroundPpm == 0` (including slopes ≥15%) |
| `occupied` | Reserved or occupied camp cell |
| `no-water` | `WaterPpm == 0`, including seasonal-only access and distances ≥2 km to reliable water |
| `no-wood` | Forest distance null or at least `woodReachCm` |

Use checked 64-bit intermediates and truncate each division towards zero. Let `d` be forest distance in cm, `F` the full-credit distance (`woodFullCreditCm`), `R` the reach and `w` the wood weight in percent from the [catalogue](phase-2-balance.md).

```text
woodPpm     = 1000000 - (1000000 × max(0, d - F)) / (R - F)
foundingPpm = ((100 - w) × SiteScore.TotalPpm + w × woodPpm) / 100
```

At the starter settings, a site with geography 750,000 and wood 500 m away scores 800,000. At 1,250 m it scores 700,000. At 2,000 m it is rejected. Forest on the camp cell has the same benefit as woodland a short walk away. The group can value farmland without camping on the nearest tree. Viability here only tests founding constraints. A poor harvest can still end the settlement.

## Records shared by the simulation, reader and tests

Use [typed IDs, units and canonical JSON](simulation-contract.md). Add a root subsystem `settlements` with arrays `households`, `people` and `settlements`, each sorted by ascending numeric ID, present even when empty. All records are objects with ordinal keys. Use unsigned 64-bit IDs and ticks, signed 64-bit quantities and centimetres, and signed 32-bit cells, counts and ppm. An optional ID is null when absent. IDs in named fields have the type implied by the field. Cross-type event references use the existing `EntityRef` encoding. Store life, sex, kind and reason as case-sensitive identifier strings.

| Record | Persisted fields and meaning |
| --- | --- |
| Settlement | `column, foundedTick, id, row`. The cell identifies the camp and provisional home. Its ID type is `settlement`. |
| Household | `id, settlementId, stock`. One owner per inventory, physically at camp. Use a stock object keyed by good with integer quantities, including zero. Membership follows the person links. |
| Person | `ageAtEntryHours, birthplaceId, enteredTick, fatherId, healthPpm, householdId, id, life, motherId, partnerId, sex, xCm, yCm`. Birthplace refers to a settlement. Founders have null birthplace (outside this world), entry tick 0, health 1,000,000 and life `alive`. Use `female` and `male` for the initial roster. Parent and partner IDs refer to people. |

Issue settlement ID 1, then household IDs in roster order and person IDs in row and column order, each from its own counter. Use types `settlement`, `household`, `person` and `event`. Resolve links after assigning IDs. Age at T is `ageAtEntryHours + (T - enteredTick)` with checked arithmetic. Divide by 8,760 for completed years. This supports people born before the epoch without negative world ticks. A future newborn enters at age zero. Founders keep their household, sex and family links throughout P2.1. Preserve family links when someone dies. Derive resident counts, household members, ages and stock totals on demand.

## Founding evidence

Extend the existing ordered history record to `actors, causes, cell, facts, id, kind, reason, subject, tick`. Use empty arrays, null cell, empty facts object and null reason for existing events. Preserve their subject, order, ID and tick. Actors are unique typed references ordered by ordinal type then ID. Causes are ascending unique earlier event IDs in this history. A cell is `[column,row]` or null. Kinds and reasons are stable identifiers. Keep display sentences out of canonical state.

- A successful event has the settlement as subject, the camp cell and all founders as person actors. Failure has no subject, cell or actors. Both have no causes.
- Both use facts `eligibleCount, openingStock, rejected, runnerUp, winner`. Store total opening stock by good (zero quantities on failure), one count per rejection code, and null for missing candidates. Keep these facts unchanged when inventories, resources or residents later change.
- Each candidate records `column, floodRiskPpm, foodPpm, foundingPpm, geographyPpm, groundPpm, row, tradePpm, waterPpm, woodDistanceCm, woodPpm`. Geography is the Phase 1 total. Explain ties from the recorded seed and position.
- Return this evidence and current household, population and inventory totals from the runner via `--founding` on creation or inspection, including after `--load`. Report `no-attempt` for plain terrain. Add `IWorldView.Founding` of type `FoundingView?`. Return null without an attempt. Otherwise expose the founding event and ID-ordered read-only lists of the three record types, including empty lists on failure. Keep the existing `--cell` site score identifiable as geography.

## Saves and replay

P2.1 raises schema 3 → 4 for records and rules 3 → 4 for initialisation, scoring and tie resolution. Keep container 1, the canonical encoding, the existing [strict mismatch order](save-contract.md) and all terrain digests. Replace the temporary digest of `{}` with SHA-256 of the canonical catalogue object, including its version. Reject duplicate keys before sorting. Whitespace and key order cannot alter the digest. A value change must. Validate and load it once, with no dependency on the working directory.

- Permit tick 0 only for the first history entry with ID 1 and one of the two founding kinds above. Reserve these kinds for initialisation. All other events still require ticks from 1 through the saved clock in nondecreasing order. A tick-zero world still has command cursor 0. Never run a periodic handler to record a start.
- Validate all links after decoding. Check unique positive IDs, next counters above issued IDs, position bounds, known units and keys, nonnegative stock, valid ages and health, reciprocal partner links, older distinct parents and acyclic ancestry. Reject missing actors, forward causes, out-of-bounds cells or mismatched settlement, event and roster. Empty terrain-only starts have no founding event.
- Rejection counts plus eligible count must cover the map. Check rank order, scores and evidence shape from the recorded inputs. Require a winner exactly when eligible count is positive and a runner-up exactly when it exceeds one. Check opening quantities and initial positions against the roster at tick 0. Preserve historical values on later loads. At tick 0 also survey the saved terrain again and require the same counts, winner and runner-up, including eligibility, scores and forest distances. Never generate that terrain from the seed. From tick 1 the evidence is history and stands whatever the land becomes. Never reselect a site from later terrain or reset current stock to opening stock. Reject inconsistent state before replacing the live host.
- Update the hand-authored canonical fixture, version assertions, affected digests and rejection cases with the reason for each change. Keep the existing replay probe and its published draw and accumulator values. Include the new subsystem in comparison and diagnostics.
