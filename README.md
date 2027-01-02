# Society

Watch a riverside hamlet grow into a trading capital, then follow a loaf of bread through its fields, mills, markets and kitchens. Society is a planned, observer-led civilisation simulator. Its central question is **why did this place grow, change or disappear?**

**Project stage** · Phase 1, the founding of the first camp (P2.1) and its daily walks and paths (P2.4) are complete. Food, fuel, farming and seasons (P2.2) are built and awaiting review. The phase briefs for [Phase 1](docs/phases/01-world.md) and [Phase 2](docs/phases/02-settlements.md) record what works and how it was checked. Running the game window on Windows is still to be tested.

## Start here

1. Read the [vision](docs/vision.md) and the [first playable release](docs/v0.1.md).
2. Pick a task from the [roadmap](docs/roadmap.md). After [P2.2 — food, fuel and seasons](docs/subsistence.md) comes [P2.3 — plots and construction](docs/phases/02-settlements.md), once its [decisions](docs/phase-2-balance.md#later-additions-to-the-same-catalogue) are made.
3. Check the [architecture](docs/architecture.md), [verification plan](docs/testing.md) and [collaboration guide](docs/workflow.md).

The proposed [simulation rules](docs/simulation-contract.md) and [view contract](docs/view-contract.md) define the choices to review before parallel implementation.

## Build and run

| Tool | Version | Notes |
| --- | --- | --- |
| .NET SDK | 10.0.116 or a later 10.0.1xx patch | Pinned in `global.json`. Godot 4.8 projects target .NET 10. |
| Godot | 4.8 stable, **.NET edition** | The standard edition cannot run C#. `godot` below means this binary. |

On Ubuntu 24.04 install the SDK with `apt-get install dotnet-sdk-10.0`. Run every command from the repository root.

```sh
dotnet build Society.sln
dotnet test --solution Society.sln --no-build
dotnet run --project src/Society.Headless --no-build -- --seed 42 --width 512 --height 512 --ticks 168 --every 24
dotnet run --project src/Society.Headless --no-build -- --seed 42 --ticks 23 --save artifacts/region.society  # the folder must exist
dotnet run --project src/Society.Headless --no-build -- --load artifacts/region.society --ticks 168
dotnet run --project src/Society.Headless --no-build -- --scenario founders --seed 16 --founding
dotnet run --project src/Society.Headless --no-build -- --scenario founders --seed 7 --ticks 8 --person 1  # follow a walker
dotnet run --project src/Society.Headless --no-build -- --scenario founders --seed 7 --ticks 4425 --household 1 --save artifacts/harvest.society  # stores and field in July
godot --headless --path src/Society.Game --import        # once per fresh checkout
godot --headless --path src/Society.Game --quit-after 3  # load the main scene and exit
godot --path src/Society.Game                            # open the game window
godot --path src/Society.Game res://Checks/MapCheck.tscn -- --out "$PWD/artifacts/map"  # drive the map and save captures
godot --path src/Society.Game res://Checks/RiverCheck.tscn -- --seed 42 --out "$PWD/artifacts/rivers"  # check river widths and styles
godot --path src/Society.Game res://Checks/SaveCheck.tscn -- --load "$PWD/artifacts/region.society" --out "$PWD/artifacts/save"  # load, inspect and save in the window
godot --path src/Society.Game -- --scenario founders --seed 16  # start on another region
godot --path src/Society.Game res://Checks/FoundingCheck.tscn -- --out "$PWD/artifacts/founding"  # check the settlement panel
godot --path src/Society.Game res://Checks/WalkCheck.tscn -- --seed 7 --out "$PWD/artifacts/walk"  # follow the walkers until a path forms
godot --path src/Society.Game res://Checks/SubsistenceCheck.tscn -- --load "$PWD/artifacts/harvest.society" --need ripe --out "$PWD/artifacts/subsistence"  # check stores, work and fields
```

The runner prints a root digest and one per subsystem at each checkpoint. Add `--dump DIR` to keep the canonical state, then `--compare LEFT RIGHT` to list the fields that differ between two dumps. The first line summarises the generated terrain. Use `--coast off` for an inland region without sea. A cell query prints its terrain, then site data such as slope, river flow in the average year and in the dry season, walking time, distance to reliable and seasonal water, crossing, navigability, settlement score and any deposit. Query a cell of the shared fixture with `--fixture tiny --cell 1,0` or `--fixture tiny --at-cm 9999,0`.

`--save FILE` writes the final tick and `--load FILE` continues from one, up to an absolute `--ticks` target. A refused save prints a stable code, what to do about it and any usable backup, then exits with 2. The [save contract](docs/save-contract.md) lists the codes.

`--scenario founders` starts with a group that surveys the map and camps at the best viable site, or records why there is none. It takes the same land options in the runner and the game. `--founding` prints the choice, its evidence and the current totals, and also works after `--load`. Saves from before P2.2 are refused with `unsupported-schema`.

Every morning each household sends its adults to fish, gather food and firewood, or work its field. Households eat and burn fuel at midnight, sow in spring and cut in summer. Repeated walks wear in paths. `--person ID` prints where someone is, their work, cargo and route. `--household ID` prints stores, needs, field, open shortages and lifetime totals, and `--cell C,R` adds the season, wild stocks and any field. See [subsistence](docs/subsistence.md) and [walking](docs/walking.md).

A new game starts with founders on the runner's default region. `--scenario terrain` opens bare land, which is still the runner's default. Zoom in to see the camp and its walkers, and click one to inspect it. **Watch next trip** pauses at the next walk and offers a slow replay. Save (F5) and Load (F9) use one slot, `saves/world.society` in Godot's user data folder, with the save before it kept as `world.society.bak`. A save that needs another build or program is set aside as `world.society.other-build-1` before it would be replaced. In the game, drag or use the arrow keys to pan, scroll to zoom and click a cell to inspect it. Space pauses and a full stop steps one hour. The checks need a window. On a machine without a display, run them under `xvfb-run -a -s "-screen 0 1920x1200x24"`.

Build before launching Godot, because it loads the compiled C# assembly. These commands are verified on Linux x64. Godot is untested on Windows.

[GitHub Actions](.github/workflows/checks.yml) builds and runs the tests on Linux x64 and Windows x64. Each system then replays the same worlds and continues the saves made on the other, and every result must match byte for byte. Run that comparison locally with `tests/cross-platform.sh`.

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
