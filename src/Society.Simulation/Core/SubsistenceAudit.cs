using System.Collections.Immutable;
using System.Text.Json;

namespace Society.Simulation;

/// <summary>
/// Checks saved food, fuel, fields and shortages against the land, the people, today's trips and history. Births, deaths
/// and trade do not exist yet, so the goods of each household must add up from its opening stock. A task that adds
/// another way for people or goods to come and go has to extend these sums.
/// </summary>
internal sealed class SubsistenceAudit(WorldRecords records, IReadOnlyList<HistoryEvent> events, Definitions definitions, ulong clock)
{
    private readonly Catalogue _catalogue = records.Catalogue;
    private readonly ILookup<ulong, Person> _living = records.People.Where(p => p.Life == LifeStatus.Alive).ToLookup(p => p.HouseholdId);
    private readonly Dictionary<ulong, Field> _fields = [];
    private readonly ILookup<ulong, Walker> _trips = records.Transport.Walkers.ToLookup(
        w => records.People.First(p => p.Id == w.PersonId).HouseholdId);

    /// <summary>The last day that has ended, or zero.</summary>
    private readonly ulong _closedDay = SimulationCalendar.DayAt(clock) - 1;

    /// <summary>Requires weather, fields and wild stocks that fit this tick and this land.</summary>
    public void CheckEnvironment()
    {
        WorldEnvironment environment = records.Environment;
        Weather weather = definitions.WeatherAt(records.Seed, clock);
        Require(environment.Weather == weather,
            $"the weather at tick {clock} must be {weather.RainPercent}% since tick {weather.StartTick}");
        int last = -1;
        foreach (Field field in environment.Fields)
        {
            Require(field.Cell > last && field.Cell < records.Terrain.Cells.Length, $"field {field.Cell} is repeated, out of order or off the map");
            last = field.Cell;
            CheckField(field);
        }

        last = -1;
        foreach (Site site in environment.Sites)
        {
            Require(site.Cell > last && site.Cell < records.Terrain.Cells.Length, $"site {site.Cell} is repeated, out of order or off the map");
            last = site.Cell;
            Site full = WildStocks.Full(records.Terrain, site.Cell, environment.FieldAt(site.Cell) is not null, _catalogue.Wild);
            Require(site.FishGrams <= full.FishGrams && site.ForageGrams <= full.ForageGrams && site.TimberGrams <= full.TimberGrams,
                $"site {site.Cell} holds more than it can");
            Require(site != full, $"site {site.Cell} is full and must be left out");
        }

        CheckRenewal();
    }

    /// <summary>Requires stores, counters and shortages that the trips and history explain.</summary>
    public void CheckHouseholds()
    {
        foreach (Household household in records.Households)
        {
            CheckLots(household);
            CheckToday(household);
            CheckGoods(household);
            foreach (DayEntry<Totals> day in household.Accounts.Closed)
            {
                DailyNeed need = HouseholdNeeds.Of(day.Day, _living[household.Id], _catalogue);
                Require((day.Totals.FoodDueMilli, day.Totals.FuelDueGrams) == (need.FoodMilli, need.FuelGrams),
                    $"household {household.Id} did not need that on day {day.Day}");
                const int PartsPerMilli = Catalogue.PartsPerRation / 1_000;
                long hungry = Math.Max(0, need.FoodMilli * PartsPerMilli - HouseholdNeeds.PartsIn(day.Totals.Eaten, _catalogue.Nutrition));
                Require(day.Totals.FoodMissingMilli == (hungry + PartsPerMilli - 1) / PartsPerMilli,
                    $"household {household.Id} did not miss that on day {day.Day}, by what it ate");
            }
        }
    }

