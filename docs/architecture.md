# Technical architecture

[Project index](../README.md) · [Task sequence](roadmap.md) · [Verification](testing.md)

The proposed stack is **Godot 4 .NET with C#**. Choose and record compatible Godot and .NET SDK versions during P1.1. The following paths and interfaces describe the planned implementation.

## Repository layout

```text
src/
  Society.Simulation/    standalone C# library
    Core/                IDs, clock, keyed draws, scheduling, views and saves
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

## Shared decisions before parallel work

- [P1.2a · Simulation rules and replay](simulation-contract.md) defines scale, units, IDs, the calendar, resolution order, keyed draws and canonical comparisons.
- [P1.2b · Read-only world view](view-contract.md) defines the host loop, threading, fixture, map controls and motion data. The coordinator owns both contracts and the headless runner.
- [Parallel work exercise](workflow.md) describes how to check that separate workers can safely integrate against the shared contracts.

## Storage and routes

Commit at tick boundaries. Store a versioned, compressed WorldSave with the complete authoritative state defined in P1.2a. Validate integrity, versions and content before replacing a live world. Write to a temporary file in the same directory, flush, then atomically replace the prior save. Retain a recoverable prior generation. Migrate explicitly or return a clear incompatibility error.

Store chosen itineraries, progress, reservations and scheduled reroutes. Route lookup caches are disposable. Key them by endpoints, mode, load, network and cost revisions and all other route inputs. Apply the same stable path tie break on cache hit or miss. Invalidate after cost or topology changes. Compare warm, cold and disabled caches across a reload and a bridge closure.

Start history with append-only records. SQLite is a candidate for searchable histories. Tie each save to its history prefix and cursor so loading an earlier save cannot leak later events.

## Scale

First measure ticks per second, memory, save time, route queries and view cost separately. Use spatial indices, cached routes with invalidation, hierarchical A*, batched work, compact arrays and event queues where profiling justifies them. Godot shaders and MultiMesh can batch terrain details and repeated objects.

For larger populations, aggregate purchases by household and batch similar work while retaining identities where needed. Compare totals and outcomes against small individual runs. Parallelise independent reads and merge outcomes in stable order. Zoom can change rendering detail only. Millions of inhabitants remain a research goal.
