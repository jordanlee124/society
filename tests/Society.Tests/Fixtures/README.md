# Canonical fixtures

`tiny-world-v1.json` was written by hand from the [canonical state rules](../../../docs/simulation-contract.md) before the encoder ran, then hashed with `sha256sum`. It has no trailing newline. Change it only with a schema or rules version bump, a stated cause and a review.

P1.4 raised the rules version to 2, because seeds now generate water, soil, biomes and deposits, and the schema version to 2, because terrain gained `deposits`. River flow then raised both to 3. The fixture was edited by hand and hashed again. `v1` in its name is the canonical encoding, which is unchanged.

| Subsystem | Field | Type and order |
| --- | --- | --- |
| core | `clock`, `seed`, `heightCells`, `widthCells`, `rulesVersion`, `schemaVersion` | Integers |
| core | `commandCursor` | Highest applied command sequence, or 0 |
| core | `contentDigest` | Digest of the loaded definitions. Until definitions exist, the digest of `{}` |
| core | `nextIds` | Entity type to next ID. A type that has issued none is omitted |
| core | `pendingCommands`, `scheduledWork` | Ordered by due tick, then sequence. An absent reference is `null` |
| core | `settings` | Generation settings. `coastline` is a boolean. Empty for a hand-built map |
| history | `events` | Ordered by ID |
| terrain | `cells` | Row order. `[elevationCm, temperatureDeciC, annualRainMm, fertilityPpm, biomeKey]` |
| terrain | `deposits` | Row, then column. `[column, row, resourceKey, remainingGrams]` |
| terrain | `revision` | Integer |
| terrain | `rivers` | Emission order. `[x1Cm, y1Cm, x2Cm, y2Cm, meanFlowLps, dryFlowLps]` |