    /// <summary>Requires harvests, crop failures and shortages that fit the households, and the open shortages to fit them.</summary>
    public void CheckEvents()
    {
        var harvested = new HashSet<ulong>();
        var lost = new Dictionary<ulong, long>();
        var closed = new HashSet<(ulong, ulong)>();
        var open = new Dictionary<(ulong, string), HistoryEvent>();
        (ulong, int, ulong, string, string) last = default;
        foreach (HistoryEvent entry in events.Where(e => SubsistenceEvents.IsReserved(e.Kind)))
        {
            string name = $"event {entry.Id}";
            ulong id = entry.Subject.Id;
            Require(entry.Subject.Type == EntityTypes.Household && id >= 1 && id <= (ulong)records.Households.Length, $"{name} needs a household");
            var place = (entry.Tick, entry.Kind is SubsistenceEvents.ShortageStarted or SubsistenceEvents.ShortageEnded ? 1 : 0, id, entry.Kind, entry.Reason ?? "");
            Require(Precedes(last, place), $"{name} is out of order within its tick");
            last = place;
            switch (entry.Facts)
            {
                case HarvestFacts harvest:
                    Require(harvested.Add(id), $"household {id} has two first harvests");
                    CheckHarvest(entry, harvest, name);
                    break;
                case CropFailureFacts failure:
                    Require(closed.Add((entry.Tick, id)), $"household {id} lost one crop twice");
                    CheckFailure(entry, failure, name);
                    lost[id] = checked(lost.GetValueOrDefault(id) + failure.LostGrams);
                    break;
                case ShortageFacts shortage:
                    CheckShortage(entry, shortage, open, name);
                    break;
            }
        }

        foreach (Household household in records.Households)
        {
            Totals lifetime = household.Accounts.Lifetime;
            Require(harvested.Contains(household.Id) == lifetime.CutGrams > 0, $"household {household.Id} needs a first harvest exactly if it cut grain");
            Require(lost.GetValueOrDefault(household.Id) == lifetime.UncutLossGrams, $"the crops household {household.Id} lost do not match history");
            CheckComplete(household, SubsistenceEvents.Food);
            CheckComplete(household, SubsistenceEvents.Fuel);
            CheckGap(household, SubsistenceEvents.Food, household.FoodGap, open.GetValueOrDefault((household.Id, SubsistenceEvents.Food)));
            CheckGap(household, SubsistenceEvents.Fuel, household.FuelGap, open.GetValueOrDefault((household.Id, SubsistenceEvents.Fuel)));
        }
    }

    private static bool Precedes((ulong Tick, int Phase, ulong Id, string Kind, string Reason) a, (ulong Tick, int Phase, ulong Id, string Kind, string Reason) b) =>
        a.Tick != b.Tick || a.Phase < b.Phase || (a.Phase == b.Phase && (a.Id < b.Id || (a.Id == b.Id
            && (string.CompareOrdinal(a.Kind, b.Kind) < 0 || (a.Kind == b.Kind && string.CompareOrdinal(a.Reason, b.Reason) < 0)))));

    private void CheckField(Field field)
    {
        string name = $"field {field.Cell}";
        CropRules crop = _catalogue.Crop;
        SimulationDate date = SimulationCalendar.DateAt(clock);
        Season season = SimulationCalendar.SeasonAt(clock);
        Require(field.HouseholdId >= 1 && field.HouseholdId <= (ulong)records.Households.Length, $"{name} has no owner");
        Require(_fields.TryAdd(field.HouseholdId, field), $"household {field.HouseholdId} has two fields");
        Require(CropYield.IsEligible(records.Terrain, field.Cell, crop) && records.Settlements.All(s => records.CellOf(s) != field.Cell),
            $"{name} is not on land for a crop");
        Require(date.Year > 1 || date.Month >= crop.SowMonth, $"{name} is claimed before the first sowing");
        Require(field.LossRemainder < PpmAccrual.Scale, $"{name} has a whole gram left to lose");
        Require(field.SownM2 <= crop.MaxAreaM2 && field.TendedM2 <= field.SownM2 && field.CutM2 <= field.SownM2, $"{name} has impossible areas");
        bool isRipe = season == Season.Summer && field.SownM2 > 0;
        Require(field.SownM2 == 0 || isRipe || (season == Season.Spring && date.Month >= crop.SowMonth), $"{name} cannot be sown in month {date.Month}");
        Require(field.TendedM2 == 0 || isRipe || date.Month >= crop.TendMonth, $"{name} is tended too early");
        Require(field.CutM2 == 0 || (isRipe && date.Month >= crop.CutMonth), $"{name} is cut too early");
        int? rain = isRipe ? SpringRainBefore(clock) : null;
        long ripe = rain is { } percent ? Ripe(field.Cell, field.SownM2, field.TendedM2, percent) : 0;
        Require(field.SpringRainPercent == rain && field.RipeGrams == ripe, $"{name} must have {ripe} g ripe after {rain?.ToString() ?? "no"} spring rain");
    }

