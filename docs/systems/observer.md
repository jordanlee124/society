# Player experience and inspection

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/01-world.md)

The shortest useful interaction is to pause on something unexpected, select it and trace a cause. Keep the map visible while the player moves between related people, places and events.

## Camera and time

| Scale | Primary view |
| --- | --- |
| World | Continents, states, borders and broad population patterns |
| Region | Towns, resource sites, armies and trade routes |
| Local | Roads, farmland, crossings and districts |
| Town | Buildings, workers, businesses and carts |
| Individual | People, households, work and recent activity |

Start with pause, normal speed, stepping and free pan and zoom. Extend to 2×, 5×, 10× and 50×, day/month/year advance, pause on selected events, timeline and save/load. Show achieved speed when simulation capacity falls below the request.

## Inspectors

- **Cell** — elevation, water, climate, soil, remaining resources, movement cost and building suitability.
- **Town** — residents and trend, households, jobs, vacancies, wages, food days, sector shares, exports, imports and urgent problems. Add treasury and support once government exists.
- **Person and household** — home, relatives, workplace, skills, meals, income, spending, needs and moves.
- **Building or firm** — occupancy, work orders, stock, payroll, financial results and reasons for delays.
- **Caravan or army** — route, cargo, owner, arrival, provisioning and current orders.
- **Polity** — territory, finances, leadership, treaties, disputes and campaigns.

Show units, time windows and missing data. Define food days using edible available stock and measured daily need. Handle an empty population without dividing by zero. Link alerts directly to the affected entity and [event record](history.md).

## Overlays and checks

Add fertility, resources, traffic, land value, population density and growth, migration, wealth, employment, trade, food security, political control, military strength, culture, religion and disease as underlying data becomes available. Each overlay needs a legend and a way to inspect exact values.

Pause, select a household, follow its employer and trace an input shortage to a delayed shipment. Verify figures against a single committed tick. Changing layers or zoom must leave simulation state unchanged.
