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