    /// <summary>What was taken, lost to fields and grown back must explain every stock that is not full.</summary>
    private void CheckRenewal()
    {
        WorldEnvironment environment = records.Environment;
        WildRules wild = _catalogue.Wild;
        Renewal today = environment.Renewals.Today;
        // Only this morning's first sowings can claim land, and the rest happens at midnight.
        long claims = records.Transport.Walkers.Count(w => w.Activity == Activities.Sow
            && environment.FieldAt(w.Site) is { StoredGrams: 0 } f && f.SownM2 == TransportReader.UnitsDone(w, _catalogue));
        Require(today == Renewal.Zero with { ForageRetiredGrams = today.ForageRetiredGrams }
            && today.ForageRetiredGrams <= checked(claims * wild.ForageGramsPerSeason), "the land changed in a way that today's trips do not explain");

        Stock taken = Stock.Empty;
        foreach (Household household in records.Households)
        {
            taken += household.Accounts.Lifetime.Extracted;
        }

        long fish = 0;
        long forage = 0;
        long timber = 0;
        foreach (Site site in environment.Sites)
        {
            Site full = WildStocks.Full(records.Terrain, site.Cell, environment.FieldAt(site.Cell) is not null, wild);
            fish += full.FishGrams - site.FishGrams;
            forage += full.ForageGrams - site.ForageGrams;
            timber += full.TimberGrams - site.TimberGrams;
        }

        Renewal all = environment.Renewals.Lifetime;
        Require(taken.Fish == fish + all.FishRenewalGrams, "the fish taken, left and renewed do not add up");
        Require(taken.ForagedFood == forage + all.ForageRenewalGrams + environment.Fields.Length * wild.ForageGramsPerSeason - all.ForageRetiredGrams,
            "the wild food taken, left, renewed and lost to fields does not add up");
        // Each wood that became grass had been felled completely.
        long felled = taken.Firewood - timber - all.TimberGrowthGrams;
        Require(felled >= 0 && felled % wild.WoodCapacityGrams == 0 && (felled == 0 || records.Terrain.Revision > 0),
            "the timber felled, standing and regrown does not add up");
    }

    private void CheckLots(Household household)
    {
        string name = $"household {household.Id}";
        Require(household.LossRemainder < PpmAccrual.Scale, $"{name} has a whole gram left to lose");
        SimulationDate date = SimulationCalendar.DateAt(clock);
        Require(household.LossRemainder == 0 || (date.Year, date.Month) != (1UL, 1), $"{name} cannot have lost grain yet");
        ulong today = _closedDay + 1;
        Stock fresh = Stock.Empty;
        Stock delivered = Stock.Empty;
        (ulong Day, string Good) last = (0, "");
        foreach (Lot lot in household.Lots)
        {
            Require(lot.Good is Goods.Fish or Goods.ForagedFood && lot.Grams > 0, $"{name} has a lot of {lot.Grams} g of {lot.Good}");
            Require(lot.Day > last.Day || (lot.Day == last.Day && string.CompareOrdinal(lot.Good, last.Good) > 0), $"{name} has lots out of order");
            Require(lot.Day >= 1 && lot.Day <= today && lot.Day + (ulong)_catalogue.Nutrition.FreshMeals > today, $"{name} has a lot of day {lot.Day} on day {today}");
            last = (lot.Day, lot.Good);
            fresh = fresh.With(lot.Good, checked(fresh[lot.Good] + lot.Grams));
            delivered += lot.Day == today ? Stock.Of(lot.Good, lot.Grams) : Stock.Empty;
        }

        Require((fresh.Fish, fresh.ForagedFood) == (household.Stock.Fish, household.Stock.ForagedFood), $"{name} has fresh food that its lots do not explain");
        Stock home = _trips[household.Id].Where(w => w.Stage == WalkStages.Done).Aggregate(Stock.Empty, (sum, w) => sum + Extracted(w));
        Require((delivered.Fish, delivered.ForagedFood) == (home.Fish, home.ForagedFood), $"{name} has fresh food of today that nobody brought");
        Require(_trips[household.Id].Count(w => w.Tool) <= household.Stock.Tools, $"{name} has more tools out than it owns");
    }

