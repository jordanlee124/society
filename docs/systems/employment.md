# Jobs and the labour market

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/03-economy.md)

Jobs arise when a household, business or public body needs labour and can support it. Start with household chores and subsistence work in phase 2. Paid contracts arrive in phase 3.

## Matching work

1. Employers estimate output, demand, available inputs and affordable hours. Post openings with location, skill threshold, wage, schedule and risk.
2. Workers consider take-home pay, travel time, aptitude, safety and prospects. Compare with existing work and subsistence needs. Later include legal or social restrictions.
3. Match compatible offers deterministically. Resolve equal candidates using the [keyed tie rule](../simulation-contract.md). Reserve hours so a person cannot work two full shifts at once.
4. Record actual hours, output and pay due. Transfer wages from employer to worker through the [ledger](economy.md). Expose arrears or insolvency if a payment cannot settle.
5. Improve skills through experience. Revisit wages when vacancies persist. Release workers on closure, migration, death or mobilisation.

## Occupation catalogue

Begin with [the first twelve occupations](../v0.1.md). Expand into herding, hunting, charcoal burning, quarrying, masonry, carpentry, butchery, tailoring, pottery, cart driving and shopkeeping. Public institutions create demand for guards, officers, tax collectors and administrators. Larger towns can sustain healers, teachers and innkeepers. Ports need sailors, shipwrights and dockworkers.

Define occupations in data with compatible tasks, tools, skill effects and training requirements. One occupation can perform multiple operations.

## Checks

Open a higher-paying mine near a farm with workers eligible for both. Compare employment, commuting, food output and employer balances. Repeat with an unreachable mine or insufficient payroll. Inspect offers refused, vacancies, wages and hours by sector. Account for every worker removed from production by [military service](warfare.md).
