# Technical architecture

[Project index](../README.md) · [Task sequence](roadmap.md) · [Verification](testing.md)

The proposed stack is **Godot 4 .NET with C#**. Choose and record compatible Godot and .NET SDK versions during P1.1. The following paths and interfaces describe the planned implementation.

## Repository layout

```text
src/
  Society.Simulation/    standalone C# library
    Core/                IDs, clock, random streams, scheduling, snapshots
    World/ Geography/    terrain, water, climate, natural resources
    Population/ Households/ Employment/
    Economy/ Production/ Trade/
    Settlements/ Construction/ Transport/
    Government/ Diplomacy/ Military/
    Technology/ Culture/ History/
  Society.Game/          Godot project
    Rendering/ Camera/ Interface/ Scenes/ Assets/
  Society.Headless/      batch runner and diagnostics
data/
  resources/ buildings/ occupations/ production/ technologies/
tests/                   xUnit tests and scenario fixtures
docs/                    specifications and progress
```

Create directories as their first features land. Both hosts reference the simulation. The simulation knows nothing about Godot, screen coordinates or the host's wall clock. Load versioned definitions from JSON with stable keys and validate references before starting.

## Shared contracts

Agree on concrete types per task. These boundaries keep work divisible.

| Boundary | Information exchanged | Owner |
| --- | --- | --- |
| World creation | Seed, generation settings, definition version → world state | Simulation |
| Time | Requested tick count and ordered commands → committed tick and events | Simulation |
| Query | Tick, stable entity IDs, coordinates, values and units → read-only view | Simulation publishes, clients consume |
| Movement | Origin, destination, mode, load → route, cost, capacity, arrival | Transport |
| Transfers | Source, destination, quantity, resource, cause, tick → receipt or reason for rejection | Single ledger operation |
| History | Event ID, time, location, actors, causes and measured changes | Domain emits, history stores |
| Storage | Versioned state and metadata → validated resume or clear error | Persistence adapter |

Use cell coordinates for terrain. Keep building footprints and road geometry precise enough for freeform placement. Define world distance, tick duration, mass, food portions and the smallest currency unit before exchanging numeric fields. Keep money in integer minor units. Define rounding and remainder ownership for divisible transactions.

## Advancing time

Use an integer simulation tick, initially one hour. Decide calendar lengths and day boundaries once in P1.2. Speed controls request more ticks. The renderer interpolates completed snapshots.

| Cadence | Responsibilities |
| --- | --- |
| Frame | Draw, interpolate, accept input |
| Hour | Travel and local activity |
| Day | Deliveries, production, consumption and health |
| Week | Prices, job matching and dispatch decisions |
| Month | Construction planning, migration and public budgets |
| Season | Weather, planting and harvest |
| Year | Demographic summaries and major political reviews |

At a boundary, publish due arrivals first. Apply seasonal changes and due production before consumption. Then settle weekly, monthly and annual decisions in that order when due. Reserve inputs when accepting an order. Work begins on the next eligible tick. Record results before exposing the snapshot. Keep scheduler order explicit and test coincident boundaries.

## Determinism and storage

- Use stable IDs, deterministic tie breaks and named seeded streams for independent domains. Store stream positions and next IDs. Avoid relying on dictionary iteration, thread timing or runtime-specific hash ordering.
- Store the seed, rules version, current tick, entities, pending commands, reservations, work in progress, travelling loads, history cursor and random state in versioned compressed snapshots as those features arrive.
- Save at committed boundaries. Validate before replacing a live world. Either migrate old versions explicitly or explain incompatibility. Derived caches can be rebuilt if replay agrees.
- Start history with append-only records. SQLite is a candidate for searchable long histories. Tie a history branch to its save and cursor so loading an earlier save cannot leak later events.

## Scale

First measure ticks per second, memory, save time, route queries and view cost separately. Use spatial indices, cached routes with invalidation, hierarchical A*, batched work, compact arrays and event queues where profiling justifies them. Godot shaders and MultiMesh can batch terrain details and repeated objects.

For larger populations, aggregate purchases by household and batch similar work while retaining identities where needed. Compare totals and outcomes against small individual runs. Parallelise independent reads and merge outcomes in stable order. Zoom can change rendering detail only. Millions of inhabitants remain a research goal.
