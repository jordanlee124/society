# P1.2b · Read-only world view

[Phase 1](phases/01-world.md) · [Simulation rules](simulation-contract.md) · [Visual design](systems/visuals.md)

The coordinator publishes these engine-independent types in the `Society.Simulation` namespace and freezes them with the fixture before P1.3 and P1.5 split.

## Ownership and timing

The host owns its simulation instance. One thread advances it synchronously in Phase 1. In Godot this is the main thread. The headless runner can advance any exact number of ticks without sleeping. A future worker thread must still have one writer, ordered inputs and atomic publication of complete views. Only Godot's main thread touches scene objects.

At 1× request one simulated hour per real second. Accumulate elapsed host time, finish whole ticks and keep fractional time for presentation. Limit catch-up to four ticks per frame, retaining outstanding time while running. Report achieved speed. Pause stops accumulation, discards outstanding host time and shows the latest committed positions immediately. A single step while paused advances exactly one hour. Never skip simulated hours to catch up. Inspectors always identify the committed tick.

A **WorldView** exposes one committed tick. Keep the current and previous published views valid through interpolation. Share immutable terrain between ticks and replace only changed regions. Consumers cannot mutate backing collections. A **WorldSave** contains all state required for restart, including hidden queues and reservations. The view is insufficient for restart.

## Minimum C# surface

```csharp
public readonly record struct CellView(
    int ElevationCm, int TemperatureDeciC, int AnnualRainMm,
    int FertilityPpm, string BiomeKey, bool IsOpenWater);

public enum RiverRegime { DryBed, Seasonal, Permanent }

// Regime and WidthCm are computed properties. See world.md, "River flow".
public readonly record struct RiverSegment(
    long X1Cm, long Y1Cm, long X2Cm, long Y2Cm, int MeanFlowLps, int DryFlowLps);

public interface IWorldHost
{
    IWorldView Current { get; }
    bool IsPaused { get; }
    void SetPaused(bool paused);
    bool TryStep();
    int AdvanceFrame(System.TimeSpan elapsed);
}

public interface IWorldView
{
    ulong Tick { get; }
    int WidthCells { get; }
    int HeightCells { get; }
    ulong TerrainRevision { get; }
    bool TryCell(int column, int row, out CellView value);
    bool TryCellAtCm(long xCm, long yCm, out int column, out int row);
    System.Collections.Generic.IReadOnlyList<RiverSegment> Rivers { get; }
}
```

New worlds start paused at tick 0. The main scene alone calls `AdvanceFrame` once per frame. The map controls call `SetPaused` and `TryStep`. Setting the same pause state does nothing. `TryStep` succeeds only while paused and leaves the host paused. `AdvanceFrame` throws `ArgumentOutOfRangeException` for negative time, returns zero while paused and otherwise returns ticks committed under the catch-up rule. Test 5.5 seconds running → 4 ticks, zero elapsed → 1 more, pause and resume → 0 ticks after another half second.

`TryCellAtCm` rejects negative and upper-bound coordinates before dividing by 10,000 per the [scale rules](simulation-contract.md). Both lookups return false with default outputs on failure. Terrain revision starts at zero and increments on terrain or river changes. Drop caches on world replacement.

Phase 1 keys are case-sensitive. Only `sea` and `lake` set `IsOpenWater`. Land keys are `grass`, `forest`, `rock`, `desert`, `wetland`, `tundra` and `salt-pan`. Reject unknown keys. Rivers are a separate immutable overlay.

## Shared fixture

In `src/Society.Simulation/Fixtures/WorldFixtures.cs`, define `public static class WorldFixtures` with `public static IWorldHost CreateTiny()` in the shared namespace. Each call returns an independent host for Godot, the runner or tests. Include one synthetic river from (5000,5000) to (15000,5000) cm with a mean flow of 900 and a dry-season flow of 400 litres per second. This hand-built view bypasses generation thresholds.

