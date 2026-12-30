# Phase 1 — Living world

[Roadmap](../roadmap.md) · [Architecture](../architecture.md) · [Testing](../testing.md) · [Workflow](../workflow.md)

Start with the project skeleton. Keep P1.1 under one owner. Once P1.2a and P1.2b pass, map presentation and generation can progress independently.

## Relevant specifications

[World generation](../systems/world.md) · [Player experience and inspection](../systems/observer.md) · [Visual direction](../systems/visuals.md)

## Tasks

- [ ] **P1.1 — Project skeleton**
  - Check `dotnet --info` and `godot --version`, confirm the editor supports C#, and select compatible Godot 4 .NET and .NET SDK versions. Create the C# simulation library, headless console, xUnit tests and minimal Godot host. Reference the library from both hosts. Add generated-file ignores and verified README commands. Leave terrain and the clock to later tasks.
  - **Verify** — Build the projects, run a smoke test against the library, run the console and load the empty Godot scene. Document missing tool checks explicitly. Confirm the library builds without a Godot reference.

- [ ] **P1.2a — Authoritative rules and runner** (after P1.1)
  - Implement the [simulation contract](../simulation-contract.md), recording handlers for future systems and an initial canonical fixture. The coordinator owns shared types and the headless runner. Accept seed, dimensions and tick count. Emit the checkpoint tick and per-subsystem and root hashes.
  - **Verify** — Check the three published draw vectors, unrelated calls, insertion order, bounds, zero ticks, midnight, tick 8,760 and tick 61,320. Compare two fresh processes. Record platform coverage.

- [ ] **P1.2b — Host and view contract** (after P1.2a)
  - Publish the [read-only C# view and 2 × 2 fixture](../view-contract.md). Wire pause and step semantics into a host adapter. Enable headless cell queries. Leave rendering to P1.5.
  - **Verify** — Compare all four cells and edge probes, retain a prior immutable view across a step, and confirm that different host pacing gives identical hashes at equal ticks. After this task passes, use the [parallel editing exercise](../workflow.md) to assess concurrent work separately.

- [ ] **P1.3 — Terrain and climate** (after P1.2b)
  - Generate continents, coastlines, elevation, slope, temperature and rainfall with configurable dimensions. Return a canonical headless summary.
  - **Verify** — Compare equal seeds, a different seed, invalid dimensions and the 512 × 512 target. Check cell ranges.

- [ ] **P1.4 — Water, biomes and deposits** (after P1.3)
  - Resolve drainage, rivers, lakes, soil, woodlands, biomes and accessible deposits. Supply water access, movement cost and site data.
  - **Verify** — Trace drainage to valid endpoints. Test a flat basin and inspect a known deposit.

- [ ] **P1.5 — Map, camera and inspection** (after P1.2b)
  - Follow the [presentation defaults](../view-contract.md). Use the fixture to draw a terrain view with pan, zoom, pause, stepping and cell selection. Use the same query for generated maps.
  - **Verify** — Check corner selection, cursor alignment and paused state. Compare fixture values with headless output and inspect rendered captures.

- [ ] **P1.6 — Persistence and replay** (after P1.4, P1.5)
  - Connect the generated terrain to the map and compare with headless values. Save a versioned WorldSave at a tick boundary. Restore world, settings, clock, ID counters, seed and pending decisions in both hosts. Handle invalid files.
  - **Verify** — Resume at a nonzero tick and compare the continued run with an uninterrupted one. Run the [fresh-process, interruption and performance checks](../testing.md). Inspect generated terrain in a rendered window.

## Phase demonstration

Generate, inspect, save, reload and revisit the same river on a recorded seed. Demonstrate identical data in both hosts.
