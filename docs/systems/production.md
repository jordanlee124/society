# Goods and production chains

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/03-economy.md)

A recipe declares its workplace, required skill, worker hours, duration, inputs, tool requirements, output quantities and losses. Natural extraction also references a site with remaining stock or a seasonal yield.

## Chains to support

```text
Fields → grain → mill → flour → bakery → bread → meals
River → fishing hut → fish → meals
Forest → logs → sawmill → planks → housing and carts
              → firewood → household heat
              → kiln → charcoal ─┐
Mine → iron ore ────────────────┴→ smelter → iron bars → smithy → tools
Fibre crops → fibre → weaving shed → cloth → households
Quarry → stone → construction
```

Tools can improve yields. Preserve a slower route to basic food, shelter and fuel so a settlement without tools can start. Define whether an item is consumed, wears down or remains available after use.

## Work orders

1. Validate labour, site, input stock, available equipment and output space.
2. Reserve the batch exactly once. Move consumed inputs into work in progress when work starts.
3. Advance by hours actually worked. Missing labour pauses progress. Apply seasonal modifiers at the documented stage.
4. Complete the batch into local storage with a recipe receipt. Record spoilage, waste or damage separately. On cancellation, release reservations and account for recoverable items.

## Expansion

Extend crops to barley, vegetables and fruit. Add livestock, horses, meat, cheese, leather, copper, coal, gold, salt, bricks, mortar, pottery, furniture and clothing. Advanced workshops can supply ships, weapons, armour and ammunition. Wine, jewellery, spices and silk support luxury markets.

## Checks

Run a batch with exactly enough inputs and a second competing order. Only the funded and supplied order can start. Save halfway through, reload and verify output appears once. Remove charcoal and verify iron output stalls when existing fuel is exhausted. The inspector should identify the missing input, blocked quantity and waiting jobs.

## Traceability and equipment

**P3.2** assigns immutable lot IDs to harvests and recipe outputs. Each receipt names its input lots and quantities, producer, tick, work order and output lots. Preserve links through splits, transfers, merges and consumption. Consume oldest available lots first, breaking equal ages by lot ID. For a mixed batch expose all contributing harvests and recorded input shares. Keep a compact lineage index after routine ledger summaries. Test two harvests mixed into flour, split across two bakeries and consumed after a save. No input quantity may be spent twice.

| Task | Producer | First proposed recipe | Result |
| --- | --- | --- | --- |
| P4.2 | Builder at a cart depot | 6 planks, 2 iron bars, 8 labour hours | One durable handcart with a 100 kg payload limit |
| P6.1 | Smith at a smithy | 1 plank, 1 iron bar, 4 labour hours | One spear issued to one recruit |

Register equipment as assets. Record ownership, availability, issue and return. P4.2 defines per-unit cargo masses for countable goods. Test missing inputs and allocation of one asset to two users. Future equipment types need supply definitions before campaigns may require them.