    /// <summary>Meals, spoilage and losses are counted at midnight, so until then a day holds only what its trips did.</summary>
    private void CheckToday(Household household)
    {
        Totals expected = Totals.Zero;
        foreach (Walker walker in _trips[household.Id])
        {
            long done = TransportReader.UnitsDone(walker, _catalogue);
            long cut = walker.Activity == Activities.Cut && _fields[household.Id] is var field
                ? CropYield.Cut(field.RipeGrams, field.CutM2, field.SownM2) - CropYield.Cut(field.RipeGrams, field.CutM2 - (int)done, field.SownM2) : 0;
            expected += Totals.Zero with
            {
                LabourSeconds = walker.UsedSeconds, TravelSeconds = walker.UsedSeconds - walker.WorkedSeconds,
                SeedGrams = walker.Activity == Activities.Sow ? done * _catalogue.Crop.SeedGramsPerM2 : 0,
                CutGrams = cut, Extracted = Extracted(walker),
            };
        }

        Require(household.Accounts.Today == expected, $"household {household.Id} has counters that today's trips do not explain");
    }

    /// <summary>Everything a household ever had is used up, at home, on the way or at its field.</summary>
    private void CheckGoods(Household household)
    {
        Totals all = household.Accounts.Lifetime;
        Stock carried = _trips[household.Id].Aggregate(Stock.Empty, (sum, w) => sum + w.Cargo);
        long stored = _fields.GetValueOrDefault(household.Id)?.StoredGrams ?? 0;
        Stock had = _catalogue.StockPerHousehold + all.Extracted + Stock.Of(Goods.Grain, all.CutGrams);
        Stock used = all.Eaten + all.Spoiled + Stock.Of(Goods.Grain, all.SeedGrams) + Stock.Of(Goods.Firewood, all.FuelDueGrams - all.FuelMissingGrams);
        Stock has = household.Stock + carried + Stock.Of(Goods.Grain, stored);
        Require(had == used + has, $"household {household.Id} had {had} and used {used}, which does not leave {has}");
    }

    private Stock Extracted(Walker walker)
    {
        long done = TransportReader.UnitsDone(walker, _catalogue);
        return walker.Activity switch
        {
            Activities.Fish => Stock.Of(Goods.Fish, done),
            Activities.Forage => Stock.Of(Goods.ForagedFood, done),
            Activities.Wood => Stock.Of(Goods.Firewood, done),
            _ => Stock.Empty,
        };
    }

    private void CheckHarvest(HistoryEvent entry, HarvestFacts facts, string name)
    {
        // The reference to a field holds for good, so the owner still has it.
        Require(_fields.TryGetValue(entry.Subject.Id, out Field? field) && entry.Cell == PlaceOf(field.Cell), $"{name} is not at the household's field");
        Require(entry.Reason == SubsistenceEvents.Cut && entry.Causes.IsEmpty && entry.Actors is [var actor] && actor.Type == EntityTypes.Person
            && records.People.Any(p => p.Id == actor.Id && p.HouseholdId == entry.Subject.Id), $"{name} needs the person who cut as its only actor");
        Require(SimulationCalendar.SeasonAt(entry.Tick - 1) == Season.Summer && facts.SpringRainPercent == SpringRainBefore(entry.Tick - 1),
            $"{name} does not fit its season");
        Require(facts.CutM2 >= 1 && facts.CutM2 <= facts.SownM2 && facts.SownM2 <= _catalogue.Crop.MaxAreaM2 && facts.Grams >= 1
            && facts.Grams <= CropYield.Cut(Ripe(field!.Cell, facts.SownM2, facts.SownM2, facts.SpringRainPercent), facts.CutM2, facts.SownM2),
            $"{name} has an impossible yield");
    }

