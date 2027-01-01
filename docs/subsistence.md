# P2.2 · Feeding and heating the first camp

[Phase 2](phases/02-settlements.md) · [Proposed catalogue v3](phase-2-balance.md#p22-catalogue-for-implementation) · [Walking](walking.md) · [Tick order](simulation-contract.md) · [Replay](save-contract.md)

**Implementation contract for review.** A well-sited camp should be able to feed itself by working, reserving seed and bringing the harvest home. A poor site can run out. Explain which households went short, by how much and why. In P2.2 hungry and cold people still work. Health, mortality, births and orphan care start in P2.5. There is no trade, sharing between households, free harvest or emergency delivery.

The [two-year budget](#two-year-budget) led to a playtest change from 72 to **216 kg of grain per household**, keeping the proposed gathering rates. Keep the 1 January start, 12 households, 48 people and two days of winter fuel. Fish and gathered food spare grain through winter and planting. A household can reserve 45 kg out of those 216 kg for its first 3,000 m². All tunable amounts below come from v3. The existing game stays on v2 until implementation.

## Calendar and weather

Use the 365-day clock. Day 1 spans ticks 0–24. At tick 0 initialise the first weather for every map, even without founders. Run no periodic handler and make no weather event. Use one region, ID 0. For each subsequent season use the same function at its first boundary.

| Season | First tick in year 1 | Temperature offset | Normal share of annual rain | Field work |
| --- | ---: | ---: | ---: | --- |
| Winter | 0 | −8 °C | 25% | Reserve seed and bridge the food gap |
| Spring | 2,160 | 0 °C | 30% | Sow April–May, tend in June |
| Summer | 4,344 | +8 °C | 15% | Fix yield on 1 July, cut and carry through 30 September |
| Autumn | 6,552 | 0 °C | 30% | Close uncut crop on 1 October and reserve for next year |

Use absolute season start T, including the year offset. Use integer inputs and checked wide intermediates throughout. Rain percent R = `50 + KeyedRandom.Below(101, seed, T, 0, RandomDomain.Weather, 0)` (domain 2, inclusive 50–150, rejection sampling). Slot 0 is rain. Temperature has no draw. Seed 7 gives 58, 131, 75, 58 in year 1. Per cell add the offset in tenths °C to the annual mean. Rain in mm is floor(annual mm × normal share × R / 10,000), using integer percentages. Summer is drier on average. The random rain factor leaves river regimes and seasonal wild rates unchanged in P2.2.

Spring R is the moisture index for this crop. Keep it when summer starts. Use the **reliable** floodplain classification from `Drainage.Floodplains` (the public Boolean also includes seasonal plains). Annual warmth, rain and slope already affect fertility. Only the anomaly changes yield. The displayed seasonal temperature has no second yield multiplier.

**At a boundary**, settle the elapsed hour first, including work, arrivals, unloading and completed passes. At 07:00 issue the day's orders after this step. Spending starts in the next interval. At midnight use this order within the [existing phases](simulation-contract.md#time-and-resolution-order).

1. In `SeasonStart` when due, fix the summer crop from elapsed spring or close autumn losses, then install new weather. Actual cutting takes place during work hours.
2. In `MarketsAndPopulation` feed and heat the day just finished using its season and ages at its opening tick. Apply spoilage after the meal. Record shortages.
3. Clear today's journeys and budgets, decay wear and establish tomorrow's opening wear. At a season change reset wild food, convert depleted woods and regrow surviving trees. Refresh seed protection for the new date. Attribute all boundary transfers to the elapsed day, then seal its totals. Commit the complete boundary once. No routes survive a terrain change.

## Meals, fuel and stores

Each household eats together at midnight, first at tick 24. Use [completed ages](founding.md#records-shared-by-the-simulation-reader-and-tests) at day start. People under 5 need 500 milli-rations, ages 5–13 need 700 and everyone older needs 1,000. Opening demand is 40,000 milli-rations a day. Birthdays change that total. Fuel per living member is 3,000, 1,500, 1,000 or 2,000 g per day by season. Burn up to demand. A shortfall in one need never cancels the other.

- Store all bulk goods in grams. One ration takes 600 g grain, 1,500 g fish or 2,400 g foraged food. For exact mixed meals use 12,000 parts per ration (12 per milli-ration). A gram contributes 20, 8 or 5 parts respectively. Take oldest fresh lots first, fish before forage on equal dates, then free grain, then authorised seed. Take at most the grams still needed rounded up for the last bite. Count every gram taken. Record unmet milli-rations as ceil(remaining parts / 12). Never carry a leftover fraction of a bite into tomorrow.
- Protect up to 15 g per unsown target m² during October–May, using the date of the meal or action. Use the lesser of grain on hand and the remaining target requirement. From October the target is next year's full area. Reserve zero from June through September. Seed is part of grain, including when it spoils. After three consecutive unmet meals let the next meal use protected grain to cover its remaining deficit. Repeat while the streak persists. A full meal resets the streak. Recompute protection after stock changes. Sowing grain in transit has already left the store. For example, with 10 kg all protected and no other food, household 1 misses 3,200 milli-rations on each of days 1–3. Day 4 uses 1,920 g of seed, closes the shortage with 9,600 milli-rations missed and leaves 8,080 g.
- Fresh goods delivered on day D can feed meals D through D+2. Discard the rest after that third meal. At month end lose 1% of remaining grain at each store, including field stores. Divide `grams × 10000 + lossRemainder` by 1,000,000. Remove the quotient, keep the remainder at that store. Tools and firewood do not spoil. Nothing wears out a tool yet.

## Daily orders

Replace the two surveys in the standard simulation. Weekly job matching is for paid work later. At 07:00 each living adult aged at least 18 at camp may take **one** trip. Others stay home. There is no second assignment after an early return.

1. Build one ordered list of reachable destinations from camp using [P2.4 costs and ties](walking.md#routes-and-fords) and dawn paths. Omit camp itself. Exclude trips that cannot finish a positive unit and get home. Reuse the search across households. One worker per destination cell per day, across activities. Field ownership restricts field work and removes the whole cell from gathering. Shore fishing on a claimed field is available only to the owner. Wood collection requires a legal unreserved cell.
2. Visit households in ascending draw order with subject household ID, domain `FoodTies` (5), slot settlement ID, tick today's 07:00 and seed of this world. Break equal draws by ID. This is one contest per camp. Give each household one turn before its second, using that same order in each round. Within a household use ascending adult ID. Reserve the site and the planned inputs immediately. A losing bidder takes the next feasible choice. Assign one available tool to each wood, sow, tend or cut order in turn, reserving it for the day. Other adults retain their options.
3. Re-evaluate priorities for each turn with projected returns from already assigned workers and seed debits counted once. For priority 2 consider fishing, gathering, hauling or cutting. Priority 5 considers only fishing or gathering. Never spend projected goods before delivery. Use today's needs for days of cover, excluding protected seed. Choose the first feasible task below. A failed search advances to the next priority.

| Priority | Condition | Order |
| --- | --- | --- |
| 1 | Fuel below one day | Gather firewood |
| 2 | Food below seven days and fresh food below one day | Bring home food, including ripe grain |
| 3 | Cut grain awaits pickup | Haul it |
| 4 | A field operation is in season | Cut, tend or sow as the calendar permits |
| 5 | Fresh food below two days | Fish or gather to spare stored grain |
| 6 | Fuel below three days | Gather firewood |
| 7 | No feasible need | Rest |

For food compare the actual ration parts deliverable on this trip, largest first. Include cutting or hauling if allowed by the priority. For other tasks use nearest travel time. Break ties by lower travel time, then lower cell index, then ordinal activity key. Always take the largest feasible batch. Use only the household’s field once claimed. On the first sowing claim the nearest eligible unclaimed cell, breaking equal times by higher fertility then lower cell index. **A reserve threshold triggers a trip.** It does not truncate the load. Do not use food or fuel shortfalls as permission to enter closed terrain.

### Travel and work

Use outbound → work → return → done. Each worker has their own locked route. Both directions cost the same, loaded or empty. With one-way seconds L, available work is `min(dailySeconds, (endHour − startHour) × 3600) − 2L`. Deduct any assigned waiting from the same allowance. P2.2 resolves conflicts before dispatch, so no queues. Use at most 3,600 seconds in each elapsed interval, crossing stages immediately and recording timed stops as well as bends.

For an hourly extraction or hauling rate H and speed S in ppm, use cumulative whole grams `floor(workedSeconds × H × S / 3,600,000,000)`. Apply only the increase since the previous step. Use 1,000,000 ppm normally and 600,000 for tool-free wood, sowing, tending and cutting. Fishing, gathering and hauling need no tool. Limit the batch to available stock, 20 kg and available time. Plan the least whole seconds reaching that batch using ceiling division. Fractional work within a trip is recovered from elapsed seconds. Never round each hour separately.

Reservations prevent double promises. On departure move sowing grain into cargo. During extraction move goods from site to cargo when produced. During harvest put grain into the field store, then load what fits at completion. Hauling moves stock from field to cargo as work progresses. Unload on arrival home, even mid-hour. Only then may stores supply a meal. No extra inventories from plans, lots or history. On a rejected order release reservations before dispatch. An accepted plan finishes that day, with no mid-trip cancellation or terrain edits in P2.2.

## Wild resources

| Source | Eligibility and opening stock per cell | Hourly yield |
| --- | --- | --- |
| `forage` | Unclaimed grass, forest or wetland, 48,000 g (20 rations) | 432, 528, 720, 720 g by season |
| `fish` | Walkable land orthogonally beside lake or sea, or the land source of a permanent channel with mean flow ≥100 L/s. One 90,000 g pool (60 rations) even with multiple waters | 450 g |
| `wood` | Forest, 100,000,000 g standing timber | 5,000 g firewood before tool adjustment |

Start eligible sites full. Record extraction separately from replenishment. Each season return fish and forage to capacity, recording the difference. When a field is claimed, retire any remaining forage immediately as a land-use loss. At the boundary convert zero-timber forest to grass **before** regrowth. Leave elevation, rivers, fertility and deposits alone. Increment the terrain revision for the batch and invalidate site and route caches. Surviving forest gains up to 750,000 g per season, capped at capacity. Show thinning before conversion. Never grow timber on grass.

Seven reachable forest hectares on seed 8760 replace at most 21 t/year. The opening camp needs 32.76 t/year at four people per household (90, 91, 92, 92 days). Local depletion and longer trips are intentional. P2.3 introduces logs and construction use.

## Fields

A household claims one non-camp grass cell with fertility ≥400,000 ppm and slope <150,000 ppm. Keep its exclusive claim across seasons, including fallow time. P2.3 must respect the claim. A cell is 10,000 m². For this first crop limit a household to 3,000 m². No forest clearing for cropland.

- Sow in April and May at 15 g seed and 90 seconds per m². Tend sown area once in June at 18 seconds per m². Cut once in July–September at 72 seconds per m². These are 150 kg seed and 250, 50 and 200 hours per hectare. For unit cost C use `floor(workedSeconds × S / (C × 1000000))` completed m², with cumulative progress, inverse ceiling duration and remaining area limits. Limit sowing by the protected grain available at dispatch and by carrying capacity. Subtract any already committed sowing area when re-evaluating the reserve. Debit 15 g in transit per completed m². End planting in May so even the last plot has a tending window.
- At the July boundary let A be sown m² and B tended m². For A positive, normal fully tended grams are `floor(A × 120 × fertilityPpm / 1000000)`. Set moisture M to 100 on reliable floodplain, otherwise min(110, spring R). Compute ripe grams in **one** division as `floor(120 × fertilityPpm × M × (B × 1000000 + (A − B) × 500000) / 100000000000000)`. Use checked wide products. Untended land yields half. Zero sown area yields no crop.
- After cutting X of A m² the cumulative amount produced is `floor(ripeGrams × X / A)`. Credit only the difference. Cut as much area as time allows, carry up to 20 kg and leave excess as field grain. Prioritise collecting that grain on a later trip at 40 kg/hour. Uncut crop is potential production. On 1 October record the remaining potential as lost, reset crop counters, and keep cut stocks, claim and loss remainder. No crop appears automatically at camp.

## Saved records

At implementation raise schema and rules 5 → 6, catalogue 2 → 3. Keep container 1 and the [refusal order](save-contract.md). Update the embedded data, digest, fixtures, both readers and both hosts together. Prior saves are disposable. Root order is `core, environment, history, settlements, terrain, transport`. Hash each subsystem. Use [canonical JSON](simulation-contract.md#canonical-state-v1) with ordinal keys, required fields and explicit nulls. Lists below group fields by type. Use u64 for ticks, day numbers, years and entity IDs, i32 for cells, counts and within-day time, i64 for quantities and aggregate counters. Cells are row-major indices unless using the existing event cell pair. A question mark allows null.

### World and households

| Record | Required fields |
| --- | --- |
| `environment` | `weather: Weather`, `fields: Field[]`, `sites: Site[]`, `days: Day<Renewal>[]`, `months: Month<Renewal>[]`, `older: Renewal` |
| Weather | `startTick: u64`, `rainPercent: i32`. Derive region, season, temperature and local mm. |
| Field | `cell: i32`, `householdId: u64`, `sownM2, tendedM2, cutM2: i32`, `springRainPercent: i32?`, `ripeGrams, storedGrams, lossRemainder: i64` |
| Site | `cell: i32`, `fishGrams, forageGrams, timberGrams: i64` |
| Add to each household | `lots: Lot[]`, `lossRemainder: i64`, `foodGap, fuelGap: Gap`, `days: Day<Totals>[]`, `months: Month<Totals>[]`, `older: Totals` |
| Lot | `day: u64`, `good: string`, `grams: i64` |
| Gap | `days, missing: i64`, `startEventId: u64?` |
| `Day<T>` | `day: u64`, `totals: T` |
| `Month<T>` | `year: u64`, `month: i32`, `totals: T` |
| Totals | `foodDueMilli, foodMissingMilli, fuelDueGrams, fuelMissingGrams, labourSeconds, travelSeconds, seedGrams, cutGrams, uncutLossGrams: i64`, `extracted, eaten, spoiled: Stock` |
| Renewal | `timberGrowthGrams, fishRenewalGrams, forageRenewalGrams, forageRetiredGrams: i64` |

- Stock is an object of i64 amounts in order `firewood, fish, foraged-food, grain, tools`, even for zero values. Use those same keys for opening evidence, failed founding and cargo. Preserve historical [founding facts](founding.md#founding-evidence). Keep the full tick-zero site check. Validate later founding records as historical evidence.
- Sort fields and sites separately by unique cell. One field per owner. Store zero crop counters outside the growing cycle, null spring rain except July–September for a sown crop. Validate ownership, area order, yield, stage, loss remainders and known terrain. Store sites only when different from the eligible starting stocks, zero for absent resources. Derive defaults from the current terrain. A claimed field has zero default forage. Reject quantities outside capacity. At tick zero require full eligible sites, empty fields, untouched needs and zero accounts.
- Lots partition fresh stock exactly by delivery day (1 + floor(departTick / 24)) and good. Coalesce equal keys and sort by day then ordinal good. Store positive unexpired lots only. Seed protection, resident needs, uncollected crop potential and first-harvest status derive from saved facts. Keep household and field loss remainders in [0, 1,000,000).
- Initialise counters to zero, links to null, lots and all prior periods empty. Keep a current Day from day start and the latest 90 **closed** days. Move each evicted day exactly once to its calendar month, retaining 24 such monthly buckets. Fold older buckets into lifetime `older`. Use ascending dates. Never include a day in two tiers. Update working totals as transfers happen, including field spoilage for the owner, tool-free time and seed consumed at the field. Labour includes travel. `eaten` is food only. Fuel burned is due minus missing.
- Wild renewal and retirement are regional quantities. Store those four i64 counters **only** in a regional copy of the same time series under `environment`, using the same dates and retention. All other counters belong to households. For a founding failure or bare map use the same weather and region series with empty household, field and walker lists.

### Journeys and validation

Apply these changes to the [walking format](walking.md#saved-walking-data). Each assignment has one job, one site and one person. Save the complete plan even after completion until midnight. Derive reservations from unfinished assignments, including tool use and any remaining quota. Physical goods have one location.

| Record | P2.2 changes |
| --- | --- |
| `transport` | Same keys. Before dispatch or without a camp use null tick and `pending`. At dispatch use `assigned` if any trips, otherwise `no-adult` or `no-task`. |
| Walker | Drop `surveyRemainingSeconds`. Add `activity: string`, `plannedWorkSeconds, workRemainingSeconds: i32`, `plannedUnits: i64`, `tool: bool`, `cargo: Stock`. Replace stage `survey` with `work`. All workers depart at 07:00. No waiting stage in v3. |
| Wear | Add `dawnPasses: i32` and `dawnActive: bool` after decay. Newly used edges start at zero and false. Preserve the current passes and active flag too. |

Use `wood, forage, fish, haul` in grams and `sow, tend, cut` in m² as the only activities. The last itinerary cell identifies the site. Sort walkers by person ID and wear by unordered endpoint pair. Derive elapsed work from the two times. Outbound starts with the full work duration, return and done have zero remaining. Cargo is empty at home. A sowing trip carries the unused seed. Cut grain joins cargo only after the last planned square metre. Check areas, transfer progress, free resources, capacity, site exclusivity, tool limits, route legality, age, stage, interpolation and work budget before replacing the host. Also check the current season key and spring factor, unique links, counters against retained history and lot sums. Reject invalid state via the existing save errors.

Rebuild completed traversals from all current trips. Require `passes = min(cap, dawnPasses + completed)` and `active = dawnActive or passes >= pathStartsAt`. Check both threshold bands and require zero dawn wear on day one. The price of every edge must match its **dawn** flag, false for absent wear. This also works at saturation, where subtracting passes from the capped total loses information. Reject a day-one 62-second grass edge. Accept a 72-second edge that became a path during the trip. Rebuild spatial caches after load without adding traffic or replaying dispatch.

### Permanent history

Extend the founding-only facts type to a tagged facts record selected by event kind, preserving the existing founding shapes. Subject is the household. Use the existing event envelope, the field or camp cell as appropriate, and the acting person as the sole actor for first harvest. Other actors and causes are empty except for the shortage end link below. Sort same-boundary facts by phase, household ID, ordinal kind, ordinal reason and cell before issuing event IDs.

| Kind | Trigger, reason and exact facts |
| --- | --- |
| `first-harvest` | First positive cutting credit ever per household, reason `cut`. Store `sownM2, cutM2, springRainPercent: i32`, `grams: i64` (first positive credit). |
| `crop-failed` | At October close once per sown field if yield is zero or any crop remained uncut. Use `zero-yield` before `missed-cut`. Store `sownM2, tendedM2, cutM2, fertilityPpm, springRainPercent: i32`, `reliable: bool`, `normalGrams, ripeGrams, lostGrams: i64`. Lost is uncut ripe potential only. |
| `shortage-started`, `shortage-ended` | For each need independently use reason `food` or `fuel`. Store `firstDay: u64`, `days, due, available, missing: i64`. Amounts in milli-rations or fuel grams. Due and available describe the triggering meal before consumption, including released seed. Round available food down to whole milli-rations. Missing is cumulative over the streak. |

Increment a Gap only after an unmet meal or burn. Emit start once on the third consecutive short day and remember its event ID. At the first full day after a start emit end with the previous streak length and total deficit, naming that start as sole cause. Reset the gap on any full day. Use zero days, zero missing and a null start ID outside a streak. No permanent records for ordinary meals, trips, replenishment or short streaks. Preserve the replay probe and other non-founding events with their existing empty facts.

## Worked camp

Use the test catalogue with just roster row 1. Seed 7, 5 × 1, no channels or deposits. Columns 0–4 are lake, grass, grass, grass, forest. Elevations in cm are 0, 1000, 1000, 1000, 1000. Fertilities in ppm are 0, 100000, 1000000, 800000, 100000. All have 12 °C annual mean and 800 mm annual rain. The P2.4 survey selects column 2. Walking times per cell are closed, 100, 72, 72, 93. Column 3 is rain-fed.

In the test executable inject fixed daily choices and maximum batches **only**. Use the real planner, work, stores and loader. With one tool and all weather draws fixed at 100%, person 1 fishes 3,000 g at column 1 each day from 1 through 30. Person 2 gathers 20,000 g of firewood at column 4 on day 1. Person 1 sows 100 m² at column 3 on 1 April, tends it on 1 June and cuts it on 1 July. All other turns rest. This intentionally runs out of fuel and food. It isolates accounting from the choice of work.

| Committed tick | Grain at camp (g) | Firewood (g) | Other checks |
| ---: | ---: | ---: | --- |
| 0 | 216,000 | 24,000 | One household, 3,200 milli-rations/day |
| 24 | 215,280 | 32,000 | Fish all eaten, 87,000 g left at site. Wood site has 99,980,000 g. |
| 744 | 190,556 | 0 | Fish pool empty. Day 31 used 1,920 g grain, lost 1,924 g, remainder 800,000. |
| 2,160 | 75,149 | 0 | Before sowing, remainder 840,000 |
| 4,344 | 0 | 0 | 1,500 g seed used, 9,600 g ripe, none delivered |
| 4,353 | 0 | 0 | Mid-cut, 7,128 work seconds, 99 m² cut and 9,504 g stored at field |
| 4,354 | 9,600 | 0 | First cut trip home. Field store and cargo empty. |
| 4,368 | 7,680 | 0 | First harvest day's meal settled |

Fish and foraged food at camp are zero at each checkpoint, tools stay at one. No path forms from one daily round trip after decay. This scripted run has a fuel shortage starting with day 4 (8,000 g short) and a start event at tick 144. For the dry pair inject 50% for **spring only**. Expect 4,800 g ripe and 2,880 g after the July meal. Differences before yield lock are weather or weather evidence only. Keep all other inputs and orders equal. A reliable floodplain counterpart keeps 9,600 g. Use a test-only weather provider keyed by absolute season start in the replay probe. Register the same provider on every launch, validate the saved current factor against it and never redraw a loaded season. No production override or fixture-only save fields.

Also run with zero tools. The day-one wood trip can still bring 20 kg (24,000 work seconds plus 310 walking). Confirm the meal and the longer cut. Compare uncapped fishing 72 versus 720 seconds away each way with stock available. Expect 3,582 versus 3,420 g. Check a second attempt on a reserved site spends no time there. Verify fresh expiry after three meals, seed release, an uncut October loss, a depleted forest, a saturated path, a failed founding and a day with no legal site.

## Two-year budget

**Planning estimates, in kg of camp grain.** These are two years of arithmetic against measured P2.4 access. There is no P2.2 simulation yet. A positive balance means the assumed labour and stocks can cover the aggregate budget. It cannot establish that every household ate. A negative balance measures missing inputs to the plan. Never create negative stock to make it work.

The survey used the [five coastal camps](testing.md#reference-survey) with the P2.4 graph at `0dfa88a`, without paths. The counts exclude the camp itself. Fish counts include both kinds of eligible fishing site, once per land cell.

| Seed | Farm / wood / fish cells within 1,800 s | Spring rain Y1 / Y2 (%) | Y1 before July at old 72 kg/home | Y1 before July at 216 kg/home | Y1 crop / year end | Y2 before July | Y2 crop / year end |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 325 / 332 / 3 | 62 / 133 | −1,288 | 339 | 2,267 / 2,438 | 118 | 4,022 / 3,812 |
| 7 | 446 / 332 / 46 | 131 / 129 | −274 | 1,353 | 2,297 / 3,421 | 2,057 | 2,297 / 4,048 |
| 16 | 421 / 88 / 59 | 138 / 138 | −54 | 1,572 | 2,180 / 3,518 | 2,367 | 2,180 / 4,229 |
| 42 | 167 / 358 / 74 | 114 / 83 | −54 | 1,572 | 2,472 / 3,793 | 2,626 | 1,921 / 4,229 |
| 8760 | 1,155 / 7 / 35 | 52 / 85 | −533 | 1,094 | 1,837 / 2,744 | 1,160 | 2,460 / 3,356 |

To reproduce this capacity check use these assumptions, distinct from daily play.

1. Count 24 trips per day, all with 30 minutes each way and seven hours productive. Deduct per household the seasonal fuel requirement divided by 20 kg rounded up to trips. Ignore initial firewood for this estimate. At the opening ages the camp has 192 hours per day including travel. Age the children daily. Seasonal meal totals in rations are 3,604.2, 3,658.2, 3,713.6, 3,729.4 in year 1 and 3,663, 3,729.2, 3,785.2, 3,790.4 in year 2.
2. Take the nearest 12 eligible fields by travel time, then higher fertility, then index. Budget 3,000 m² per household, 540 kg total seed in spring, 11 sowing and 3 tending trips each. Use actual fertility, reliable water, full tending and the keyed spring rain. In summer charge the larger of 9 cutting trips or ceiling(crop kg / 20) per field. This is a lower bound on trips because loads can be partial.
3. Spend the remaining trips on fish at 2.1 rations each up to 60 per eligible cell, then forage at the seasonal rate for the unused hours, up to 20 per forage cell excluding camp and the 12 fields. Allow fractional trips at the switch. Pool output within each season and discard excess perishables. Multiply opening grain and any summer crop by 0.99³, subtract seed and 0.6 kg per uncovered ration. Carry the result into the next season and round only the displayed totals.
4. Seed 0 under the old stock is already 138 kg short after winter. At 180 kg per household the full spring plan is still 67 kg short in year 1. The proposed 216 kg leaves only 118 kg before the second harvest there. Recheck the issue amount with observed household results before tuning wild yields.

This estimate smooths season timing, spoilage, tool contention, site bookings and unequal stocks. It does not enforce individual carry schedules. In particular seven nearby wood cells on seed 8760 can supply at most 140 kg/day under the single-worker rule, below 144 kg winter demand. Look for longer walks or unmet fuel there. The 30-minute survey radius is **not** a gameplay cut-off.

### Acceptance runs and handoff

- Before marking P2.2 complete, append **observed** rows for all five seeds at ticks 8,760 and 17,520, with no scripted choices or overrides. Report first short date, household-days short of food and fuel separately, missing milli-rations and grams, longest streaks, seed used, m² sown, grain cut, spoiled and remaining, accessible timber and longest commute. Explain differences from the budget. Require at least one reference camp to feed and heat every household through both years and harvest in both years. A controlled isolated camp with no reachable food after opening supplies must report the shortage. No deaths are expected. If all fail, review scheduling, travel, hidden losses and reserves before changing rates.
- Reconcile every good at each transfer and each checkpoint. Sum camp stock, carried goods and field stores once. Opening plus extraction and cutting minus seed planted, meals, fuel and spoilage equals closing. Check wild stocks separately against renewal, retirement and extraction. Record uncut losses outside the physical grain ledger. Reverse worker iteration, compare reservations, and repeat with cold and warm caches. Test day 91 eviction and month 25 rollover, zero tools, contested sites and no active settlement.
- Use [fresh processes](save-contract.md) and both cross-platform directions. Save at tick 4,353 and immediately before and on the July and October boundaries. In a separate variant cap day-one fishing at 1,330 g and save at tick 10. After 86 s out and 10,640 s work the return is 74 s along an 86 s edge. At tick 10 the person carries all 1,330 g. The household receives it exactly once at tick 11. Compare next transfer, events, root and every subsystem digest to controls through the next boundary. Refuse duplicate lots, impossible progress, early discounts, oversubscribed tools, inconsistent cargo and stale weather without replacing the host.
- Coordinator publishes the shared record and view types, daily order interface, version changes, runner queries and test injection points before parallel editing. Simulation owns catalogue, trips, accounts, fields and weather. Tests own independent fixtures and replay. Client replaces survey labels with work and shows days of food, fuel, current job, field progress and remaining timber. Use the existing watch and replay. In the replay probe keep the repeat and 50-edge route tests with explicit work orders. Replace the old production survey and its fixed route and survey-time assertions with checks of actual P2.2 work. Check a real window against runner values. Supply the combined diff and results to read-only review.
- Keep faster viewing as a separate client decision. At 1× October starts after 6,552 seconds. Candidate 10× and 50× modes must preserve every tick and the first-movement pause. Keep the ford visual fix separate. Avoid additional whole-population scans and measure changed-resident updates in P2.6. Full inspectors, demographic effects, markets, livestock and soil exhaustion remain later work.
