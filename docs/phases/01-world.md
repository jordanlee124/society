# Phase 1 — Living world

[Roadmap](../roadmap.md) · [Architecture](../architecture.md) · [Testing](../testing.md) · [Workflow](../workflow.md)

Start with the project skeleton. Keep P1.1 under one owner. Once the clock and terrain query shape are agreed, map presentation and generation can progress independently.

## Relevant specifications

[World generation](../systems/world.md) · [Player experience and inspection](../systems/observer.md) · [Visual direction](../systems/visuals.md)

## Tasks

- [ ] **P1.1 — Project skeleton**
  - Check available tools and select compatible Godot 4 .NET and .NET SDK versions. Create the C# simulation library, headless console, xUnit tests and minimal Godot host. Reference the library from both hosts. Add generated-file ignores and verified README commands. Leave terrain and the clock to later tasks.
  - **Verify** — Build the projects, run a smoke test against the library, run the console and load the empty Godot scene. Document missing tool checks explicitly. Confirm the library builds without a Godot reference.

- [ ] **P1.2 — Clock, seeds and world contract** (after P1.1)
  - Define world settings, calendar, stable IDs, independent random streams and a read-only terrain query contract. Supply a tiny fixture. Add headless seed and tick inputs.
  - **Verify** — Check an exact day boundary, coincident calendar boundaries, zero ticks and repeated seeds. An unrelated stream must not change terrain draws.

- [ ] **P1.3 — Terrain and climate** (after P1.2)
  - Generate continents, coastlines, elevation, slope, temperature and rainfall with configurable dimensions. Return a canonical headless summary.
  - **Verify** — Compare equal seeds, a different seed, invalid dimensions and the 512 × 512 target. Check cell ranges.

- [ ] **P1.4 — Water, biomes and deposits** (after P1.3)
  - Resolve drainage, rivers, lakes, soil, woodlands, biomes and accessible deposits. Supply water access, movement cost and site data.
  - **Verify** — Trace drainage to valid endpoints. Test a flat basin and inspect a known deposit.

- [ ] **P1.5 — Map, camera and inspection** (after P1.2)
  - Use the fixture to draw a terrain view with pan, zoom, pause, stepping and cell selection. Use the same query for generated maps.
  - **Verify** — Check corner selection, cursor alignment and paused state. Compare fixture values with headless output.

- [ ] **P1.6 — Persistence and replay** (after P1.4, P1.5)
  - Connect the generated terrain to the map and compare with headless values. Save a versioned snapshot at a tick boundary. Restore world, settings, clock, ID counters and random state in both hosts. Handle invalid files.
  - **Verify** — Resume at a nonzero tick and compare the continued run with an uninterrupted one. Reject a corrupt save without losing the live world.

## Phase demonstration

Generate, inspect, save, reload and revisit the same river on a recorded seed. Demonstrate identical data in both hosts.
