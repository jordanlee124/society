# World generation

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/01-world.md)

Use the [shared scale and integer units](../simulation-contract.md). Build a world that explains where people settle, which goods they produce and how easily they can reach each other.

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

## Checks

Compare two generations cell by cell for the same seed and settings. Trace every river to sea or a recorded basin without cycles. Include a flat plateau, landlocked basin, all-water map and two islands with no ground connection. Reject invalid settlement sites before scoring them.
