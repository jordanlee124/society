# Society in Claude Code

@AGENTS.md

Use the [coordination guide](docs/workflow.md) for work involving subagents. The main conversation owns the headless runner, the task plan, shared interfaces, integration and final verification. For a small task, work directly.

Project agents live in [.claude/agents](.claude/agents/). Use `society-simulation` for world rules, `society-client` for Godot, `society-tests` for independent fixtures and `society-review` for read-only review.

Pass each agent its task ID, applicable spec paths, agreed interface, exclusive file list, checks and exclusions. Ask it to read `AGENTS.md` itself. Provide the relevant context explicitly because separate sessions may have different histories. Do not import the full design library into every task.

Start at [P1.1](docs/phases/01-world.md) on a fresh checkout. Keep the first project setup under one owner until the solution and project references work.
