# P1.2a · Simulation rules and replay

[Phase 1](phases/01-world.md) · [View contract](view-contract.md) · [Verification](testing.md)

These are proposed version 1 defaults for review. They specify observable results so the runner, generator and tests can be written independently. Changes affecting replay require a rules version change and a documented reason.

## Scale, IDs and units

| Value | Representation |
| --- | --- |
| Terrain | 100 m square cells. The 512 × 512 regional map spans 51.2 km per side. Each dimension must be 1–4,096 cells. The cap bounds indexing and allocation size. The performance target remains 512 × 512. |
| Position | Signed 64-bit centimetres. North-west origin, east +X, south +Y. A cell covers 10,000 cm per axis, lower edge included, upper edge excluded. |
| Index | Reject out-of-bounds positions before division. Cell index is `row × width + column`, zero-based. Store terrain in row order. |
| Plots and paths | Footprints, road polylines, positions and travel distances use centimetres. Check every overlapped cell. A 6 m house spans 600 cm within a cell or across its boundary. |
| Time | Unsigned 64-bit hours since epoch. Charge work and travel in whole simulated seconds within the hour, at most 3,600 seconds per person combined. |
| Goods and money | Signed 64-bit grams for bulk goods, whole units for countable items, thousandths of a ration for nutrition, integer minor units for money. One coin is 100 minor units. Each resource declares its unit. |
| Rates | Integer parts per million. Use checked arithmetic with wide intermediates, divide towards zero and carry signed remainders on the originating account or process for recurring accruals. Quoted prices round once as defined by the market. Save the remainders. Reject overflow before committing. |
| Identity | Unsigned 64-bit IDs starting at 1 per entity type, never reused. Zero means absent. References carry their type. Issue IDs in ordered commit steps and save the next counters. |

Use integer operations for authoritative generation and decisions, including noise, scores and path costs. Floating point is fine for rendering. At this resolution a narrow stream or road needs separate geometry. Do not mark an entire 100 m cell impassable just because a stream crosses it. Check whether a journey actually crosses the water.

## Time and resolution order

Tick 0 is 00:00 on 1 January, year 1, after initialisation. Use ordinary month lengths with February fixed at 28 days. Every year is 8,760 ticks. Weeks run continuously every 168 ticks. Seasons start on 1 January, April, July and October. At tick 0 no periodic handler runs. The [P2.1 scenario](founding.md) can commit its single initialisation event here before publishing the first view. Advancing from T to T+1 closes the elapsed hour. Use T+1 to decide which boundaries are due.

