# Phase 1 — Living world

[Roadmap](../roadmap.md) · [Architecture](../architecture.md) · [Testing](../testing.md) · [Workflow](../workflow.md)

The **coordinator** owns P1.1, the runner, shared interfaces, host adapter, shared fixture, `project.godot`, the main scene and P1.6 wiring from generator to map. The main scene supplies the host to the map. After P1.2b passes, **society-simulation** owns P1.3–P1.4 generation and **society-client** owns the P1.5 map child scene, controls and river overlay. **society-tests** owns independent tests. Assign disjoint paths per the [workflow](../workflow.md).

## Relevant specifications

[World generation](../systems/world.md) · [Player experience and inspection](../systems/observer.md) · [Visual direction](../systems/visuals.md)

## Tasks

- [x] **P1.1 — Project skeleton**
  - Check `dotnet --info` and `godot --version`, confirm the editor supports C#, and select compatible Godot 4 .NET and .NET SDK versions. Create the C# simulation library, headless console, xUnit tests and minimal Godot host. Reference the library from both hosts. Add generated-file ignores and verified README commands. Leave terrain and the clock to later tasks.
  - **Verify** — Build the projects, run a smoke test against the library, run the console and load the empty Godot scene. Document missing tool checks explicitly. Confirm the library builds without a Godot reference.

- [x] **P1.2a — Authoritative rules and runner** (after P1.1)
  - Implement the [simulation contract](../simulation-contract.md), recording handlers for future systems and an initial canonical fixture. The coordinator owns shared types and the headless runner. Accept seed, dimensions and tick count. Emit the checkpoint tick and per-subsystem and root hashes.
  - **Verify** — Check the three published draw vectors, unrelated calls, insertion order, bounds, zero ticks, midnight, tick 8,760 and tick 61,320. Compare two fresh processes. Record platform coverage. Checked so far on Linux x64 with SDK 10.0.116 and runtime 10.0.16. [GitHub Actions](../../.github/workflows/checks.yml) has since matched Linux x64 and Windows x64 byte for byte on the same versions.

- [x] **P1.2b — Host and view contract** (after P1.2a)
  - Publish the [read-only C# view and 2 × 2 fixture](../view-contract.md). Wire pause and step semantics into a host adapter. Enable headless cell queries. Leave rendering to P1.5.
  - **Verify** — Compare all four cells and edge probes, retain a prior immutable view across a step, and confirm that different host pacing gives identical hashes at equal ticks. After this task passes, use the [parallel editing exercise](../workflow.md) to assess concurrent work separately.

- [x] **P1.3 — Terrain and climate** (after P1.2b)
  - Generate a [bounded region](../systems/world.md) with configurable dimensions, elevation, slope, temperature, rainfall and optional coastline. Return a canonical headless summary.
  - **Verify** — Compare equal seeds, a different seed, invalid dimensions and the 512 × 512 target. Check cell ranges.

- [x] **P1.4 — Water, biomes and deposits** (after P1.3)
  - Resolve drainage, rivers, lakes, soil, woodlands, biomes and accessible deposits. Supply water access, movement cost and site data.
  - **Verify** — Trace drainage to valid endpoints. Check the basin and boundary fixtures, accumulated flow and a known deposit.

- [x] **P1.5 — Map, camera and inspection** (after P1.2b)
  - Follow the [presentation defaults](../view-contract.md). Use the fixture to draw a terrain view with pan, zoom, pause, stepping and cell selection. Draw the fixture river through the same segment API used for generated rivers.
  - **Verify** — Check corner selection, cursor alignment and paused state. Compare fixture values with headless output and inspect rendered captures.

- [x] **P1.6 — Persistence and replay** (after P1.4, P1.5)
  - Connect the generated terrain to the map and compare with headless values. Save a versioned WorldSave at a tick boundary. Restore world, settings, clock, ID counters, seed and pending decisions in both hosts. Handle invalid files.
  - **Verify** — Resume at a nonzero tick and compare the continued run with an uninterrupted one. Run the [fresh-process, interruption and performance checks](../testing.md). Inspect generated terrain in a rendered window and compare one river outlet with its headless coordinates. Checked on Linux x64 and Windows x64 with SDK 10.0.116 and runtime 10.0.16: each system's tests pass, both replay to the same bytes, and each continues the other's saves. Godot 4.8 is checked on Linux x64 only.
  - **Measured** — Seed 42 at 512 × 512, Release, runtime 10.0.16, Ubuntu 24.04, 4 virtual CPUs of an Intel Xeon at 2.10 GHz, 15 GiB RAM, ext4 on a virtual disk. Five samples after one warm-up, as median and worst: generation 1.81 s and 1.84 s, save over an existing slot with a backup 0.68 s and 0.73 s, load 0.16 s and 0.16 s. Peak resident memory was 545 MiB for all of them in one process. The file is 2.2 MB for 8.2 MB of state. 8,760 ticks take under 3 ms, but no system runs yet.

## Phase demonstration

Generate, inspect, save, reload and revisit the same river on a recorded seed. Demonstrate identical data in both hosts.

**Status** — Complete on 1 January 2027. Seed 42 was generated and saved by the runner, reopened in the game window, and the river outlet at cell 129,55 matched the runner's query before and after the game saved it. Both hosts reported the same state digest.

**Outstanding** — Windows graphical testing. Windows x64 passes the automated tests and the replay and save comparison, but the Godot window, map drawing and Save and Load controls have only run on Linux x64. Run `MapCheck`, `RiverCheck` and `SaveCheck` from the [README](../../README.md) on a Windows machine with a display.
