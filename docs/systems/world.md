# World generation

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/01-world.md)

Use the [shared scale and integer units](../simulation-contract.md). Build a world that explains where people settle, which goods they produce and how easily they can reach each other.

## P1.3 region boundary

Generate a rectangular region (default 51.2 km per side). Land can continue beyond any edge. No wrapping, incoming flow or compulsory ocean border. Flood from every edge cell at or below 0 cm through orthogonal neighbours at or below 0 cm. Mark all reached cells as sea. Inland depressions use the lake rule below.

## Generation order

1. Use the world seed and generation settings to create land masses, islands, coastlines, elevation, valleys and mountain passes.
2. Derive slope, temperature and rainfall. Establish ocean outlets, lake basins, downhill drainage and river flow accumulation. Resolve flat areas deterministically.
3. Derive soil fertility, floodplains and vegetation. Distinguish grasslands, forests, deserts, wetlands and cold regions.
4. Place renewable resources and finite mineral deposits. Identify accessible freshwater, navigable stretches, natural harbours and difficult crossings.
5. Expose terrain to [site selection](settlements.md), [routing](roads.md), [production](production.md) and the map inspector. Report unsuitable seeds when the requested start cannot fit.

| Field | Decision it influences |
| --- | --- |
| Elevation and slope | Foundation cost, travel time, visibility and defence |
| Soil, rainfall and temperature | Crop suitability, growing season and water reliability |
| Vegetation and reserves | Harvestable quantities, clearing cost and regrowth |
| Flow, depth and coastline | Mills, crossings, drinking water, flooding and shipping |
| Geology | Mine placement, extraction cost and remaining ore |

Keep baseline geography distinct from [changing conditions](environment.md). Cache derived maps only when they can be rebuilt consistently.

## P1.4 drainage and rivers

1. Seed a priority flood with every sea cell at surface 0 cm and every other boundary cell at its elevation. Mark seeds visited. Sea absorbs flow. Other boundary cells drain off-map.
2. Pop the lowest surface, breaking ties by row-major index. Visit unseen north, east, south, west, north-east, south-east, south-west and north-west neighbours in that order. On insertion mark each visited, set its downstream parent to the popped cell and its surface to the higher of its elevation and the popped surface. Keep original elevation. Non-sea cells below their surface are lakes filled to spill level. After the flood, change the parent of each cell that has one and has a neighbour with a lower surface to the neighbour with the steepest fall. Compare falls multiplied by 1,414 for the first four directions and by 1,000 for diagonals, and keep the first of equals. Then give each connected lake, meaning neighbouring lake cells with equal surfaces, one outlet: its first popped cell. Its other cells drain there breadth-first through the lake, visiting neighbours in the order above. Flow follows parents through lakes and flats without cycles.
3. Give each non-sea cell one unit of catchment area. In reverse pop order add each total to its parent if present. A land cell with at least 100 contributing cells (1 km² including itself) is a channel. It emits one downstream [river segment](../view-contract.md) from centre to parent centre, carrying the flow defined below. Open water emits none, except a lake cell that spills onto land. Omit dry beds with fewer than 1,000 contributing cells. Emit in row-major source order.
4. At a land outlet end the segment at the midpoint of the outward cell face, preferring north, east, south, west at corners. A map-edge endpoint may equal the world extent. It is drawable even where cell picking excludes that coordinate.

## River flow

Catchment area decides where a channel can form. Climate decides how much water it carries. Compute flow once when terrain is generated, with integers throughout, and store it on each river segment. Nothing here runs per tick.

1. **Evaporation.** With temperature `t` in tenths of a degree, floored at zero, potential evaporation is `E = 300 + 25 × t / 10 + t³ / 20,000` mm per year. This and the next step follow Turc's formula.
2. **Runoff.** Wetness is `W = 1,000 × rain / E`. Land evaporates `1,000 × rain / √(900,000 + W²)` mm, at most the rain. The rest runs off. Rain rises by 80 mm per 100 m of height, so hills yield far more than the plains below. A lake cell instead yields `rain − E`, which can be negative. One millimetre over a cell is 10 m³.
3. **Dry season.** Groundwater feeds rivers when rain fails. The dry-season rate is a share of runoff that rises evenly from 0% at `W = 400` to 50% at `W = 1,500`. A lake with negative yield loses the full amount in both seasons, summed over the lake and taken where it drains.
4. **Seepage.** A channel cell outside open water loses water to dry ground: nothing at `W = 700` or above, rising evenly to 31,536 m³ per year (1 litre per second) at `W = 350` or below. The loss is the same in both seasons.
5. **Routing.** In reverse pop order each cell passes `max(0, inflow + own yield − seepage)` to its parent, once for the mean and once for the dry season. Tributaries therefore add to the river they join, small streams die out in deserts, and a river with enough water from wet mountains crosses them. Sea only receives. A connected lake that would evaporate more than it receives in an average year never fills to its outlet. Its bed is a **salt pan**: land without fertility, fresh water or building ground. Record what each cell removes, so that all runoff equals flow reaching the sea or map edge plus losses.
6. **Regime.** Divide by 31,536 for litres per second. A segment is **permanent** with a dry-season flow of at least 5, **seasonal** with a mean of at least 1, and otherwise a **dry bed**. Channel width is 16 cm × √(mean flow).

### What rivers change

| Consumer | Rule |
| --- | --- |
| Fresh water | Lakes that overflow in an average year and permanent rivers are reliable. Report the walk to seasonal water separately and never treat it as year-round supply |
| Floodplain | Dry land at most 2 m above, and at most eight cells upstream of, a lake or a river with a mean flow of at least 100 litres per second |
| Fertility | A floodplain on reliable water ignores the rain limit and then recovers a third of what is missing, scaled by warmth. One on a seasonal river only recovers a sixth |
| Biome | A floodplain on reliable water in a desert climate is grass. Wetland needs reliable water |
| Crossing | A dry bed adds no time. A flowing river can be forded unless it is at least 10 m wide or runs through slopes of 15% or more, which need a bridge or boat |
| Navigation | A river with a dry-season flow of at least 2,000 litres per second and a fall of at most 1% along the segment, measured to the water surface where it meets a lake or the sea, carries boats all year. Open water is navigable from 2 m deep |
| Settlement | Score water, food, building ground, trade and flood risk separately for [site selection](settlements.md). Land 2 km or more from reliable water is unsuitable, as is a slope of 15% or more. Slopes up to 2% score full ground, and trade counts within 5 km of a navigable river, a navigable lake or a sheltered harbour. Deep sea off an exposed shore gives none. The total weighs water 30%, food 30%, ground 20% and trade 20%, less 15% on a floodplain |

### Future improvements

- **Vessel-specific navigation:** replace the single depth and flow limits with limits for each [vessel type](trade.md), so that small boats can use smaller rivers. Check harbour depth then too, since only shelter counts now.
- **Seasonal flooding:** vary river flow through the year, so that floodplains flood, recover and renew their soil as [conditions change](environment.md).

## Checks

Compare equal seeds cell by cell. Trace every downstream chain to sea or a map edge. On a 3 × 3 rim at 100 cm with a 20 cm centre, expect an 80 cm lake. Lower the north middle rim to 20 cm and expect a dry centre draining north. Test a flat plateau, all sea and two disconnected islands. Sum terminal flows and compare with the non-sea cell count. Check river emission at 99 and 100 units. Balance runoff against terminal flow and losses. Compare permanent river density in wet and dry land. Run a river from wet hills across a desert, then remove the hills' rain and expect a dry bed. Reject invalid settlement sites before scoring them.