Use this 2 × 2 fixture at tick 0. A dry grass cell at (0,0) and open water at (1,0) catch axis swaps. Verify centimetre positions (9999,0), (10000,0), (20000,0) and (−1,0) resolve to grass, lake, outside and outside.

| Column | Row | Elevation cm | Temperature tenths °C | Rain mm/year | Fertility ppm | Biome | Open water |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 0 | 0 | 1200 | 165 | 800 | 800000 | grass | false |
| 1 | 0 | 500 | 170 | 850 | 0 | lake | true |
| 0 | 1 | 1600 | 150 | 920 | 600000 | forest | false |
| 1 | 1 | 4000 | 125 | 650 | 100000 | rock | false |

## P1.5 presentation

Start with a Godot 2D map, one CPU-built RGBA8 terrain image uploaded as an ImageTexture with nearest filtering and one texel per cell. Use separate overlays for geometry and labels. Rebuild on terrain revision or world replacement. Avoid one scene node per cell. Draw river width from flow: never narrower than the true width at the current zoom, with a readable minimum that still ranks rivers by flow. When zoomed out, leave out the smallest channels first. Draw seasonal channels and dry beds in their own broken styles and list the styles in the legend.

Fit the world at minimum zoom. At maximum zoom allow 800 logical pixels per 100 m cell, or the fit scale if larger. Zoom around the cursor, centre any dimension smaller than the viewport and reject clicks in the margins. Route clicks to UI, moving entities, buildings, infrastructure and finally terrain, in that order. Within a layer choose the closest hit, then stable ID. Hide unavailable layers until implemented.

Test coordinate transforms, edge clicks, pause and view immutability automatically. Capture the fixture in P1.5 and a recorded generated seed in P1.6 from a rendered Godot window at fit and close zoom. Check that the fixture line joins grass to lake across the top row. Inspect colour orientation, labels, selection, resize behaviour and alignment against the headless query. Record version, resolution and tick. A headless logic pass alone cannot verify the picture.

## P2.4 first camp

Use the [founding records](founding.md) to place a temporary camp marker at its actual cell centre. At fit zoom show the camp and resident count. At local zoom show walkers and their selected route. Group overlapping stationary residents with a count. Keep selection by stable ID, including after arrival. A camp uses building pick priority. On failure show the recorded reason and no marker. On load discard old markers and paths even if both terrain revisions are zero.

Capture the real Godot window at fit and local zoom for a new camp, a person midway through a walk with a bend, and the resumed trip. Compare IDs, endpoint and arrival tick to the runner. A loaded view starts paused at the saved position. No invented walk plays on load.

## P2.2 stores, fields and seasons

`IWorldView` adds `Weather`, `TryHousehold`, `HouseholdsOf` (paged like people), `TrySite`, `FieldsIn` and `RecentEvents`. Each answers from the committed tick without changing it. Show days of food and fuel, protected seed, the current job and cargo, field progress, wild stocks and open shortages. Food cover leaves out protected seed and everything that is not home yet. `Checks/SubsistenceCheck.tscn` compares the window with the view, using a save from the runner to reach a crop or a shortage. It takes `--load FILE`, `--out DIR` and `--need sown,ripe,shortage`.

## P2.4 and P4.2 motion

Expose a read-only per-entity polyline for the elapsed hour with stable ID, centimetre waypoints and strictly increasing second offsets from 0 to 3,600. Include corner times, early stops and waits. Represent stationary periods by repeated positions. Sample the polyline at the presentation fraction of the latest interval. At 1× this compresses an hour into a second. Only animate the latest completed interval when several ticks finish in one frame. Offer a slower inspection replay of the recorded path for short walks. A paused step snaps to the authoritative endpoint. Never infer a straight line through a bend or extrapolate beyond the last tick.

Test a 90-degree walk arriving after 90 seconds, waiting for the rest of the hour, and a cart halted at a bridge. Rendered interpolation is disposable. Active routes, remaining durations and unspent movement are simulation state.
