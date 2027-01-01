# P2.4 · From camp to woodland

[Phase 2](phases/02-settlements.md) · [Founders](founding.md) · [Paths](systems/roads.md) · [Motion and picking](view-contract.md#p24-first-camp) · [Replay](save-contract.md)

Implement **after P2.1**. A player should see someone leave camp, follow passable ground, survey a real wood and return. Inspecting the route should explain how much of the day the trip took. P2.2 will use the same time budget for subsistence.

## New games and the first walk

- P2.1 keeps its explicit scenario. From P2.4 a normal **Godot new game** starts paused at tick 0 with `founders`. Keep seed 0, 512 × 512 and coast on. If founding fails, show the recorded reason on that region. Never reroll. Offer `--scenario terrain` for a bare map.
- Keep the **runner** default terrain-only. Both hosts accept explicit `--scenario founders` and `--scenario terrain`. Compare the default game to the explicit founders runner in SaveCheck. Loading and fixtures keep their own state. Neither invokes a scenario.
- At the first day's tick 7 boundary, the lowest-ID living adult in the camp plans one woodland survey. Find the fastest reachable walkable forest **outside the camp cell** with time for the round trip and survey in today's budget. Use the route order below. No qualifying destination means stay home and report `no-reachable-wood` (or `no-adult` if nobody qualifies). Never move the camp to rescue a failed walk.
- Walk out, spend 3,600 seconds surveying at the destination, then retrace the route. Plan all three stages together. The return uses the same edge times. Use the founding age calculation to select adults of at least 18 completed years. Do this once per successful start, independent of camera, frame rate and host. Persist the outcome and chosen destination. The survey yields information only. Household inventories stay unchanged.

## Request visible people by area

Keep the P2.1 founding record available for inspection. The renderer should never enumerate the founding roster or copy every person each frame. Add these reads to one immutable committed view. The coordinator publishes concrete C# types before splitting client and simulation work.

| Read | Result |
| --- | --- |
| `PeopleIn(boundsCm, afterId, limit)` | Page of living people at their committed positions inside the rectangle |
| `WalksThrough(boundsCm, afterId, limit)` | Page of people who moved during the last completed hour and whose timed polyline intersects the rectangle, even if both endpoints are outside |
| `TryPerson(id)` | Current person, home camp, activity, destination, remaining route and time breakdown, or absent |
| `CampsIn(boundsCm)` | Camp IDs, positions and resident counts, including residents away on errands |

Use signed 64-bit centimetres and half-open bounds `[left,right) × [top,bottom)` clipped to the map. Empty bounds return nothing. Return each ID once per query, ascending, strictly after the cursor (0 to start). Page size is 1–256. Return the last delivered ID as the next cursor only if more exist. Finish paging on that same view. Person rows include ID, household ID, position and activity. Walk rows include ID and [timed waypoints](view-contract.md#p24-and-p42-motion).

Index positions and swept segments by spatial buckets. Filter exact hits and deduplicate. Share unchanged buckets across views. Hold old views valid. At fit zoom query camps only. At local zoom (at least 12 pixels per cell and above fit), query the visible area and merge rows by ID. While animating, use the sampled position for moving IDs, then clip. At pause or after loading use committed positions. Keep selection by ID across pans. On replacement clear selection, interpolation and indices. Rebuild indices from state without replaying the last walk.

### Watching a short trip

At 1× a 124-second walk lasts about 34 milliseconds on screen. Give the camp inspector a **Watch survey** action. When armed before departure it follows the scout, pauses at the first committed boundary containing movement and offers a six-second replay of that walk. Trim stationary time before and after movement. Preserve bends, stops along the way and relative timings. Label replay separately from the committed tick. Return to the committed position, still paused. The player can resume and watch the return the same way. This optional presentation control issues no simulation order and cannot add time, wear or history.

## Routes and fords

Use the saved terrain and its derived `SiteMap`. The founding distance was a survey estimate. Every actual trip needs a legal itinerary.

1. Nodes are cell centres with non-null `WalkSeconds`. Consider north, east, south, west, north-east, south-east, south-west, north-west. No wrapping. A diagonal also requires both side cells walkable. Water and slopes above 60% stay closed. A river in a cell does not automatically close the cell.
2. Intersect each walking edge with the saved straight river segments in its vicinity. Use the segment source's `SiteView.Crossing`. A dry bed costs zero. Each ford adds 120 seconds. Any hard crossing blocks the edge in both directions. Keep the existing 10 m width and 15% slope thresholds. Seasonal streams use their mapped crossing until changing water levels exist. No bridges or boats yet.
3. **Bank convention.** Rivers and walkers share cell centres. For intersection tests only, move both walking endpoints 1 cm east and 2 cm south. This consistently assigns a bank at a shared centre and avoids collinearity with any of the eight directions. Use strict opposite orientation signs on both segments with checked wide integer arithmetic. Count each intersected segment once. Positions, rendering and distances use the original centres. A path along one bank pays nothing. Crossing and returning pays twice.
4. For endpoint walking times `a,b`, length `L` of 10,000 cm straight or 14,142 cm diagonal and path discount `p` in percent, the edge costs `ceil((a+b) × L × (100-p) / 2000000) + 120 × fordCount` seconds. Round once before fords. Both directions cost the same. Flat grass takes 72 seconds straight, 102 diagonal and 192 straight with one ford.
5. Use Dijkstra with queue order (elapsed seconds, row-major index), positive checked 64-bit costs and the neighbour order above. Ignore stale entries. Replace a predecessor only for strictly lower cost. Stop at the first qualifying destination removed from the queue. An unreachable order returns a reason and spends no travel time. Any optimisation must reproduce that exact route with cold, warm or disabled caches.

## Time, wear and continuity

Add these playtest values to the [shared catalogue](phase-2-balance.md) under `walking` with the P2.4 implementation. Keep terrain speeds in `SiteMap`. Reject invalid ranges and include the new definitions in the content digest.

| Fields | Initial values |
| --- | --- |
| `adultYears`, `startHour`, `endHour`, `dailySeconds` | 18, 7, 17 exclusive, 28,800 |
| `surveySeconds`, `fordSeconds`, `pathDiscountPercent` | 3,600, 120, 15 |
| `wearCap`, `pathStartsAt`, `pathEndsBelow`, `nightlyDecay` | 60, 12, 6, 2 |

- Settle the interval starting at T in `MovementAndWork` at T+1. A plan made at tick 7 first spends time in the interval ending at tick 8. Process by ascending person ID against the same committed edge costs. Spend at most 3,600 seconds per interval and the remaining daily allowance across travel, assigned waiting and work combined. Use spare seconds on the next preplanned stage. Newly issued orders wait until the next interval. Off-duty time pauses progress. Reset daily usage at midnight after settling the elapsed hour.
- Lock edge costs when choosing an itinerary. Save the ordered cells, costs, current edge and elapsed seconds. On an edge interpolate each coordinate as `start + truncate((end-start) × elapsed / duration)` from the original endpoints. The ford penalty is included in duration. Arrive exactly at the endpoint. Never infer progress from rounded positions. Path discounts affect new plans. Before entering a newly blocked edge, reroute from the current node or wait with a reason. Terrain stays fixed in P2.4.
- Key wear by the unordered pair of endpoint indices. Start at zero without a path. Add one per **completed** traversal in either direction. Aggregate all walkers, cap at 60, then activate at 12. At midnight subtract 2, floor at zero, deactivate below 6 and discard zeros. Publish at commit. A path discounts only walking time. It cannot open a hard crossing. Render active paths and show wear on inspection.
- Save a canonical `transport` subsystem. Persist per-person daily seconds used, survey status and destination, pending stages, remaining survey time, itinerary and progress in person-ID order. Preserve wear and active flags in endpoint-pair order. Person position stays in the population record. Validate links, positive costs, adjacency, remaining times, bounds and position agreement before replacing the host. Persist completed survey status so loading cannot dispatch twice. Exclude spatial indices, caches and frame samples. Bump schema, rules and catalogue versions with implementation. Keep the save container unchanged.

## Reference walks

A separate route calculation on the [five proposed camps](testing.md#reference-survey) using the Phase 1 terrain and walking times gave these checks for the first trip. Confirm against the implemented camps before recording fixtures. Distances in the founding survey are four-direction estimates. These routes can use diagonals.

| Seed | Camp | First forest outside camp | Outward seconds | Round trip including survey |
| --- | --- | --- | ---: | ---: |
| 0 | 244, 219 | 243, 218 | 124 | 3,848 s |
| 7 | 192, 55 | 193, 54 | 169 | 3,938 s |
| 16 | 198, 479 | 199, 478 | 133 | 3,866 s |
| 42 | 263, 259 | 263, 258 | 100 | 3,800 s |
| 8760 | 148, 351 | 149, 347 | 368 | 4,336 s |

Seed 7 goes east then north. At tick 8 the scout should be at (193, 54) with 169 survey seconds left. The return ends 338 seconds into the next hour. Use this bend to verify the replay.

## Evidence before P2.2

- Compare the default game and explicit founders runner at tick 0. Check a failed start and an explicit empty region. Capture the camp, a bend, a return journey and a loaded mid-edge position in a rendered window. Expose the same activity, itinerary and seconds via a headless `--person ID` query.
- Test a north–south river through a column of centres. From the west a walk onto that column crosses it. Continuing east does not cross again. Reverse the walk, follow the bank and test a diagonal, a confluence, a dry bed, a hard barrier and a longer legal detour. Reject corner cutting between lakes.
- On a flat straight route, after 49 ordinary grass edges (3,528 s), a 192-second ford edge has 72 seconds elapsed and 120 left. Save there and resume in a fresh process. Completing the edge credits one traversal. Another 3,480 seconds remain for preplanned activity if the daily allowance permits. Compare all digests, arrivals and wear on Linux and Windows.
- Complete 12 passes before midnight. The next ordinary grass pass costs 62 seconds and a ford costs 182. With no more use, wear 12 becomes 10, 8, 6, 4 over four midnights. Save at 8 to test the active flag. An unused edge stays empty.
- Query across a page boundary with 257 people, a walker passing entirely through the viewport and people on opposite rectangle edges. Verify paging, clipping, retained views and selection after a pan. At fixed local density add 10,000 distant people and report visited buckets, candidates examined and allocation. A local read must not scan the extra residents.

Before splitting work, the coordinator owns the view API, save wiring, catalogue integration and runner. Assign routing, daily budgets and wear to simulation, rendering and picking to client, independent geometry and replay fixtures to tests. Supply the combined diff, captures and check output to review.
