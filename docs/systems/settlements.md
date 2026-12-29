# Organic towns and building placement

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/02-settlements.md)

The street plan should retain a record of earlier decisions. Farms spread over good soil, paths converge on useful crossings, and a market attracts new houses and workshops.

## Founding a settlement

Generate candidates within reach of the founding group. Reject open water, unsafe slopes, occupied land and sites without a viable water supply. Score remaining candidates with normalised features and a visible breakdown of weights.

```text
benefits = water reliability + food potential + nearby resources
         + trade access + defensibility + buildable space
costs    = flood exposure + journey cost + nearby threats
site score = weighted benefits − weighted costs
```

Group priorities may differ. Break equal scores deterministically. If there is no legal site, record the failure and let the group reconsider its route or remain where it is.

## Growing from need

1. A household needs shelter, a business expects a return, or a public body funds a service. Create a proposal with beneficiaries, budget and expected use.
2. Generate footprints near paths, resource sites and useful destinations. Vary orientation to follow the land and street frontage. Check slopes, existing plots, access and flood risk.
3. Evaluate operating value after construction, travel, clearing and land costs. Reserve one footprint and its materials. Prevent overlapping proposals.
4. Deliver resources, allocate builder hours and track progress. Enable capacity only on completion. Explain stalled jobs.
5. Compare expansion, renovation, relocation and abandonment as traffic, safety, rents and services change.

| Use | Site preference |
| --- | --- |
| Fields and barns | Fertile flat land near labour and storage |
| Mill, mine or port | Reliable flow, reachable ore or sheltered navigable water respectively |
| Market, warehouse or inn | Passing traffic, a crossing or transfer point |
| Houses | Affordable access to work, food, water and services |
| Smithy or tannery | Inputs and buyers, with cheap downstream land for polluting work |
| Estate or castle | Desirable protected land or a defensible height |

A typical village may acquire storage, a [path network](roads.md), a mill, a smithy, a bridge and eventually several districts. Crowding and land values can favour denser redevelopment. Preserve the option of stagnation or decline. Population thresholds alone cannot place buildings.

## Checks

Compare a river bend with a steep bank, floodplain and nearby raised ground. Inspect the winning site and rejected alternatives. Submit two proposals for the same plot. Delay timber and verify the house provides no beds until completion. Remove demand and verify an empty plot can stay empty.
