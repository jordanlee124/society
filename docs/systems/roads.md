# Paths, roads and crossings

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/02-settlements.md)

Derive roads from actual journeys. Founders must be able to walk over suitable open land before a path exists.

Use the [P2.4 walking contract](../walking.md) for the first camp, route costs, fords, path wear, area queries and replay. The rules below also cover later transport phases.

## Movement and wear

- Find a passable route using distance, slope, terrain, clearance, crossings and existing improvements. Keep walking, carts and later boats distinct. Never let a finite cost turn impassable water into a road.
- Track completed movement along segments, including use by residents, goods and armies. Decay recent traffic estimates. Repeated foot traffic can establish a path and lower future travel costs.
- Compare the time saved by grading, paving or bridging against materials, labour, upkeep and available funds. An improvement is a construction project with a completion date.
- Expose busy frontage to [building placement](settlements.md). Congestion and costs can favour new crossings. Low use and inadequate maintenance can degrade a road.
- Apply the [route cache rules](../architecture.md). Invalidate affected routes when a bridge opens, floods or collapses. Reroute from actual position, wait or return. Use the same travel costs for [merchant decisions](trade.md) and physical trips.

## Checks

Repeated walks should form a route between a field and granary with no initial road. An unused shortcut should see no wear. Compare two banks before and after funding a bridge, then remove it with a loaded cart approaching. Inspect traffic, construction costs, route length and reason for delay.
