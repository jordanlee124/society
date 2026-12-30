# Society contributor instructions

These conventions apply to the whole repository. The player observes a world driven by resources, labour and geography. Keep causes inspectable.

## Before editing

1. Read [the roadmap](docs/roadmap.md) and the **one phase brief** for your task. Check prerequisites against current code and tests. The roadmap records intent and may trail a branch in progress.
2. Read [architecture](docs/architecture.md), [testing](docs/testing.md) and just the system specs linked to the work. [v0.1](docs/v0.1.md) defines the first release boundary.
3. Check the worktree and existing changes. Respect file ownership agreed with the coordinator. Report a conflicting edit or missing contract before changing a shared interface.
4. At the planning baseline there are no build commands. P1.1 establishes them. Thereafter use the verified commands in the root README and existing project configuration.

## Implementation

- Keep simulation logic in a standalone C# library. Godot and the headless runner consume the same simulation. Presentation cannot advance the world independently.
- Follow [simulation rules](docs/simulation-contract.md) for world state and [view contracts](docs/view-contract.md) for host integration. From P1.6 onward, include persistence and fresh-process replay in every task introducing authoritative state.
- Use simulation time, stable IDs, deterministic ordering and seeded randomness. Persist all state required to resume exactly. Keep the camera and frame rate out of decisions.
- Use explicit units. Record where cash, goods and people come from and go. Separate cargo reservations from available stock. Explain major events using actual state changes.
- Keep changes within the requested task. Avoid speculative dependencies, unrelated rewrites and edits to other agents' files.
- Cover the acceptance cases and at least one failure or boundary case. For a simulation change, include a reproducible seed or small fixture. For a visual change, exercise the actual view.

## Handoff

Follow [the coordination guide](docs/workflow.md) when multiple contributors are involved. Report the task ID, files, tests and outcomes, assumptions, remaining risks and next dependency. Distinguish unrun checks from passing ones. Only the integrator updates shared progress after checking the combined change.
