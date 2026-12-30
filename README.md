# Society

Watch a riverside hamlet grow into a trading capital, then follow a loaf of bread through its fields, mills, markets and kitchens. Society is a planned, observer-led civilisation simulator. Its central question is **why did this place grow, change or disappear?**

**Project stage** · Design and implementation plan. The game and build tools have yet to be implemented.

## Start here

1. Read the [vision](docs/vision.md) and the [first playable release](docs/v0.1.md).
2. Pick a task from the [roadmap](docs/roadmap.md). Begin with [P1.1 — project skeleton](docs/phases/01-world.md).
3. Check the [architecture](docs/architecture.md), [verification plan](docs/testing.md) and [collaboration guide](docs/workflow.md).

The proposed [simulation rules](docs/simulation-contract.md) and [view contract](docs/view-contract.md) define the choices to review before parallel implementation.

## Simulation design

| Area | Specifications |
| --- | --- |
| Land and resources | [World generation](docs/systems/world.md) · [Environmental change](docs/systems/environment.md) |
| Daily life | [People and migration](docs/systems/population.md) · [Jobs and wages](docs/systems/employment.md) |
| Production and exchange | [Economy and ownership](docs/systems/economy.md) · [Goods and production chains](docs/systems/production.md) · [Trade and logistics](docs/systems/trade.md) |
| Organic growth | [Towns and buildings](docs/systems/settlements.md) · [Paths and roads](docs/systems/roads.md) |
| Power | [Government](docs/systems/government.md) · [Expansion](docs/systems/territory.md) · [Diplomacy](docs/systems/diplomacy.md) · [War](docs/systems/warfare.md) |
| Long-term change | [Technology](docs/systems/technology.md) · [Culture and society](docs/systems/culture.md) |
| Observation | [Player experience](docs/systems/observer.md) · [Visual direction](docs/systems/visuals.md) · [History](docs/systems/history.md) |

## Working with coding agents

[AGENTS.md](AGENTS.md) contains shared engineering instructions. [CLAUDE.md](CLAUDE.md) imports them for Claude Code. The [workflow](docs/workflow.md) includes project subagents, example prompts and a handoff format for separate sessions.

Give each worker one task ID at a time. Try this first prompt in either tool.

> Implement P1.1 from docs/phases/01-world.md. Read the shared instructions and check the available .NET and Godot versions first. Build and test the smallest working project skeleton, document the commands you verified, and leave P1.2a and P1.2b for later changes.
