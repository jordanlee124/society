# Canonical fixtures

`tiny-world-v1.json` was written by hand from the [canonical state rules](../../../docs/simulation-contract.md) before the encoder ran, then hashed with `sha256sum`. It has no trailing newline. Change it only with a schema or rules version bump, a stated cause and a review.

P1.4 raised the rules version to 2, because seeds now generate water, soil, biomes and deposits, and the schema version to 2, because terrain gained `deposits`. River flow then raised both to 3. P2.1 raised both to 4, because history events gained six fields, `settlements` joined the root and `contentDigest` now covers `data/phase2.json`. P2.4 raised both to 5, because people walk each day, `transport` joined the root after `terrain` and the catalogue gained `walking`. P2.2 raised both to 6, because households eat, heat and farm, `environment` joined the root after `core` and the catalogue grew to version 3. Its rain is the documented draw for seed 42 at tick 0. Each time the fixture was edited without the encoder and hashed again. `v1` in its name is the canonical encoding, which is unchanged.

| Subsystem | Field | Type and order |
| --- | --- | --- |
| core | `clock`, `seed`, `heightCells`, `widthCells`, `rulesVersion`, `schemaVersion` | Integers |
| core | `commandCursor` | Highest applied command sequence, or 0 |
| core | `contentDigest` | Digest of the canonical form of `data/phase2.json` |
| core | `nextIds` | Entity type to next ID. A type that has issued none is omitted |
| core | `pendingCommands`, `scheduledWork` | Ordered by due tick, then sequence. An absent reference is `null` |
| core | `settings` | Generation settings. `coastline` is a boolean. Empty for a hand-built map |
| environment | `days`, `months`, `older` | What the land regrew or lost to fields, by day, then month, then in one sum |
| environment | `fields`, `sites`, `weather` | Fields and sites by cell. Fields are in [the subsistence rules](../../../docs/subsistence.md#world-and-households) |
| history | `events` | Ordered by ID. `actors` by type, then ID. `causes` rising. `cell` is `[column, row]` or `null`. `facts` is empty except for a founding, a harvest and a shortage |
| settlements | `households`, `people`, `settlements` | Each ordered by ID, and present even when empty. Fields are in [the founding rules](../../../docs/founding.md#records-shared-by-the-simulation-reader-and-tests) |
| terrain | `cells` | Row order. `[elevationCm, temperatureDeciC, annualRainMm, fertilityPpm, biomeKey]` |
| terrain | `deposits` | Row, then column. `[column, row, resourceKey, remainingGrams]` |
| terrain | `revision` | Integer |
| terrain | `rivers` | Emission order. `[x1Cm, y1Cm, x2Cm, y2Cm, meanFlowLps, dryFlowLps]` |
| transport | `dispatchTick`, `outcome`, `walkers`, `wear` | Empty here. Walkers by person ID, wear by low cell, then high cell. Fields are in [the walking rules](../../../docs/walking.md#saved-walking-data) |
