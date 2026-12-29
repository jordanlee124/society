# Visual direction

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/01-world.md)

Aim for a detailed, stylised top-down 2D atlas with continuous zoom. A coastline should read clearly from afar. Closer in, the player should recognise how fields, paths, front doors and workplaces connect.

## Layers

1. Draw relief, shorelines, rivers, forest density and seasonal ground cover from geography. Keep narrow channels and mountain passes legible.
2. Show field boundaries, cleared woodland, roads, bridges, plots, building stages and ruins. Orient structures to terrain and street frontage.
3. Show active industry through smoke or moving machinery driven by actual work orders. Move people, carts, boats and armies along their recorded routes.
4. Fade between regional symbols, district silhouettes and building detail. Keep names legible and avoid label collisions.
5. Make optional borders and heat maps translucent. Pair colour with patterns, icons or labels. Keep the active legend and selection obvious.

Build terrain and inspection first. Add changing settlement silhouettes in phase 2 and transport detail in phase 4. Introduce local architectural variation as culture develops. Use original or appropriately licensed assets and record their provenance.

## Checks

Inspect at world, region, street and person scale as those levels become available. Keep selection stable across transitions. Check roads against slopes, coastlines against terrain queries and construction against progress. Pause processing at a workshop and check its activity indicators. Compare state at a fixed tick under two camera routes. Profile large scenes before choosing batching strategies.
