# Coordinating Claude Code, Codex and human contributors

[Project index](../README.md) · [Roadmap](roadmap.md) · [Shared rules](../AGENTS.md)

A task is a small, testable change with an ID. A phase groups tasks. The coordinator can be a human or a main agent session. Separate assistants have no guaranteed shared memory.

## Project agents

| Claude Code agent | Typical write scope | Boundary |
| --- | --- | --- |
| [society-simulation](../.claude/agents/society-simulation.md) | Assigned domain files under `src/Society.Simulation/` and named data files | Owns rules and state transitions |
| [society-client](../.claude/agents/society-client.md) | Assigned Godot scripts, scenes and assets under `src/Society.Game/` | Consumes read-only views and sends commands |
| [society-tests](../.claude/agents/society-tests.md) | Assigned fixtures and test files under `tests/` | Checks observable behaviour independently |
| [society-review](../.claude/agents/society-review.md) | Read only | Reviews changes against acceptance criteria |

These scopes are conventions. The coordinator assigns exact files for each run. Use the same roles as task descriptions when dividing work across tools. A named agent is optional.

## One integration owner per change

1. Identify the base commit, task ID, prerequisites and acceptance examples. For separate sessions, record who owns which files in the task or PR description. Use separate branches or worktrees for simultaneous independent sessions.
2. Agree on field names, units, failure behaviour and a small example first. The coordinator owns the headless runner (src/Society.Headless/), shared types, project references, registration, save format, global configuration, documentation and phase checkboxes unless explicitly reassigned.
3. Split only independent work. In a shared checkout assign disjoint paths, including generated files. If two tasks need the same file, sequence them or have the coordinator make that edit. Avoid concurrent builds that write to the same output directory.
4. Give each worker the brief below. A worker finding a missing interface returns a proposed change to the coordinator. The coordinator settles it and updates affected workers.
5. Integrate in dependency order. Run focused tests, then the combined checks in [testing](testing.md). Give society-review the full diff including new files, allowed paths and test output. Check for missed wiring and duplicate implementations. Update the phase checkbox only after its acceptance checks pass.
6. Hand the next session the integrated commit or branch and any failing seed. Keep the canonical task list in the phase files.

## Delegation brief

```text
Task ID and intended behaviour
Base branch or commit and prerequisites already present
Read these files
Write only these paths
Shared interface and units
Acceptance example and boundary case
Checks to run
Out of scope
Return changed paths, results, assumptions and integration needs
```

## Worked example

After P1.2b the coordinator supplies the agreed [view and sample map](view-contract.md). The simulation worker generates elevation and climate. The tests worker builds fixtures that check bounds, stable cell order and seed variation. The client worker can run P1.5 against the agreed sample once its prerequisites exist. The coordinator connects the real generator and verifies that selecting a cell reports the same values as the headless runner.

## Prompts to reuse

**Claude Code**

> Read CLAUDE.md and the P1 brief. Check the next open task and its prerequisites. Define the smallest shared interface first. Where work is independent, give each project subagent an exclusive path list and acceptance case. Integrate, run the checks and report evidence for that task only.

**Codex continuing from another session**

> Read AGENTS.md and the relevant phase file. Inspect the handoff commit and reproduce the last verified check. Implement the next unblocked task, preserve existing interfaces unless a change is needed, and report the new checks and next task.

**Review**

> Review the current diff against the assigned task and linked specs. Prioritise reproducible behaviour errors, conservation failures, nondeterminism, persistence gaps and missing tests. Give file locations and a minimal reproduction. Leave the files unchanged.

## Parallel editing exercise

After P1.2b, use a disposable integration branch with a clean baseline and a recorded passing build. This exercise tests coordination and file ownership. A successful read-only review cannot establish that concurrent edits work.

1. The coordinator confirms the actual project paths, provides the same base commit, fixture and public interface to all workers and records each allowed path. Keep project references, shared contracts, generated files and runner wiring under one owner. Use isolated worktrees or disjoint paths with builds deferred to the coordinator.
2. Launch the three writers concurrently. Ask each for a minimal compilable change against the existing fixture. Each must stop and report an interface gap instead of editing a shared file.

| Agent | Exclusive example path | Exercise |
| --- | --- | --- |
| society-simulation | src/Society.Simulation/World/FixtureProbe.cs | Read the four cell values from the public view in row order. |
| society-client | src/Society.Game/Rendering/FixturePalette.cs | Map the four biome keys to distinct Godot colours. |
| society-tests | tests/Society.Tests/FixtureBoundsTests.cs | Assert four expected cells and rejection of negative and upper-bound indices using the public fixture. |

3. Require a changed-path list and patch from each worker. Check staged, unstaged and untracked files against the allowlists. Integrate without overwriting another worker. Make any temporary smoke harness a separate coordinator edit. Exercise the probe and palette on the same four cells, then run the full build and tests.
4. Supply society-review the base commit, **complete combined diff including new files**, path assignments, commands, exit statuses and test output. It has Read, Grep and Glob only. Have it identify missing evidence, accidental shared writes and behaviour failures.
5. Record which named agents actually overlapped, the result of each check, conflicts and any review findings. Pass only with three attributable, disjoint changes, working integration and review evidence. A missing tool or skipped build means incomplete. Keep the exercise separate from the implementation branch.