    private void CheckFailure(HistoryEvent entry, CropFailureFacts facts, string name)
    {
        Require(_fields.TryGetValue(entry.Subject.Id, out Field? field) && entry.Cell == PlaceOf(field.Cell), $"{name} is not at the household's field");
        Require(SimulationCalendar.BoundaryAt(entry.Tick).IsSeason && SimulationCalendar.SeasonAt(entry.Tick) == Season.Autumn
            && entry.Actors.IsEmpty && entry.Causes.IsEmpty, $"{name} does not belong to the close of a crop");
        Require(facts.SownM2 >= 1 && facts.SownM2 <= _catalogue.Crop.MaxAreaM2 && facts.TendedM2 <= facts.SownM2 && facts.CutM2 <= facts.SownM2,
            $"{name} has impossible areas");
        int fertility = records.Terrain.Cells[field!.Cell].FertilityPpm;
        int rain = SpringRainBefore(entry.Tick - 1);
        long ripe = Ripe(field.Cell, facts.SownM2, facts.TendedM2, rain);
        var expected = new CropFailureFacts(facts.SownM2, facts.TendedM2, facts.CutM2, fertility, rain, CropYield.IsReliable(records.Terrain, field.Cell),
            CropYield.Normal(facts.SownM2, fertility, _catalogue.Crop), ripe, ripe - CropYield.Cut(ripe, facts.CutM2, facts.SownM2));
        Require(facts == expected && (ripe == 0 || facts.CutM2 < facts.SownM2)
            && entry.Reason == (ripe == 0 ? SubsistenceEvents.ZeroYield : SubsistenceEvents.MissedCut), $"{name} does not follow from its crop");
    }

    private void CheckShortage(HistoryEvent entry, ShortageFacts facts, Dictionary<(ulong, string), HistoryEvent> open, string name)
    {
        RecordRules rules = _catalogue.Records;
        Household household = records.Households[(int)entry.Subject.Id - 1];
        Settlement camp = records.Settlements.First(s => s.Id == household.SettlementId);
        Require(entry.Cell == (camp.Column, camp.Row) && entry.Actors.IsEmpty && entry.Tick % SimulationCalendar.HoursPerDay == 0, $"{name} is not a midnight at camp");
        Require(entry.Reason is SubsistenceEvents.Food or SubsistenceEvents.Fuel, $"{name} needs a reason");
        ulong day = entry.Tick / SimulationCalendar.HoursPerDay;
        DailyNeed need = HouseholdNeeds.Of(day, _living[household.Id], _catalogue);
        Require(facts.Due == (entry.Reason == SubsistenceEvents.Food ? need.FoodMilli : need.FuelGrams), $"{name} has the wrong need for day {day}");
        Require(facts.FirstDay >= 1 && facts.FirstDay <= day && facts.ShortDays >= rules.ShortageStartDays
            && (ulong)facts.ShortDays <= day - facts.FirstDay + 1 && facts.Missing >= facts.ShortDays, $"{name} has impossible days");
        (ulong, string) key = (household.Id, entry.Reason!);
        if (entry.Kind == SubsistenceEvents.ShortageStarted)
        {
            Require(entry.Causes.IsEmpty && open.TryAdd(key, entry), $"{name} starts a shortage that is already open");
            Require(facts.Available < facts.Due && day - facts.FirstDay < (ulong)rules.ShortageWindowDays, $"{name} has no reason to start");
            DayEntry<Totals>[] window = [.. household.Accounts.Closed.ToArray()
                .Where(d => d.Day <= day && d.Day + (ulong)rules.ShortageWindowDays > day)];
            if (window.Length == (int)Math.Min(day, (ulong)rules.ShortageWindowDays))
            {
                DayEntry<Totals>[] shorts = [.. window.Where(d => Missing(d, entry.Reason!) > 0)];
                Require(shorts.Length == facts.ShortDays && shorts[0].Day == facts.FirstDay && shorts.Sum(d => Missing(d, entry.Reason!)) == facts.Missing,
                    $"{name} does not match the days before it");
            }

            return;
        }

        Require(open.Remove(key, out HistoryEvent? start) && entry.Causes.SequenceEqual([start.Id]), $"{name} ends a shortage that is not open");
        var from = (ShortageFacts)start!.Facts!;
        Require(facts.FirstDay == from.FirstDay && facts.ShortDays >= from.ShortDays && facts.Missing >= from.Missing && facts.Available >= facts.Due
            && entry.Tick >= start.Tick + (ulong)rules.ShortageRecoveryDays * SimulationCalendar.HoursPerDay, $"{name} does not follow from its start");
    }

