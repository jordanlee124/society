# P1.6 · Saving, loading and replay

[Phase 1](phases/01-world.md) · [Simulation rules](simulation-contract.md) · [World view](view-contract.md) · [Test matrix](testing.md)

This is the implementation contract for P1.6. Success means the player can reopen a generated world at its saved hour and see the same river, then advance with the same results as an uninterrupted run. The controls and commands below are targets for P1.6.

## Shared ownership and map connection

- The coordinator owns the shared API, project references, headless arguments, main scene and host replacement. Both hosts use the same engine-independent C# codec and file operations.
- The simulation worker owns encoding, validation and state restoration. The client worker owns save/load controls and status messages. The tests worker owns independent fixtures and process tests. Agree on paths and error codes before splitting work.
- On a normal new game, replace the tiny demo in `Main` with `WorldState.Generate` using the runner's defaults (seed 0, 512 × 512, coast on). Keep the tiny fixture available for checks. The coordinator creates the simulation and host, then calls `MapView.Attach`.
- Provide Save and Load for one local slot under `user://saves/`. Resolve that path in Godot. Show the saved tick or an actionable error. Leave the camera and running state unchanged when saving or when loading fails.

## P2.1 extension

Use the [founding records and validation rules](founding.md#saves-and-replay) when implementing P2.1. Save the founding result even at tick 0. Keep the container and refusal order below. Include the new subsystem in the runner, comparison tools, headless tests and game saves.

## What survives

Capture only a completed boundary, including tick 0. Reject mid-step and faulted worlds. Use the exact uncompressed bytes from [canonical state](simulation-contract.md) as the payload. The saved checksum must equal the root digest for that tick. Compressed file bytes can differ across platforms.

| Part | Restore exactly |
| --- | --- |
| Core | Clock, seed, dimensions, settings (including absent settings on hand-built maps), versions, content digest, next IDs by type and command cursor |
| Queues | Pending commands and scheduled work with original due ticks, sequences, kinds and references |
| History | Ordered events, subjects, IDs and ticks through the saved boundary |
| Terrain | Row-ordered cells, revision, ordered river segments and all authoritative P1.4 state, including deposits and remaining quantities |

Before implementing the reader, inventory P1.4 fields against the canonical encoder. Include every value that changes future decisions. Rebuild only deterministic derivatives of saved data, with equivalence tests. Never regenerate terrain from the seed on load. Exclude input devices, frame timing, cameras, textures and disposable caches.

Restore collections directly under validation. Replaying public enqueue or ID allocation calls can reject valid state or renumber it. For example, queue sequence 1 for tick 25 and sequence 2 for tick 20. At tick 23 the cursor is 2 and sequence 1 is still pending. It must run exactly once at 25, leaving the cursor at 2. A fresh attempt to enqueue either number must fail.

## File format and compatibility

Use a `.society` file with this 60-byte header followed by one Brotli stream. Header integers are unsigned little-endian. Offsets are zero-based.

| Offset | Bytes | Field |
| --- | --- | --- |
| 0 | 8 | ASCII `SOCSAVE` followed by one zero byte |
| 8 | 4 | Container version 1 |
| 12 | 8 | Compressed byte count |
| 20 | 8 | Uncompressed byte count |
| 28 | 32 | Raw SHA-256 digest of the uncompressed canonical bytes |

Use exact compatibility in P1.6. Compare with the running build's constants and loaded definitions so P1.4 can evolve the schema before the first save ships. Check in the order below. Return the first failure, with expected and actual values for mismatches.

| Check | Failure code | User action |
| --- | --- | --- |
| Cannot read, write or atomically replace file | `io-error` | Check the path, permissions and free space |
| Wrong magic or truncated fixed header | `invalid-header` | Select a Society save or recover the backup |
| Older or newer container version | `unsupported-container` | Open with a build supporting that container |
| Invalid size, broken stream, trailing bytes or digest mismatch | `corrupt-save` | Recover the backup |
| `core.schemaVersion` differs from `WorldState.SchemaVersion` | `unsupported-schema` | Use the matching state schema |
| `core.rulesVersion` differs from `SimulationInfo.RulesVersion` | `incompatible-rules` | Use the matching simulation rules |
| `core.contentDigest` differs from the active definitions | `content-mismatch` | Restore the matching data set |
| Missing, malformed, noncanonical or inconsistent state | `invalid-state` | Report the failing field and try the backup |

At any stage a missing or malformed payload compatibility field is invalid state. Reject both older and newer incompatible saves without guessing defaults, converting in place or silently starting a new world. No migrations in P1.6. Engine, SDK and OS versions are diagnostic information. Compatibility is determined by the table.

## Safe load and replacement

1. Validate lengths with checked arithmetic before allocating. Require a single complete stream, exactly the stated file length and decoded size, and bounded decompression. Cap each byte count at 1 GiB in v1 on both write and read. Reject oversized saves before replacing any file. This is a format limit, separate from the 512 × 512 memory benchmark.
2. Verify the digest and compatibility. Decode into a separate candidate. Validate dimensions and cell count, biome and water consistency, valid river endpoints including map-edge outlets, queue order, unique positive sequences, strictly future due ticks, next IDs and event order. Pending targets may legitimately become stale. Resolve them at execution time.
3. Re-encode the candidate and require identical canonical bytes. Restore the applicable systems and handlers. Only after validation succeeds, replace the host on the main thread and call `MapView.Attach` again, even for an equal terrain revision. Start paused at the saved tick, clear timing debt, selection and caches, and fit the map. Loading consumes no tick and adds no event.
4. For writes, create a unique temporary file beside the slot, finish compression, flush to disk, close and validate it. Atomically replace the primary while retaining a known-good prior generation as `.bak`. For a first save use a same-directory atomic rename. Never delete the primary first or overwrite a good backup with a corrupt primary. Ignore orphan temporaries on startup. Offer explicit backup recovery with its tick. Never silently roll back.

Only a save that the running program can continue becomes the backup or is offered for recovery. Each queued command needs a handler, and each item of scheduled work needs a system that declares its kind and runs when it is due. An intact save that needs another build or program is set aside as `.other-build-N`. The runner can still load a save whose only problem is such queued work, to inspect or dump its saved tick. It refuses to advance it or to `--save` it anywhere, with `invalid-state`, exit 2 and no file changed.

State is also invalid if a cell value is outside the limits in `TerrainMap`, sea lies above 0 cm, two river segments start in one cell, or a river flows back into itself.

## Headless interface

- `--save FILE` writes once at the final committed tick. `--dump DIR` remains diagnostic JSON. The binary save and JSON dump have distinct readers.
- `--load FILE` is mutually exclusive with generation and fixture inputs. Allow queries, reporting, dumps and a final save. Preserve the runner's absolute `--ticks N` target. An omitted target on load means inspect at the saved tick. Reject an earlier target. With `--every N`, report after each N additional hours from the starting tick and always report the final tick once.
- Return 0 on success, 1 for a valid comparison with differences, and 2 for usage, save or load failure. Print the stable code and detail on stderr. Failed loads produce no checkpoint or output save.

Run these as independent processes from the built repository in a fresh output directory. The final comparison must return 0. The intermediate query must report tick 23.

```sh
runner=src/Society.Headless/bin/Debug/net10.0/Society.Headless.dll
mkdir -p artifacts/replay
dotnet "$runner" --seed 42 --ticks 168 --dump artifacts/replay/control
dotnet "$runner" --seed 42 --ticks 23 --save artifacts/replay/region.society
dotnet "$runner" --load artifacts/replay/region.society --cell 0,0
dotnet "$runner" --load artifacts/replay/region.society --ticks 168 --dump artifacts/replay/resumed
dotnet "$runner" --compare artifacts/replay/control/tick-168.json artifacts/replay/resumed/tick-168.json
```

## Fresh-process test with changing state

A static map can pass a replay test even when the loader loses queued work. Build a small test executable under `tests/Society.ReplayProbe/` referencing the simulation library. Use the production codec and register the same probe system and handlers on every launch. Keep probe code out of the game and normal runner.

Use the xUnit process pattern in `HeadlessRunnerTests`. Launch three distinct child processes with `dotnet` and the built probe DLL. Wait for each to exit successfully, capture stdout and stderr, and give each an isolated working directory. Only the save crosses into the resumed process. The parent holds the expected results.

1. **Control.** Use `new WorldState(42, WorldFixtures.CreateTinyWorld().Terrain)` and run to tick 168. The fixture alone has seed 0. Report checkpoints at 23, 24, 25 and 168 including the root and subsystem digests.
2. **Writer.** Start independently with the same inputs, save at 23 and exit. Compare its checkpoint with the control.
3. **Reader.** Load the file alone, report tick 23 before stepping and run through 168. Compare all four checkpoints and final canonical bytes with the control. Never replay ticks 1–23 to reconstruct missing values.

The test system starts with an unsigned 64-bit accumulator of zero. In the commit phase, after claiming any due wake, XOR in `KeyedRandom.Draw(context.Seed, context.Boundary.Tick, 7, 0, 0, 0)`. Persist the result using an ordinary history event per tick with kind `probe-xor-` followed by 16 lowercase hex digits. The reader requires exactly one such entry for the saved tick and restores its value before stepping. This keeps the production schema free of test fields.

| Boundary | Required evidence |
| --- | --- |
| Initialisation | Queue the two commands described above. Their handlers record `probe-first` for sequence 1 and `probe-second` for sequence 2 |
| Every third tick | Issue one ID of type `probe`, beginning at 1 |
| 19 | Schedule one `probe-wake` for tick 25. Raise cell (0,0) from 1200 to 1201 cm using `ReplaceTerrain` |
| 23 | Accumulator `c6aec34da9ff55e7`, cell (0,0) at 1201 cm, terrain revision 1, next probe ID 8, cursor 2, one pending command and one scheduled wake |
| 24 | Unsigned draw `15698361616164857058`, issued probe ID 8 |
| 25 | Record `probe-first`, then claim and record `probe-wake` once. Both queues empty |
| 168 | Accumulator `731016334daaa5ca`, 56 probe IDs issued, no duplicate events |

## Acceptance checks

- Exercise older and newer values independently for container, schema and rules. Change the content digest separately. For payload mutations rebuild compression, lengths and checksum so tests reach the intended validation branch.
- Test a truncated file, wrong digest, excess decoded bytes, duplicate sequence, invalid next ID, missing tick-23 accumulator and attempted capture during a failed step. Verify the expected error or probe failure and unchanged live state. Inject a write failure before replacement and recover the prior tick from disk.
- Round-trip generated coastal and inland maps plus a hand-built map. Include a mutated deposit or cell. In a rendered Godot window load a headless save and inspect a known river outlet. Save from Godot and compare its tick and digests in the runner. Test replacing two worlds with equal revisions.
- Report the [performance measurements](testing.md) and platform coverage. Keep cross-platform replay unverified until matching Linux and Windows runs agree.