| Order | When | Operation |
| --- | --- | --- |
| 1 | Hourly | Apply commands for the boundary in recorded sequence. Sequence numbers are positive and never reused. Gaps are allowed. Queue only between ticks, above the highest sequence processed so far. Already queued commands keep their due ticks, even with a lower sequence. Reject duplicates and stale targets, checking each command as its turn comes. New work and journeys can first spend time in the next interval. |
| 2 | Hourly | Settle elapsed movement and hours worked, including field work. Process arrivals and unload cargo with storage space. Leave blocked loads in transit. Delivered inputs can be used at this boundary. From P2.2 dispatch household work at 07:00 after settlement. |
| 3 | Season start | From P2.2 lock July yield from spring conditions or close uncut crops in October. Set new weather. [Subsistence](subsistence.md#calendar-and-weather) defines the windows, initial weather and midnight order. |
| 4 | Midnight | Finish due production and construction with earned hours and reserved inputs. Pay accrued wages, recording arrears. On month boundaries settle rent and tax due after wages. |
| 5 | Midnight | Clear local purchases using standing quotes, release expired holds, then consume meals and fuel for the elapsed day. Apply spoilage, path decay and any seasonal regrowth. From P2.5 update health, resolve deaths and estates, then births for surviving eligible households. Release vacancies. |
| 6 | Week boundary | Reprice orders, match workers and decide dispatches. Merchants can reserve purchases for the next clearing. Departure requires actual loading. |
| 7 | Month boundary | Plan works, migration and budgets using settled balances. |
| 8 | Year boundary | Summarise the closed year and run political reviews. |
| 9 | Hourly | Commit events and pending work, advance clock, publish one read-only view. Allow saves here. |

Run only implemented systems. P1.2a tests the order with recording handlers. At tick 24 a delivery can enter that day's purchase and meal, including bread bought with just-paid wages. Tick 8,760 is a season, month and year boundary outside the weekly cadence. Tick 61,320 is also a week boundary.

Within a step use a stable business key, then ID for traversal. For a contested allocation use the stated priorities first, then a deterministic lottery for exact ties. Rank ascending by a draw keyed to the candidate, tick, decision domain and contest ID, with ID only for a draw collision. Reordering candidates must preserve the result. Test a sequence of ties across many weeks.

## Keyed random decisions

Use the standard .NET SHA-256 implementation as a simple reproducible starting point. Measure it before scaling. Define a draw as the first eight digest bytes interpreted as an unsigned little-endian integer. Hash ASCII `SOC-RNG-1`, one zero byte, then these unsigned little-endian fields with no padding.

| Field | Width | Meaning |
| --- | --- | --- |
| seed | 64 | World seed |
| tick | 64 | Decision hour, 0 for generation |
| subject | 64 | Stable entity ID or cell index |
| domain | 32 | Registry below |
| slot | 64 | Stable decision slot within that domain |
| retry | 32 | Starts at zero for this draw |

Reserve domain 0 for tests, 1 for terrain, 2 for weather, 3 for births, 4 for mortality, 5 for food ties, 6 for job ties and 7 for founding site ties (P2.1). Register additional domains explicitly. For contests use the full contest ID as the slot and a distinct domain per contest type. Ordinary slots name decisions, independent of call order. For a uniform integer below positive N, accept values below `floor(2^64 / N) × N` using wide arithmetic, take the remainder modulo N and increment retry only on rejection.

| Inputs in field order | Expected unsigned draw |
| --- | --- |
| 0, 0, 0, 0, 0, 0 | 11358414380243991775 |
| 42, 24, 7, 1, 0, 0 | 290808515911676903 |
| 42, 24, 7, 1, 1, 0 | 9792008657684742535 |

There is no mutable stream cursor. Persist the seed, rules version and pending decision identities. An extra unrelated draw must leave all existing draws unchanged.

## Canonical state v1

Target byte-identical replay on Windows x64 and Linux x64 with the same pinned SDK/runtime version, definitions, rules, seed and input sequence. Other platforms remain unverified until tested. Compare the console and Godot on their shared simulation data only.

Use one logical representation for diagnostics and save verification. The save container may compress it. Encode a restricted JSON subset as UTF-8 without BOM, whitespace outside strings or trailing newline. Keys are unique ASCII identifiers in ordinal order. Strings use literal Unicode scalar values, escaping only double quote, backslash and U+0000 through U+001F. Use backslash escapes for quote and backslash and lowercase four-digit `\u` escapes for controls. Reject invalid Unicode. Numbers are decimal integers with no leading zeros or negative zero. Use lowercase JSON booleans and null. Treat IDs as exact integers throughout.

- The root has `core`, `history` and `terrain` at P1.2a. P2.1 inserts [settlements](founding.md#records-shared-by-the-simulation-reader-and-tests) between history and terrain. P2.4 adds [transport](walking.md#saved-walking-data) after terrain. P2.2 adds [environment](subsistence.md#saved-records) after core. Record named subsystems when introduced. Each task lists its fields, types and ordering in its test fixture.
- Core includes clock, highest processed command sequence (including rejections), seed, dimensions, rules and schema versions, content digest, settings, next IDs, ordered pending commands and scheduled work. History includes committed event data or its immutable prefix digest and cursor. Terrain includes baseline data and current changes.
- Sort entity collections by typed numeric ID, terrain by row then column and queues by due tick then recorded sequence. Preserve meaningful array order such as route steps. Include reservations, partial progress and committed itineraries. Omit lookup caches, camera, frame timings, host paths, wall time and compression details.
- Compute lowercase hex SHA-256 of each subsystem's canonical bytes and separately of the whole canonical root. Report tick and all digests. On disagreement retain both inputs, the first differing tick and a field diff by subsystem. Hash at requested checkpoints, never per rendered frame.
- P1.2a commits a hand-authored tiny world, exact canonical bytes and digests. Verify insertion-order independence, a changed counter and a changed terrain field. A changed reference needs a version bump, a stated cause and review.

An empty subsystem object encodes as `{}` and hashes to `44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a`. This is a format check only. A real fixture must exercise world content.
