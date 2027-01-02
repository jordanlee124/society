# Phase 2 balance and starting households

[Founding rules](founding.md) · [Phase 2 tasks](phases/02-settlements.md) · [Units](simulation-contract.md)

These are starting values for playtesting one camp. They describe arrivals carrying supplies from outside the region. Local production starts later. The first release can eventually seed [several groups](v0.1.md).

## One source of numbers

P2.1 created `data/phase2.json`. P2.4 added `walking` and raised it to version 2. After implementation that file owns the values. Embed it in the simulation assembly so the game, runner and tests load the same definitions from any working directory. Use a single immutable validated catalogue. Refuse missing, extra, duplicate, out-of-range or wrongly typed fields before creating a world. Include the file in the [content digest](founding.md#saves-and-replay).

```json
{
  "founders": {
    "agesYears": [
      [28, 30, 7, 2], [32, 31, 10, 4], [35, 37, 13, 6],
      [26, 29, 5, 1], [38, 36, 15, 9], [31, 33, 8, 3],
      [34, 35, 12, 7], [29, 27, 6, 2], [36, 40, 14, 8],
      [30, 32, 9, 5], [33, 34, 11, 4], [27, 28, 6, 1]
    ],
    "stockPerHousehold": {
      "firewood": 24000,
      "grain": 72000,
      "tools": 1
    }
  },
  "nutrition": {
    "adultDailyMilliRations": 1000,
    "grainGramsPerRation": 600
  },
  "site": {
    "woodFullCreditCm": 50000,
    "woodReachCm": 200000,
    "woodWeightPercent": 20
  },
  "version": 2,
  "walking": {
    "adultYears": 18,
    "dailySeconds": 28800,
    "departureGapHours": 1,
    "endHour": 17,
    "fordSeconds": 120,
    "nightlyDecay": 2,
    "pathDiscountPercent": 15,
    "pathEndsBelow": 6,
    "pathStartsAt": 12,
    "startHour": 7,
    "surveySeconds": 3600,
    "surveyWalkers": 2,
    "wearCap": 60
  }
}
```

For this exact example, the [canonical JSON](simulation-contract.md) digest is `43d38135330aedeaa70a02a84097af1917d24ca43a771cfc34c3ec32ab4d39e6`. Test against this value independently of the loader.

Each row is one four-person household in ID order. Columns are mother, father, older child, younger child. Children are daughter then son in odd-numbered households and son then daughter in even ones. Parents form a pair, have no recorded ancestors and are unrelated across households. Each child references both parents. All are alive at full health, with no assigned occupation or skill bonus. This fixed roster makes comparisons across terrain seeds meaningful.

Use completed years plus `(37 × personId) mod 365` days at entry, so birthdays do not all fall on 1 January. Require at least one row, adult ages 18–80, children 0–15 in strictly descending age order, and each parent at least 16 full years older than each child after offsets. Require version 2, positive nutrition values, `0 ≤ woodFullCreditCm < woodReachCm`, a weight from 0 to 100 and nonnegative stock. Use checked integer totals. Zero tools is a valid test variant. The `walking` values are described in the [walking contract](walking.md#time-wear-and-continuity).

## Opening accounts

| Quantity | Per household | Whole camp |
| --- | ---: | ---: |
| People | 2 adults and 2 dependants | 24 adults and 24 dependants |
| Grain | 72,000 g | 864,000 g |
| Firewood | 24,000 g | 288,000 g |
| Tools | 1 whole tool | 12 tools |

These are the P2.4 accounts. For P2.2 use the [next version](#p22-catalogue-for-implementation). One adult-day is 1,000 milli-rations. At 600 g of grain per ration the group carries 1,440 adult-days of food equivalent, or 30 days if all 48 people consume adult portions. This is a comparison measure. The inventory counts the food once, as grain. Never credit separate ration stock or free seed grain. Starting fuel is a short reserve. No cash, logs, finished buildings, beds, standing crops, claims or paid jobs exist yet.

## P2.2 catalogue for implementation

This is the complete proposed replacement for version 2 when [subsistence](subsistence.md) lands. Keep the embedded file and its tests at v2 until the loader, records and fixtures change together. The v2 opening accounts above remain the P2.4 baseline. **Opening grain is fixed at 144 kg per household for P2.2.** Other values are playtest defaults. See the [two-year budget](subsistence.md#two-year-budget) for the trade-off between seed and meals.

```json
{
  "crop": {
    "closeMonth": 10,
    "cutMonth": 7,
    "cutSecondsPerM2": 72,
    "maxAreaM2": 3000,
    "maxRainCreditPercent": 110,
    "maxSlopeExclusivePpm": 150000,
    "minFertilityPpm": 400000,
    "normalGramsPerM2": 120,
    "preferredWalkSeconds": 1800,
    "seedGramsPerM2": 15,
    "sowMonth": 4,
    "sowSecondsPerM2": 90,
    "tendMonth": 6,
    "tendSecondsPerM2": 18,
    "untendedPpm": 500000
  },
  "founders": {
    "agesYears": [
      [28, 30, 7, 2],
      [32, 31, 10, 4],
      [35, 37, 13, 6],
      [26, 29, 5, 1],
      [38, 36, 15, 9],
      [31, 33, 8, 3],
      [34, 35, 12, 7],
      [29, 27, 6, 2],
      [36, 40, 14, 8],
      [30, 32, 9, 5],
      [33, 34, 11, 4],
      [27, 28, 6, 1]
    ],
    "stockPerHousehold": {
      "firewood": 24000,
      "fish": 0,
      "foraged-food": 0,
      "grain": 144000,
      "tools": 1
    }
  },
  "nutrition": {
    "adultDailyMilliRations": 1000,
    "fishGramsPerRation": 1500,
    "forageGramsPerRation": 2400,
    "freshMeals": 3,
    "fuelGramsPerPerson": [3000, 1500, 1000, 2000],
    "grainGramsPerRation": 600,
    "grainLossPpmPerMonth": 10000,
    "olderChildMilliRations": 700,
    "olderChildUnderYears": 14,
    "seedReleaseAfterMisses": 3,
    "smallChildMilliRations": 500,
    "smallChildUnderYears": 5
  },
  "records": {
    "days": 90,
    "months": 24,
    "shortageRecoveryDays": 30,
    "shortageStartDays": 3,
    "shortageWindowDays": 30
  },
  "site": {
    "woodFullCreditCm": 50000,
    "woodReachCm": 200000,
    "woodWeightPercent": 20
  },
  "version": 3,
  "walking": {
    "adultYears": 18,
    "dailySeconds": 28800,
    "endHour": 17,
    "fordSeconds": 120,
    "nightlyDecay": 2,
    "pathDiscountPercent": 15,
    "pathEndsBelow": 6,
    "pathStartsAt": 12,
    "startHour": 7,
    "wearCap": 60
  },
  "weather": {
    "maxRainPercent": 150,
    "minRainPercent": 50,
    "normalRainPercent": [25, 30, 15, 30],
    "temperatureOffsetsDeciC": [-80, 0, 80, 0]
  },
  "wild": {
    "fishGramsPerHour": 450,
    "fishGramsPerSeason": 90000,
    "forageGramsPerHour": [432, 528, 720, 720],
    "forageGramsPerSeason": 48000,
    "riverMeanLps": 100,
    "woodCapacityGrams": 100000000,
    "woodGramsPerHour": 5000,
    "woodRegrowthGramsPerSeason": 750000
  },
  "work": {
    "foodBufferDays": 7,
    "freshBufferDays": 2,
    "fuelBufferDays": 3,
    "haulGramsPerHour": 40000,
    "loadGrams": 20000,
    "withoutToolPpm": 600000
  }
}
```

For this v3 object the canonical digest is `6ebe156e4ba217e77ba5b6f5e6465937f45623f6ce317981f3d5321ca3eaffc4`. Each household brings 144 kg of grain. That covers the original 72 kg for food, up to 45 kg for sowing and a 27 kg margin. All three come from one stock.

| Opening v3 stock | Per household | Camp |
| --- | ---: | ---: |
| Grain | 144 kg | 1,728 kg |
| Of which seed can be protected | up to 45 kg | up to 540 kg |
| Firewood | 24 kg | 288 kg |
| Tools | 1 | 12 |
| Fish and foraged food | 0 | 0 |

All the grain together supplies 2,880 adult rations, or 60 days at 48 adult portions and 72 days at the opening age mix. Protecting the full seed allowance leaves 1,188 kg for meals, or 49.5 days at 40 rations a day. These comparisons ignore spoilage and birthdays.

Keep v2 validation for surviving keys. Reject any missing or extra key including the three obsolete survey controls. Use signed 64-bit grams, signed 32-bit other settings and checked wide products. All seasonal lists have four entries in winter, spring, summer, autumn order. Require positive rates, needs, durations, capacities and retention limits. Permit zero opening quantities, zero regrowth and zero loss. Temperature offsets can be signed. Require each grams-per-ration setting to divide 12,000, rising age cutoffs and portions, bounded ppm (0–1,000,000), ordered crop months within their specified seasons, rain shares totalling 100, and rain limits bracketing 100. Require the rain credit cap between 100 and the maximum. Require area 1–10,000 m², enough capacity to carry seed for one square metre, a fresh buffer no longer than shelf life and an adult ration of 1,000 milli-rations. Reject overflows in total opening stock, per-trip production, crop output or meal conversion. Require a positive field preference time and `1 ≤ shortageStartDays ≤ shortageWindowDays ≤ shortageRecoveryDays ≤ days` in `records`. Require `1 ≤ nutrition.seedReleaseAfterMisses ≤ records.days`. The one-row and zero-tool fixtures use their own matching catalogue digests.

## Later additions to the same catalogue

Add each section with its task, tests and definition version change. An absent future section grants no output. Keep calculation order, rounding and conservation rules in the system specs. Document the playtest evidence when tuning values.

| Before | Agree and add | First check |
| --- | --- | --- |
| P2.4 | Walking seconds, crossing penalties, wear and decay, daily availability | A trip and work share the same 3,600 seconds per person per hour |
| P2.2 | [Version 3 above](#p22-catalogue-for-implementation) and [subsistence](subsistence.md) | Reconcile a tool-free household through its first harvest, including travel and failed work |
| P2.3 | Plot dimensions in cm, materials by unit, builder seconds, beds and storage per design | A delayed delivery delays completion without duplicating reserved materials |
| P2.5 | Age bands, eligibility, gestation, health effects and mortality rates with time units | Reconcile people, family links and claims through a birth and death |

Use grams for bulk stock and whole units for countable goods. P2.2 defines food preparation and any grain reserved for planting. P2.3 must include a shelter buildable with the goods and tools available in Phase 2.
