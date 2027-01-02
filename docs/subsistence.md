# P2.2 · Feeding and heating the first camp

[Phase 2](phases/02-settlements.md) · [Catalogue v3](phase-2-balance.md#p22-catalogue-for-implementation) · [Walking](walking.md) · [Tick order](simulation-contract.md) · [Replay](save-contract.md)

**Implemented in P2.2.** The [observed runs](#observed-runs) are at the end. A well-sited camp should be able to feed itself by working, reserving seed and bringing the harvest home. A poor site can run out. Explain which households went short, by how much and why. In P2.2 hungry and cold people still work. Health, mortality, births and orphan care start in P2.5. There is no trade, sharing between households, free harvest or emergency delivery.

Start on 1 January with 12 households, 48 people, two days of winter fuel and **144 kg of grain per household**. A household can protect up to 45 kg of that grain to sow 3,000 m². Fishing and gathering stretch the remaining food until harvest. See the [two-year budget](#two-year-budget) for the assumptions and comparison runs. The v3 catalogue above supplies the values.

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
2. In `MarketsAndPopulation` settle the day just finished. At midnight tick T use the date at **T − 1** for the meal, seed protection and fuel, even if the season has just changed. Use ages at T − 24. Apply spoilage after the meal. Include this day's final deficits in the [shortage check](#shortage-history) exactly once.
3. Clear today's journeys and budgets, decay wear and establish tomorrow's opening wear. At a season change reset wild food, convert depleted woods and regrow surviving trees. Refresh seed protection for the new date. Attribute all boundary transfers to the elapsed day, then seal its totals. Commit the complete boundary once. No routes survive a terrain change.

## Meals, fuel and stores

Each household eats together at midnight, first at tick 24. Use [completed ages](founding.md#records-shared-by-the-simulation-reader-and-tests) at day start. People under 5 need 500 milli-rations, ages 5–13 need 700 and everyone older needs 1,000. Opening demand is 40,000 milli-rations a day. Birthdays change that total. Fuel per living member is 3,000, 1,500, 1,000 or 2,000 g per day by season. Burn up to demand. A shortfall in one need never cancels the other.

- Store all bulk goods in grams. One ration takes 600 g grain, 1,500 g fish or 2,400 g foraged food. For exact mixed meals use 12,000 parts per ration (12 per milli-ration). A gram contributes 20, 8 or 5 parts respectively. Take oldest fresh lots first, fish before forage on equal dates, then free grain, then authorised seed. Take at most the grams still needed rounded up for the last bite. Count every gram taken. Record unmet milli-rations as ceil(remaining parts / 12). Never carry a leftover fraction of a bite into tomorrow.
- Fresh goods delivered on day D can feed meals D through D+2. Discard the rest after that third meal. At month end lose 1% of remaining grain at each store, including field stores. Divide `grams × 10000 + lossRemainder` by 1,000,000. Remove the quotient, keep the remainder at that store. Tools and firewood do not spoil. Nothing wears out a tool yet.

### Protecting seed

- From October through May protect the lesser of grain at home and 15 g per target m² still to sow. Start a full target in October. Deduct both sown area and outstanding sowing commitments once. Grain carried out has already left stock. Protected grain still spoils.
- Before a first claim, protect seed only if at least one unclaimed, eligible field is reachable for a round trip with time to sow one m². After claiming, check only the household's own field. Check physical access with dawn paths and the household's normal tool availability, ignoring temporary bookings, current grain and the planting calendar. A permanent claim by another household removes that option immediately. If no land qualifies, protect zero. Re-evaluate after changes to access, claims or stock. Reuse the camp search for a given terrain and dawn path state, including when rebuilding after a load. The 30-minute preference never excludes farther land.
- Daytime actions use their current date. The meal at tick 3,624 still belongs to 31 May. Release unused seed for June after that meal and month-end spoilage. The meal at tick 6,552 still belongs to 30 September and has no protected seed. Establish the October reserve afterwards.
- Use protected seed for the current deficit only if **all three immediately preceding meals** were short after any seed release. Read the prior closed food totals using `nutrition.seedReleaseAfterMisses`. With fewer than three prior meals the default test fails. A full meal resets this test even while a shortage remains open. For example, with 10 kg protected, land available and no other food, household 1 misses 3,200 milli-rations on days 1–3. Day 4 uses 1,920 g and leaves 8,080 g. Day 5 cannot draw seed again.

## Daily orders

Replace the two surveys in the standard simulation. Weekly job matching is for paid work later. At 07:00 each living adult aged at least 18 at camp may take **one** trip. Others stay home. There is no second assignment after an early return.

1. Build one ordered list of reachable destinations from camp using [P2.4 costs and ties](walking.md#routes-and-fords) and dawn paths. Omit camp itself. Exclude trips that cannot finish a positive unit and get home. Reuse the search across households. One worker per destination cell per day, across activities. Field ownership restricts field work and removes the whole cell from gathering. Shore fishing on a claimed field is available only to the owner. Wood collection requires a legal unreserved cell.
2. Visit households in ascending draw order with subject household ID, domain `FoodTies` (5), slot settlement ID, tick today's 07:00 and seed of this world. Break equal draws by ID. This is one contest per camp. Give each household one turn before its second, using that same order in each round. Within a household use ascending adult ID. Reserve the site and the planned inputs immediately. A losing bidder takes the next feasible choice. Assign one available tool to each wood, sow, tend or cut order in turn, reserving it for the day. Other adults retain their options.
3. Re-evaluate priorities for each turn with projected returns from already assigned workers and seed debits counted once. For priority 2 consider fishing, gathering, hauling or cutting. Priority 5 considers only fishing or gathering. Never spend projected goods before delivery. For actual days of cover count edible stock at home minus protected seed, divided by today's need. Exclude grain in the field and all cargo until unloaded. Only the planner may add the quantity scheduled to arrive today when choosing a later worker's task. Never count an entire field store as a planned load. Choose the first feasible task below. A failed search advances to the next priority.

| Priority | Condition | Order |
| --- | --- | --- |
| 1 | Fuel below one day | Gather firewood |
| 2 | Food below seven days and fresh food below one day | Bring home food, including ripe grain |
| 3 | Cut grain awaits pickup | Haul it |
| 4 | A field operation is in season | Cut, tend or sow as the calendar permits |
| 5 | Fresh food below two days | Fish or gather to spare stored grain |
| 6 | Fuel below three days | Gather firewood |
| 7 | No feasible need | Rest |

For food compare the actual ration parts deliverable on this trip, largest first. Include cutting or hauling if allowed by the priority. For other tasks use nearest travel time, except for the [first field claim](#fields). Break ties by lower travel time, then lower cell index, then ordinal activity key. Always take the largest feasible batch. **A reserve threshold triggers a trip.** It does not truncate the load. Do not use food or fuel shortfalls as permission to enter closed terrain.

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

Seven forest hectares within 30 minutes on seed 8760 replace at most 21 t/year. The opening camp needs 32.76 t/year at four people per household (90, 91, 92, 92 days). Local depletion and longer trips are intentional. P2.3 introduces logs and construction use.

## Fields

A household claims one non-camp grass cell with fertility ≥400,000 ppm and slope <150,000 ppm. Keep its exclusive claim across seasons, including fallow time. P2.3 must respect the claim. A cell is 10,000 m². For this first crop limit a household to 3,000 m². No forest clearing for cropland.

On the first sowing consider unclaimed, unbooked cells that can support a positive trip. Among those at most 1,800 seconds away one way by today's route, choose **highest fertility**, then shortest time, then lowest row-major index. If none is within that time, choose the nearest feasible cell, breaking ties by lower index. Commit the claim with the accepted order. Use only that field thereafter. A 1,800-second candidate beats a more fertile 1,801-second candidate. If only the latter is available it still qualifies.

- Sow in April and May at 15 g seed and 90 seconds per m². Tend sown area once in June at 18 seconds per m². Cut once in July–September at 72 seconds per m². These are 150 kg seed and 250, 50 and 200 hours per hectare. For unit cost C use `floor(workedSeconds × S / (C × 1000000))` completed m², with cumulative progress, inverse ceiling duration and remaining area limits. Limit sowing by the protected grain available at dispatch and by carrying capacity. Subtract any already committed sowing area when re-evaluating the reserve. Debit 15 g in transit per completed m². End planting in May so even the last plot has a tending window.
- At the July boundary let A be sown m² and B tended m². For A positive, normal fully tended grams are `floor(A × 120 × fertilityPpm / 1000000)`. Set moisture M to 100 on reliable floodplain, otherwise min(110, spring R). Compute ripe grams in **one** division as `floor(120 × fertilityPpm × M × (B × 1000000 + (A − B) × 500000) / 100000000000000)`. Use checked wide products. Untended land yields half. Zero sown area yields no crop.
- After cutting X of A m² the cumulative amount produced is `floor(ripeGrams × X / A)`. Credit only the difference. Cut as much area as time allows, carry up to 20 kg and leave excess as field grain. Prioritise collecting that grain on a later trip at 40 kg/hour. Uncut crop is potential production. On 1 October record the remaining potential as lost, reset crop counters, and keep cut stocks, claim and loss remainder. No crop appears automatically at camp.

## Saved records

P2.2 raised schema and rules 5 → 6, catalogue 2 → 3. Keep container 1 and the [refusal order](save-contract.md). Update the embedded data, digest, fixtures, both readers and both hosts together. Prior saves are disposable. Root order is `core, environment, history, settlements, terrain, transport`. Hash each subsystem. Use [canonical JSON](simulation-contract.md#canonical-state-v1) with ordinal keys, required fields and explicit nulls. Lists below group fields by type. Use u64 for ticks, day numbers, years and entity IDs, i32 for cells, counts and within-day time, i64 for quantities and aggregate counters. Cells are row-major indices unless using the existing event cell pair. A question mark allows null.

### World and households

| Record | Required fields |
| --- | --- |
| `environment` | `weather: Weather`, `fields: Field[]`, `sites: Site[]`, `days: Day<Renewal>[]`, `months: Month<Renewal>[]`, `older: Renewal` |
| Weather | `startTick: u64`, `rainPercent: i32`. Derive region, season, temperature and local mm. |
| Field | `cell: i32`, `householdId: u64`, `sownM2, tendedM2, cutM2: i32`, `springRainPercent: i32?`, `ripeGrams, storedGrams, lossRemainder: i64` |
| Site | `cell: i32`, `fishGrams, forageGrams, timberGrams: i64` |
| Add to each household | `lots: Lot[]`, `lossRemainder: i64`, `foodGap, fuelGap: Gap?`, `days: Day<Totals>[]`, `months: Month<Totals>[]`, `older: Totals` |
| Lot | `day: u64`, `good: string`, `grams: i64` |
| Gap | `firstDay, startEventId: u64`, `shortDays, missing: i64`. Null record unless a shortage is open. |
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
| `shortage-started`, `shortage-ended` | At camp, reason `food` or `fuel`. Store `firstDay: u64`, `shortDays, due, available, missing: i64`. Use milli-rations for food and grams for fuel. Due and available refer to the triggering day before consumption, including authorised seed. Round available food down to whole milli-rations. |

### Shortage history

Check each household's food and fuel separately once per closed day D. A day counts as short when its final missing amount is positive, however small. **History never authorises seed release.** The following defaults come from `records`.

1. **Start** when at least three days in the inclusive window from max(1, D − 29) through D were short. With no open Gap, emit one start at tick 24 × D. Set `firstDay` to the earliest short day in that window. Initialise `shortDays` to the number of short days and `missing` to their sum, including D once. Save these three values and the start ID in the Gap.
2. **Continue** an open Gap by counting each new short day and adding its deficit. Keep the totals when old days leave the window or the 90-day history. Full days add nothing. Never start again during an open episode.
3. **End** on the 30th consecutive full day for that need. Copy the episode's first day, total short days and cumulative missing into the end facts. Link the start as sole cause and clear that Gap. No other recovery event is emitted.
4. **Resume** from the saved Gap and daily totals. Derive both rolling tests and the consecutive seed test from closed days. Do not save a second window or reset an episode at month boundaries. Validate the open start's household, need, day and unmatched ID. Reconcile counters exactly when all days survive. For older episodes require at least the start totals plus the retained deficits after the start event day. Check both short-day counts and amounts, excluding all overlap. Reject a missing Gap when the window demands a start, or an open Gap after full recovery.

Test a 100-unit deficit on days 1, 15 and 30 only. Start at tick 720 with first day 1, three short days and 300 missing. No end after day 59. End at tick 1,440 with the same totals. Moving the third miss to day 31 gives no start. Also test a deficit of 100 on odd days 1 through 101 with every other day full. Save on day 100 and resume in a fresh process. Require one start on day 5, no end through day 130 and one linked end on day 131 with 51 short days and 5,100 missing. Keep routine meals out of history and preserve the existing replay probe's empty facts.

## Worked camp

Use the test catalogue with just roster row 1. Seed 7, 5 × 1, no channels or deposits. Columns 0–4 are lake, grass, grass, grass, forest. Elevations in cm are 0, 1000, 1000, 1000, 1000. Fertilities in ppm are 0, 100000, 1000000, 800000, 100000. All have 12 °C annual mean and 800 mm annual rain. The P2.4 survey selects column 2. Walking times per cell are closed, 100, 72, 72, 93. Column 3 is rain-fed.

In the test executable inject fixed daily choices and maximum batches **only**. Use the real planner, work, stores and loader. With one tool and all weather draws fixed at 100%, person 1 fishes 3,000 g at column 1 each day from 1 through 30. Person 2 gathers 20,000 g of firewood at column 4 on day 1. Person 1 sows 100 m² at column 3 on 1 April, tends it on 1 June and cuts it on 1 July. All other turns rest. This intentionally runs out of fuel and food. It isolates accounting from the choice of work.

| Committed tick | Grain at camp (g) | Loss remainder | Firewood (g) | Other checks |
| ---: | ---: | ---: | ---: | --- |
| 0 | 144,000 | 0 | 24,000 | One household, 3,200 milli-rations/day |
| 24 | 143,280 | 0 | 32,000 | Fish all eaten, 87,000 g left at site. Wood site has 99,980,000 g. |
| 96 | 141,120 | 0 | 0 | Day 4 has 8,000 g of fuel available against 12,000 g due. Missing 4,000 g. |
| 144 | 139,680 | 0 | 0 | Start fuel shortage, first day 4, three short days, 28,000 g missing |
| 744 | 119,276 | 800,000 | 0 | Fish pool empty. Day 31 used 1,920 g grain and lost 1,204 g. |
| 1,728 | 45,000 | 960,000 | 0 | Start food shortage, first day 70, three short days, 8,499 milli-rations missing |
| 1,752 | 43,080 | 960,000 | 0 | Seed feeds day 73. Both shortages stay open. |
| 2,160 | 35,046 | 960,000 | 0 | Before sowing |
| 3,624 | 4,499 | 460,000 | 0 | May's last meal cannot use protected seed. Month-end loss 45 g. |
| 3,648 | 2,579 | 460,000 | 0 | First June meal takes 1,920 g |
| 4,344 | 0 | 460,000 | 0 | 1,500 g seed used, 9,600 g ripe, none delivered |
| 4,353 | 0 | 460,000 | 0 | Mid-cut, 7,128 work seconds, 99 m² cut and 9,504 g stored at field |
| 4,354 | 9,600 | 460,000 | 0 | First cut trip home. Field store and cargo empty. |
| 4,368 | 7,680 | 460,000 | 0 | First harvest day's meal settled |

Fish and foraged food at camp are zero at each checkpoint, tools stay at one. No path forms from one daily round trip after decay. Day 70 has 661 g free, so ceil((38,400 − 661 × 20) / 12) = 2,099 milli-rations go unmet. At tick 3,600 there are 4,544 g and a loss remainder of 20,000. Days 148 and 150 were short, but day 149 was full. The next meal takes no seed, then spoilage removes 45 g. Apply June rules only after that.

At tick 4,368 require exactly two shortage starts and no ends. Food has 90 short days and 285,801 milli-rations missing. Fuel has 179 short days and 1,586,000 g missing. One full meal after harvest cannot end either episode. Resume before and after a seed release and across the May boundary. Compare event IDs and counters through the July meal.

For the dry pair inject 50% for **spring only**. Expect 4,800 g ripe and 2,880 g after the July meal. Differences before yield lock are weather or weather evidence only. Keep all other inputs and orders equal. A reliable floodplain counterpart keeps 9,600 g. Use a test-only weather provider keyed by absolute season start in the replay probe. Register the same provider on every launch, validate the saved current factor against it and never redraw a loaded season. No production override or fixture-only save fields.

Also run with zero tools. The day-one wood trip can still bring 20 kg (24,000 work seconds plus 310 walking). Confirm the meal and the longer cut. Compare uncapped fishing 72 versus 720 seconds away each way with stock available. Expect 3,582 versus 3,420 g. Check a second attempt on a reserved site spends no time there. Verify fresh expiry after three meals, seed release, an uncut October loss, a depleted forest, a saturated path, a failed founding and a day with no legal site.

## Two-year budget

Start each of the [five coastal camps](testing.md#reference-survey) with 144 kg per home. The earlier pooled calculation limited fishing to a 30-minute walk and overstated how much grain a camp needed. In the household review, some walks took 93 minutes each way. With the earlier, larger opening supply, four camps could eat for two years even with almost no farming. This is why acceptance now includes a run without sowing.

**Planning evidence only.** The two shortage columns below come from Claude’s household review of `71c38a9` with 144 kg, nearest fields and no path discounts. They cover two years. The remaining columns estimate potential crops separately, using the P2.4 graph at `0dfa88a`. Recheck household outcomes with the revised choices and actual paths. The earlier estimates are not pass criteria.

| Seed | Food-short household-days (homes affected) | Homes short with both springs at 50% | Nearby farm / wood / fish cells | Spring rain Y1 / Y2 (%) | Nearest Y1 crop (kg) | Fertility preference Y1 / Y2 crop (kg) |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 183 (2 of 12) | 3 | 325 / 332 / 3 | 62 / 133 | 2,267 | 2,402 / 4,261 |
| 7 | 0 (0 of 12) | 0 | 446 / 332 / 46 | 131 / 129 | 2,297 | 3,012 / 3,012 |
| 16 | 0 (0 of 12) | 0 | 421 / 88 / 59 | 138 / 138 | 2,180 | 3,518 / 3,518 |
| 42 | 0 (0 of 12) | 0 | 167 / 358 / 74 | 114 / 83 | 2,472 | 2,638 / 2,638 |
| 8760 | 0 (0 of 12) | 0 | 1,155 / 7 / 35 | 52 / 85 | 1,837 | 3,438 / 3,438 |

For the crop comparison use eligible non-camp cells within 1,800 seconds on foot at initial costs. Count fish once per qualifying land cell. Choose 12 fields by time, then higher fertility, then index for the earlier rule. Compare with 12 by higher fertility, then time, then index. Keep the same claims in year 2. Assume 3,000 m² planted and fully tended per field, 540 kg seed in total and no competing bookings. Use the actual fertility, reliable water and keyed spring rain. Sum ripe grams before rounding to the nearest kg. This is potential grain at the field. Actual deliveries depend on household decisions, labour and carrying capacity.

The camp starts with 192 hours a day including travel. Seasonal meal totals in rations are 3,604.2, 3,658.2, 3,713.6, 3,729.4 in year 1 and 3,663, 3,729.2, 3,785.2, 3,790.4 in year 2. On seed 8760 seven nearby wood cells allow at most 140 kg/day with one worker per cell, below 144 kg winter demand. Look for longer walks or unmet fuel. Search as far as the working day allows.

### Acceptance runs and handoff

Before marking P2.2 complete, append **observed** rows at ticks 8,760 and 17,520 for every seed. Run the following pairs in the test harness only.

1. Run normal household decisions and keyed weather, then repeat from the same opening state with sowing disabled for both years. Leave the seed, catalogue, grain and weather identical. Starting at tick 0 use zero planting target for the control, protect no seed and make no claims. Adults can use the freed time and food. Require zero planting inputs, field production and harvest events in the control. This measures the net effect of farming including its costs.
2. For each seed and checkpoint show both values and signed differences. Report household-days of food shortage avoided (control minus normal), missing milli-rations avoided, and extra closing grain in grams (normal minus control). Show grain at home and grain in the field separately. Zero or adverse differences are evidence to investigate. Repeat the pair with both spring factors fixed at 50%.
3. Report first short date, households affected, food and fuel deficits, longest consecutive runs, shortage starts and ends, seed used, m² sown, grain cut, spoiled and remaining, accessible timber and longest commute. Require at least one normal camp to feed and heat every household through both years and deliver a harvest in each. An isolated camp lacking accessible food after opening supplies must record a shortage. No deaths are expected.
4. Prove the crop reaches the table independently. Repeat the scripted worked camp with only sowing disabled and the dependent field orders omitted. At tick 4,368 expect zero grain and 3,200 milli-rations missed that day versus 7,680 g left and a full meal in the planted run. Keep the same fishing and firewood orders.
5. Measure the shared 07:00 search on each reference seed. Report visited cells, searches per camp per day, median and 95th-percentile elapsed milliseconds, hardware and build. Reuse one search for all household turns. Check a distant field, an exhausted local supply, no eligible land, loss of the last unclaimed field and cut grain awaiting pickup.

**Other checks and ownership**

- Reconcile every good at each transfer and each checkpoint. Sum camp stock, carried goods and field stores once. Opening plus extraction and cutting minus seed planted, meals, fuel and spoilage equals closing. Check wild stocks separately against renewal, retirement and extraction. Record uncut losses outside the physical grain ledger. Reverse worker iteration, compare reservations, and repeat with cold and warm caches. Test day 91 eviction and month 25 rollover, zero tools, contested sites and no active settlement.
- Use [fresh processes](save-contract.md) and both cross-platform directions. Save at tick 4,353 and immediately before and on the July and October boundaries. In a separate variant cap day-one fishing at 1,330 g and save at tick 10. After 86 s out and 10,640 s work the return is 74 s along an 86 s edge. At tick 10 the person carries all 1,330 g. The household receives it exactly once at tick 11. Compare next transfer, events, root and every subsystem digest to controls through the next boundary. Refuse duplicate lots, impossible progress, early discounts, oversubscribed tools, inconsistent cargo and stale weather without replacing the host.
- Coordinator publishes the shared record and view types, daily order interface, version changes, runner queries and test injection points before parallel editing. Simulation owns catalogue, trips, accounts, fields and weather. Tests own independent fixtures and replay. Client replaces survey labels with work and shows days of food, fuel, current job, field progress and remaining timber. Use the existing watch and replay. In the replay probe keep the repeat and 50-edge route tests with explicit work orders. Replace the old production survey and its fixed route and survey-time assertions with checks of actual P2.2 work. Check a real window against runner values. Supply the combined diff and results to read-only review.
- Keep faster viewing as a separate client decision. At 1× October starts after 6,552 seconds. Candidate 10× and 50× modes must preserve every tick and the first-movement pause. Keep the ford visual fix separate. Avoid additional whole-population scans and measure changed-resident updates in P2.6. Full inspectors, demographic effects, markets, livestock and soil exhaustion remain later work.

## Observed runs

Run on 2 January 2027 with the standard rules and dawn path prices, 512 × 512 regions, coast on. Repeat with `dotnet run -c Release --project tests/Society.ReplayProbe -- trial SEED normal|unsown keyed|dry`. "Normal / without" compares household decisions with the same start without sowing. Differences are signed so that a positive number favours farming. Homes affected are in brackets.

| Seed | Tick | Food-short household-days, normal / without | Days avoided | Missing milli-rations, normal / without | Missing avoided | Grain at home (g), normal / without | Extra grain (g) |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 8,760 | 31 (2) / 0 (0) | −31 | 26,146 / 0 | −26,146 | 2,367,978 / 959,199 | +1,408,779 |
| 0 | 17,520 | 124 (2) / 199 (3) | +75 | 111,948 / 175,279 | +63,331 | 4,101,047 / 335,263 | +3,765,784 |
| 7 | 8,760 | 0 / 0 | 0 | 0 / 0 | 0 | 3,492,427 / 1,416,087 | +2,076,340 |
| 7 | 17,520 | 0 / 0 | 0 | 0 / 0 | 0 | 5,039,813 / 1,129,878 | +3,909,935 |
| 16 | 8,760 | 0 / 0 | 0 | 0 / 0 | 0 | 3,956,675 / 1,415,185 | +2,541,490 |
| 16 | 17,520 | 0 / 0 | 0 | 0 / 0 | 0 | 5,914,566 / 1,132,013 | +4,782,553 |
| 42 | 8,760 | 0 / 0 | 0 | 0 / 0 | 0 | 3,169,565 / 1,442,932 | +1,726,633 |
| 42 | 17,520 | 0 / 0 | 0 | 0 / 0 | 0 | 4,429,217 / 1,172,897 | +3,256,320 |
| 8760 | 8,760 | 0 / 0 | 0 | 0 / 0 | 0 | 3,831,109 / 1,372,884 | +2,458,225 |
| 8760 | 17,520 | 0 / 0 | 0 | 0 / 0 | 0 | 5,659,976 / 1,043,514 | +4,616,462 |

No grain lay at a field, no ripe crop was lost and no fuel was missed at any checkpoint. With both springs at 50% only the normal run on seed 0 changes. It ends with 162 short household-days in 2 homes, 158,627 milli-rations missing and 2,319,444 g at home. That still avoids 37 short days and 16,652 milli-rations. On the other seeds every field chosen is on a reliable floodplain.

Totals of the normal runs with keyed weather:

| Seed | Tick | First short day | Longest run (days) | Starts / ends | Seed used (g) | Sown (m²) | Cut and delivered (g) | Spoiled (g) | Timber in reach (t) | Longest walk one way (s) |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 8,760 | 165 | 17 | 2 / 2 | 540,000 | 36,000 | 2,332,504 | 203,069 | 2,004,997 | 4,988 |
| 0 | 17,520 | 165 | 17 | 4 / 4 | 990,000 | 66,000 | 5,863,148 | 555,658 | 2,003,495 | 4,988 |
| 7 | 8,760 | none | 0 | 0 / 0 | 540,000 | 36,000 | 3,012,183 | 292,042 | 850,096 | 2,246 |
| 7 | 17,520 | none | 0 | 0 / 0 | 1,080,000 | 72,000 | 6,024,366 | 783,101 | 850,090 | 2,276 |
| 16 | 8,760 | none | 0 | 0 / 0 | 540,000 | 36,000 | 3,524,123 | 320,654 | 225,496 | 1,880 |
| 16 | 17,520 | none | 0 | 0 / 0 | 1,080,000 | 72,000 | 7,048,246 | 893,374 | 225,489 | 1,936 |
| 42 | 8,760 | none | 0 | 0 / 0 | 540,000 | 36,000 | 2,638,430 | 273,136 | 1,636,197 | 1,572 |
| 42 | 17,520 | none | 0 | 0 / 0 | 1,080,000 | 72,000 | 5,276,860 | 708,270 | 1,635,493 | 1,602 |
| 8760 | 8,760 | none | 0 | 0 / 0 | 540,000 | 36,000 | 3,440,799 | 311,015 | 360,595 | 2,679 |
| 8760 | 17,520 | none | 0 | 0 / 0 | 1,080,000 | 72,000 | 6,881,598 | 858,437 | 360,090 | 2,679 |

### What the runs show

- **Farming first makes seed 0 worse.** Households 5 and 9 need 3.7 rations a day, as their children are teenagers. After planting 45 kg each they ran out of food in June. Priority 2 then always came before tending, so their fields gave 100 kg and most others 200 kg. They ate their seed the next spring and sowed nothing. At tick 17,520 they held about 20 kg each while every neighbour had at least 344 kg. This follows the daily orders as written. Sharing, trade or a different order of work would change it, and P2.2 has none of these.
- **Four camps do not need to farm for two years.** Without sowing nobody on seeds 7, 16, 42 or 8760 missed a meal, and each camp still had over 1,000 kg of grain. Wild food is generous enough to hide the value of a harvest. Consider this before P2.5 makes hunger matter.
- The review estimate for seed 0 was 183 short household-days in 2 homes, and 3 homes with dry springs. The simulation gives 124 days in 2 homes, and still 2 homes when dry.

The morning search on a 4-core x64 container in Release, over 200 samples on a graph that was already built:

| Seed | Cells visited | First (ms) | Median (ms) | 95th percentile (ms) |
| ---: | ---: | ---: | ---: | ---: |
| 0 | 37,121 | 189 | 14.8 | 16.7 |
| 7 | 34,345 | 159 | 13.6 | 19.2 |
| 16 | 39,778 | 131 | 14.0 | 17.7 |
| 42 | 53,760 | 210 | 18.1 | 27.1 |
| 8760 | 85,248 | 184 | 28.0 | 39.7 |

All households share one search per morning by design. The searches per day were not counted.
