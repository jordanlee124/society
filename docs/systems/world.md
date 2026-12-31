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
2. Pop the lowest surface, breaking ties by row-major index. Visit unseen north, east, south, west, north-east, south-east, south-west and north-west neighbours in that order. On insertion mark each visited, set its downstream parent to the popped cell and its surface to the higher of its elevation and the popped surface. Keep original elevation. Non-sea cells below their surface are lakes filled to spill level. After the flood, change the parent of each cell that has one and has a neighbour with a lower surface to the neighbour with the steepest fall. Compare falls multiplied by 1,414 for the first four directions and by 1,000 for diagonals, and keep the first of equals. Flow follows parents through lakes and flats without cycles.
3. Give each non-sea cell one unit of catchment area. In reverse pop order add each total to its parent if present. A land cell with at least 100 contributing cells (1 km² including itself) emits one downstream [river segment](../view-contract.md) from centre to parent centre. Omit segments starting in open water. Emit in row-major source order.
4. At a land outlet end the segment at the midpoint of the outward cell face, preferring north, east, south, west at corners. A map-edge endpoint may equal the world extent. It is drawable even where cell picking excludes that coordinate.

## Checks

Compare equal seeds cell by cell. Trace every downstream chain to sea or a map edge. On a 3 × 3 rim at 100 cm with a 20 cm centre, expect an 80 cm lake. Lower the north middle rim to 20 cm and expect a dry centre draining north. Test a flat plateau, all sea and two disconnected islands. Sum terminal flows and compare with the non-sea cell count. Check river emission at 99 and 100 units. Reject invalid settlement sites before scoring them.
