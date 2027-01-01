# Development roadmap

[Project index](../README.md) · [Release targets](v0.1.md) · [Coordination](workflow.md)

Each phase links to its own checklist. Task IDs remain stable across branches and conversations. Start with the first open task whose dependencies have landed. The checkboxes inside phase briefs are the progress record. Verify prerequisites against the implementation before choosing a task.

| Phase | Demonstration | Depends on |
| --- | --- | --- |
| [1. Living world](phases/01-world.md) | Explore and reload a seeded landscape | Project setup |
| [2. First settlements](phases/02-settlements.md) | Watch families feed themselves, build and make paths | 1 |
| [3. Local economy](phases/03-economy.md) | Follow wages, goods, prices and firm closures | 2 |
| [4. Connected settlements](phases/04-trade.md) | Observe specialisation, migration and physical trade | 3 |
| [5. Civilisations](phases/05-civilisations.md) | Inspect competing governments and their reach | 4 |
| [6. Warfare](phases/06-warfare.md) | Trace military power to workers, supplies and budgets | 5 |
| [7. Living history](phases/07-history.md) | Follow generations, institutions and technological change | 6 for the full demonstration |

Phases 1–4 lead to the first playable release. Put basic history, save continuity and inspection into each phase as systems appear. Phase 7 deepens them. Use the [testing plan](testing.md) at every milestone.

P1.2 is split into [simulation rules](simulation-contract.md) and [view contracts](view-contract.md). Use P1.2a then P1.2b in new handoffs. P1.3 and P1.5 can then proceed side by side. Phase 2 runs **P2.1 → P2.4 → P2.2 → P2.3 → P2.5 → P2.6**. Verify the camp and walkers on screen before budgeting travel time for food, fuel and construction. Keep the original task IDs in handoffs.

## Beyond the roadmap

- Expand production and transport into mechanisation, railways, global shipping, industrial revolutions and international finance.
- Explore elections, espionage, organised crime, overseas colonisation and its effects on existing populations.
- Model discoveries, disasters, exhaustion of resources, environmental collapse and archaeological traces.
- Explore optional player interventions, world editing and mod support after save and data formats stabilise.

Choose additions by the new decisions they create and how the player can observe their effects. Keep these ideas outside active task scope until a brief defines their dependencies and acceptance cases.