    /// <summary>While every day since the first is kept, they say exactly when shortages started and ended.</summary>
    private void CheckComplete(Household household, string need)
    {
        DayEntry<Totals>[] days = household.Accounts.Closed.ToArray();
        if (days is not [{ Day: 1 }, ..])
        {
            return;
        }

        RecordRules rules = _catalogue.Records;
        var expected = new List<(ulong, string)>();
        bool isOpen = false;
        for (int i = 0; i < days.Length; i++)
        {
            int Short(int span) => days[Math.Max(0, i + 1 - span)..(i + 1)].Count(d => Missing(d, need) > 0);
            bool changes = isOpen ? i + 1 >= rules.ShortageRecoveryDays && Short(rules.ShortageRecoveryDays) == 0
                : Short(rules.ShortageWindowDays) >= rules.ShortageStartDays;
            if (changes)
            {
                expected.Add((days[i].Day * SimulationCalendar.HoursPerDay, isOpen ? SubsistenceEvents.ShortageEnded : SubsistenceEvents.ShortageStarted));
                isOpen = !isOpen;
            }
        }

        Require(events.Where(e => e.Facts is ShortageFacts && e.Subject.Id == household.Id && e.Reason == need)
            .Select(e => (e.Tick, e.Kind)).SequenceEqual(expected), $"history lacks or invents a {need} shortage of household {household.Id}");
    }

    private void CheckGap(Household household, string need, Gap? gap, HistoryEvent? start)
    {
        string name = $"the {need} shortage of household {household.Id}";
        RecordRules rules = _catalogue.Records;
        DayEntry<Totals>[] days = household.Accounts.Closed.ToArray();
        Require(gap?.StartEventId == start?.Id, $"{name} does not match its start in history");
        if (gap is null)
        {
            Require(ShortIn(rules.ShortageWindowDays) < rules.ShortageStartDays, $"{name} must be open");
            return;
        }

        var facts = (ShortageFacts)start!.Facts!;
        ulong started = start.Tick / SimulationCalendar.HoursPerDay;
        Require(_closedDay == started || days.Length < rules.ShortageRecoveryDays || ShortIn(rules.ShortageRecoveryDays) > 0, $"{name} must have ended");
        DayEntry<Totals>[] later = [.. days.Where(d => d.Day > started && Missing(d, need) > 0)];
        long least = facts.ShortDays + later.Length;
        long missing = checked(facts.Missing + later.Sum(d => Missing(d, need)));
        // Days between the start and the oldest one kept are known only by their number.
        ulong unknown = days[0].Day > started + 1 ? days[0].Day - started - 1 : 0;
        Require(gap.FirstDay == facts.FirstDay && (unknown == 0
            ? (gap.ShortDays, gap.Missing) == (least, missing)
            : gap.ShortDays >= least && gap.Missing - missing >= gap.ShortDays - least && (ulong)(gap.ShortDays - least) <= unknown),
            $"{name} does not match the days since it began");

        int ShortIn(int count) => days.TakeLast(count).Count(d => Missing(d, need) > 0);
    }

    private static long Missing(DayEntry<Totals> day, string need) =>
        need == SubsistenceEvents.Food ? day.Totals.FoodMissingMilli : day.Totals.FuelMissingGrams;

    /// <summary>Rain of the spring before a tick in summer.</summary>
    private int SpringRainBefore(ulong tick) => definitions.WeatherAt(records.Seed, SimulationCalendar.SeasonStart(tick) - 1).RainPercent;

    private long Ripe(int cell, int sownM2, int tendedM2, int rain) => CropYield.Ripe(sownM2, tendedM2,
        records.Terrain.Cells[cell].FertilityPpm, CropYield.IsReliable(records.Terrain, cell), rain, _catalogue.Crop);

    private (int, int) PlaceOf(int cell) => (cell % records.Terrain.WidthCells, cell / records.Terrain.WidthCells);

    private static void Require(bool valid, string problem)
    {
        if (!valid)
        {
            throw new JsonException(problem);
        }
    }
}
