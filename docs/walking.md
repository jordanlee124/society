# P2.4 · From camp to woodland

[Phase 2](phases/02-settlements.md) · [Founders](founding.md) · [Paths](systems/roads.md) · [Motion and picking](view-contract.md#p24-first-camp) · [Replay](save-contract.md)

**Since P2.2** the two surveys, their departure times and the saved fields that go with them are replaced by [daily orders](subsistence.md#daily-orders) and [new journey records](subsistence.md#journeys-and-validation). Routes, fords, budgets, wear and paths below still apply, and today's prices come from the paths that existed at dawn. With a whole camp at work the first path on seed 7 now forms at tick 16 rather than 106.

Implement **after P2.1**. A player should see someone leave camp, follow passable ground, survey a real wood and return. Inspecting the route should explain how much of the day the trip took. P2.2 will use the same time budget for subsistence.

## New games and daily walks

- P2.1 keeps its explicit scenario. From P2.4 a normal **Godot new game** starts paused at tick 0 with `founders`. Keep seed 0, 512 × 512 and coast on. If founding fails, show the recorded reason on that region. Never reroll. Offer `--scenario terrain` for a bare map.
- Keep the **runner** default terrain-only. Both hosts accept explicit `--scenario founders` and `--scenario terrain`. Compare the default game to the explicit founders runner in SaveCheck. Loading and fixtures keep their own state. Neither invokes a scenario.
- Every day at 07:00 (ticks 7, 31, 55, …), after settling the previous hour in `MovementAndWork`, select the two lowest-ID living adults at camp (IDs 1 and 2 in the starting roster). Use [completed years](founding.md) ≥ 18. Send one if only one qualifies. If none qualify, report `no-adult`. Skip dispatch entirely without a camp.
- Plan once for both walkers. Choose the fastest reachable walkable forest **outside the camp cell** by the route order below. The round trip plus survey must fit each walker's budget and work window. If none qualifies, stay home and report `no-reachable-wood`. Never reroll the camp. Repeat the search each morning so established paths can reduce travel time.
- The first adult leaves at 07:00 and the second at 08:00 so players can follow them separately. Both use the same ordered cells and locked costs. Each walks out, surveys for 3,600 seconds and retraces the route. Waiting at home before departure is off duty. Record each person's time and wear independently. Keep the daily outcome available until midnight. Add no goods or routine history events.
- This is temporary. P2.2 replaces the survey dispatch with subsistence orders using the same movement and work budget. Never run both schedules together.

## Request visible people by area

Keep the P2.1 founding record available for inspection. The renderer should never enumerate the founding roster or copy every person each frame. Add these reads to one immutable committed view. The coordinator publishes concrete C# types before splitting client and simulation work.

| Read | Result |
| --- | --- |
| `PeopleIn(boundsCm, afterId, limit)` | Page of living people at their committed positions inside the rectangle |
| `WalksThrough(boundsCm, afterId, limit)` | Page of people who moved during the last completed hour and whose timed polyline intersects the rectangle, even if both endpoints are outside |
| `TryPerson(id)` | Current person, home camp, activity, destination, remaining route and time breakdown, or absent |
| `CampsIn(boundsCm)` | Camp IDs, positions and resident counts, including residents away on errands |
| `WearIn(boundsCm)` | Worn edges crossing the rectangle with their passes, and whether each is a path |
| `Dispatch` | Today's dispatch tick, outcome and walker IDs |

Use signed 64-bit centimetres and half-open bounds `[left,right) × [top,bottom)` clipped to the map. Empty bounds return nothing. Return each ID once per query, ascending, strictly after the cursor (0 to start). Page size is 1–256. Return the last delivered ID as the next cursor only if more exist. Finish paging on that same view. Person rows include ID, household ID, position and activity. Walk rows include ID and [timed waypoints](view-contract.md#p24-and-p42-motion).

Index positions and swept segments by spatial buckets. Filter exact hits and deduplicate. Share unchanged buckets across views. Hold old views valid. At fit zoom query camps only. At local zoom (at least 12 pixels per cell and above fit), query the visible area and merge rows by ID. While animating, use the sampled position for moving IDs, then clip. At pause or after loading use committed positions. Keep selection by ID across pans. On replacement clear selection, interpolation and indices. Rebuild indices from state without replaying the last walk.

### Watching a short trip

At 1× a 124-second walk lasts about 34 milliseconds on screen. Give the camp inspector a **Watch survey** action. Follow the selected walker or default to the first departure. Offer a six-second replay of the captured hour's walk. Trim stationary time before and after movement. Preserve bends, stops along the way and relative timings. Label replay separately from the committed tick. Return to the committed position, still paused. The player can arm the action again for the return.

Arm a one-shot stop in the host. Inside `AdvanceFrame`, after **each** step publishes its view, debit the elapsed tick and increment the count. Before taking another step, check whether any consecutive waypoints for the watched person have different positions. On the first match retain that view, disarm, call `SetPaused(true)` to clear remaining frame time and return the actual count. Apply the same check to a paused `TryStep`. Clear the watch on cancellation, failed dispatch or world replacement. Keep it out of saves and simulation decisions.

On seed 7, arm for ID 1 at tick 6. With the host running, a 5.5-second frame must return **2** and pause at tick 8 with the outward bend available. Resume with zero elapsed time and expect zero steps. Without the watch the same frame commits four ticks. Compare state at tick 8 to ordinary single steps.

## Routes and fords

Use the saved terrain and its derived `SiteMap`. The founding distance was a survey estimate. Every actual trip needs a legal itinerary.

1. Nodes are cell centres with non-null `WalkSeconds`. Consider north, east, south, west, north-east, south-east, south-west, north-west. No wrapping. A diagonal also requires both side cells walkable. Water and slopes above 60% stay closed. A river in a cell does not automatically close the cell.
2. Intersect each walking edge with the saved straight river segments in its vicinity. For a land source use its `SiteView.Crossing`. **If a segment starts in open water, classify it from its own regime and width, using the slope of the first land cell downstream.** The water cell reports `None` even at a flowing lake outlet. Follow the directed segments to find land, stopping at a missing link, map exit or repeated cell. A dry bed costs zero. For a seasonal or permanent outlet, `WidthCm >= 1000` or downstream `SlopePpm >= 150000` means hard, otherwise ford. Treat a flowing intersection with no downstream land as blocked. Each ford adds 120 seconds. Any hard crossing blocks the edge in both directions. Water cells remain impassable.
3. **Bank convention.** Rivers and walkers share cell centres. For intersection tests only, move both walking endpoints 1 cm east and 2 cm south. This consistently assigns a bank at a shared centre and avoids collinearity with any of the eight directions. Use strict opposite orientation signs on both segments with checked wide integer arithmetic. Count each intersected segment once. Positions, rendering and distances use the original centres. A path along one bank pays nothing. Crossing and returning pays twice.
4. For endpoint walking times `a,b`, length `L` of 10,000 cm straight or 14,142 cm diagonal and path discount `p` in percent, the edge costs `ceil((a+b) × L × (100-p) / 2000000) + 120 × fordCount` seconds. Round once before fords. Both directions cost the same. Flat grass takes 72 seconds straight, 102 diagonal and 192 straight with one ford.
5. Use Dijkstra with queue order (elapsed seconds, row-major index), positive checked 64-bit costs and the neighbour order above. Ignore stale entries. Replace a predecessor only for strictly lower cost. Stop at the first qualifying destination removed from the queue. An unreachable order returns a reason and spends no travel time. Any optimisation must reproduce that exact route with cold, warm or disabled caches.

## Time, wear and continuity

Add these playtest values to the [shared catalogue](phase-2-balance.md) under `walking` with the P2.4 implementation. Keep terrain speeds in `SiteMap`. Reject invalid ranges and include the new definitions in the content digest.

| Fields | Initial values |
| --- | --- |
| `adultYears`, `startHour`, `endHour`, `dailySeconds` | 18, 7, 17 exclusive, 28,800 |
| `surveyWalkers`, `departureGapHours` | 2, 1 |
| `surveySeconds`, `fordSeconds`, `pathDiscountPercent` | 3,600, 120, 15 |
| `wearCap`, `pathStartsAt`, `pathEndsBelow`, `nightlyDecay` | 60, 12, 6, 2 |

- Settle the interval starting at T in `MovementAndWork` at T+1. A plan made at tick 7 first spends time in the interval ending at tick 8. Process by ascending person ID against the same committed edge costs. Spend at most 3,600 seconds per interval and the remaining daily allowance across travel, assigned waiting and work combined. Use spare seconds on the next preplanned stage. Newly issued orders wait until the next interval. Off-duty time pauses progress. Reset daily usage at midnight after settling the elapsed hour.
- Lock edge costs when choosing an itinerary. Save the ordered cells, costs, current edge and elapsed seconds. On an edge interpolate each coordinate as `start + truncate((end-start) × elapsed / duration)` from the original endpoints. The ford penalty is included in duration. Arrive exactly at the endpoint. Never infer progress from rounded positions. Path discounts affect new plans. Terrain stays fixed in P2.4. When later phases add changing terrain, reroute from the current node or wait with a reason before entering a newly blocked edge.
- Key wear by the unordered pair of endpoint indices. Start at zero without a path. Add one per **completed** traversal in either direction. Aggregate all walkers, cap at 60, then activate at 12. At midnight subtract 2, floor at zero, deactivate below 6 and discard zeros. Publish at commit. A path discounts only walking time. It cannot open a hard crossing. Render active paths and show wear on inspection.

Two round trips over the same edge add four passes per day. Before decay the first five daily totals are **4, 6, 8, 10, 12**. The last return on day 5 activates the path. That night leaves 10 and the next morning's plans get the discount. On seed 7 check the two edges at ticks 105 (11 each), 106 (12, active) and 120 (10, active).

## Saved walking data

Add `transport` after `terrain` in [canonical state](simulation-contract.md), with its own digest. With the P2.4 implementation raise schema and rules from 4 to 5 and `data/phase2.json` from 1 to 2. Refresh the content digest and replay fixtures. Keep the save container unchanged.

Use ordinal JSON object keys. All fields are required. `u64` and `i32` mean unsigned 64-bit and signed 32-bit integers. `?` permits null. Cells are zero-based row-major indices. The following are the complete records for P2.4.

| Object | Fields and types |
| --- | --- |
| `transport` | `dispatchTick: u64?`, `outcome: string`, `walkers: Walker[]`, `wear: Wear[]` |
| `Walker` | `cells: i32[]`, `departTick: u64`, `edgeElapsedSeconds: i32`, `edgeIndex: i32?`, `edgeSeconds: i32[]`, `personId: u64`, `stage: string`, `surveyRemainingSeconds: i32`, `usedSeconds: i32` |
| `Wear` | `active: bool`, `highCell: i32`, `lowCell: i32`, `passes: i32` |

- Begin with null dispatch, `pending` and empty arrays. At midnight clear the day's dispatch and walkers and decay wear. A bare region or failed founding stays pending. In a camp from 07:00 to midnight require today's 07:00 tick and outcome `assigned`, `no-adult` or `no-reachable-wood`. Only `assigned` has walkers. Keep finished rows until reset. Resume from these records without dispatching again.
- Sort unique walkers by person ID. Each row references a living adult. `departTick` is the absolute start of their first travel interval. `cells` runs from camp through the destination inclusive. For N edges require N ≥ 1, N+1 cells and N positive locked durations. Edge i connects cells i and i+1. In `outbound` traverse indices 0 through N−1, in `return` traverse N−1 through 0 in reverse. Require elapsed time in [0, duration). In `waiting`, `survey` and `done` use null index and zero elapsed. Transition immediately at each stage boundary. At departure use outbound edge 0 with zero elapsed.
- Survey time remaining starts at 3,600, falls only during `survey` and is zero during return and after completion. Require `usedSeconds` to equal completed travel, partial travel and survey time spent today within the budget and elapsed duty hours. Unassigned residents have zero usage. Validate legal adjacent edges, bounds, crossings, timing and stage against the saved clock. Require `settlements.people.xCm` and `yCm` to match the current edge interpolation, camp while waiting or done, or destination during survey. Keep positions there only. Check each locked duration against the legal base or discounted cost including all fords. A path can activate mid-trip, so never reprice a stored journey from current wear.
- Sort unique wear pairs by `(lowCell, highCell)` with low < high. Require adjacent legal endpoints and 1–60 passes. Below 6 require inactive, at 12 or more require active. Preserve either flag at 6–11. Reject inconsistent saves before replacing the host. Exclude spatial indices, route caches, watches and frame samples.

## Reference walks

An independent calculation on the [five reference camps](testing.md#reference-survey) generated with P2.1 and the outlet rule above gave these day-one checks **per walker**. Distances in the founding survey are four-direction estimates. These routes can use diagonals.

| Seed | Camp | First forest outside camp | Outward seconds | Round trip including survey |
| --- | --- | --- | ---: | ---: |
| 0 | 244, 219 | 243, 218 | 124 | 3,848 s |
| 7 | 192, 55 | 193, 54 | 169 | 3,938 s |
| 16 | 198, 479 | 199, 478 | 133 | 3,866 s |
| 42 | 263, 259 | 263, 258 | 100 | 3,800 s |
| 8760 | 148, 351 | 149, 347 | 368 | 4,336 s |

Seed 7 goes east then north. At tick 8 the first walker is at (193, 54) with 169 survey seconds left and the second is just departing. The first return ends 338 seconds into the next hour. Use this bend to verify the replay.

## Test-only orders

In `tests/Society.ReplayProbe` add walking fixtures that replace only the morning choice of walkers, departure times and target. Supply a fixed list of adult IDs, departure ticks and target cell to the production planner. Use hand-built founded maps with a unique fastest legal route. Register the same fixture in each process, dispatch only at the scripted boundary and restore in-flight orders from the save. Keep scripts out of production commands, saves and the game. Use real costs, movement, wear and validation.

- `repeat` sends adults 1, 2, 5, 6, 9 and 10 at 07:00 on day 1 to the same adjacent grass cell and back. Expect 12 passes on their shared edge. Leave it unused on subsequent days by choosing a separate route.
- `long` sends ID 1 at 07:00 along 50 straight grass edges (51 centres including camp) with one ford on the final edge. Use a grass survey target so the last edge still costs 72 seconds plus the ford. Keep a separate wood near camp for founding. Prevent a cheaper detour around the ford.

## Evidence before P2.2

- Compare the default game and explicit founders runner at tick 0. Check a failed start and an explicit empty region. Capture the camp, a bend, a return journey and a loaded mid-edge position in a rendered window. Expose the same activity, itinerary and seconds via a headless `--person ID` query.
- Test a north–south river through a column of centres. From the west a walk onto that column crosses it. Continuing east does not cross again. Reverse the walk, follow the bank and test a diagonal, a confluence, a dry bed, a hard barrier and a longer legal detour. Reject corner cutting between lakes.
- Test a lake outlet from (2, 1) west to land (1, 1). Walk between flat grass (1, 0) and (1, 1) in both directions. The shifted edge crosses at (15,001 cm, 15,000 cm). At mean/dry flows of 100/5 L/s expect a 160 cm ford and 192 seconds. At 10,000/5 L/s expect a 16 m hard barrier. With the narrow outlet and downstream slope exactly 150,000 ppm the edge is also blocked. At 0/0 on flat ground expect 72 seconds. Never enter the lake.
- Save seed 7 at tick 7 with the second departure pending and at tick 9 with the first walker home. Resume each through day 6. Compare daily budgets, both routes, path activation, first discounted plan and digests to an uninterrupted run. Reject a reversed wear pair, an impossible edge time, a mismatched person position and a duplicate walker.
- On a flat straight route, after 49 ordinary grass edges (3,528 s), a 192-second ford edge has 72 seconds elapsed and 120 left. Save there and resume in a fresh process. Completing the edge credits one traversal. Another 3,480 seconds remain for preplanned activity if the daily allowance permits. Compare all digests, arrivals and wear on Linux and Windows.
- Complete 12 passes before midnight. The next ordinary grass pass costs 62 seconds and a ford costs 182. With no more use, wear 12 becomes 10, 8, 6, 4 over four midnights. Save at 8 to test the active flag. An unused edge stays empty.
- Query across a page boundary with 257 people, a walker passing entirely through the viewport and people on opposite rectangle edges. Verify paging, clipping, retained views and selection after a pan. At fixed local density add 10,000 distant people and report visited buckets, candidates examined and allocation. A local read must not scan the extra residents.

Before splitting work, the coordinator owns the view API, save wiring, catalogue integration and runner. Assign routing, daily budgets and wear to simulation, rendering and picking to client, independent geometry and replay fixtures to tests. Supply the combined diff, captures and check output to review.
