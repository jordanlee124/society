using System.Collections.Concurrent;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Loading and refusing food, fuel, fields and accounts, from "Saved records" in docs/subsistence.md.</summary>
public class SubsistenceSaveTests
{
    private const string Home = "settlements.households[0].";
    private const string Field = "environment.fields[0].";
    private const string NotForCrops = "is not on land for a crop";
    private const string NoRenewal = "{\"fishRenewalGrams\":0,\"forageRenewalGrams\":0,\"forageRetiredGrams\":0,\"timberGrowthGrams\":0}";

    private static readonly ConcurrentDictionary<string, WorldState> Worlds = new();

    /// <summary>The states that the refusals below edit. Each must load as it is, or a refusal would prove nothing.</summary>
    [Theory]
    [InlineData("fishing")]
    [InlineData("eaten")]
    [InlineData("calm")]
    [InlineData("hungry")]
    [InlineData("sowing")]
    [InlineData("growing")]
    [InlineData("cutting")]
    [InlineData("reaped")]
    [InlineData("autumn")]
    [InlineData("over")]
    [InlineData("full")]
    [InlineData("fresh")]
    [InlineData("two-fields")]
    [InlineData("claiming")]
    [InlineData("episode")]
    [InlineData("recovered")]
    [InlineData("third-year")]
    [InlineData("plain")]
    public void UneditedStatesLoad(string name)
    {
        WorldState world = World(name);
        string text = FoundingMaps.Text(world);
        Assert.Equal(text, FoundingMaps.Text(SaveFiles.Load(SavedText.Pack(text), world.Definitions)));
    }

    // "fishing" is 10:00 on day 1 with 1,330 g of fish on the way home and wood being cut with the only tool.
    [Theory]
    [InlineData("transport.walkers[0].cargo.fish", "+1", "but should have")]
    [InlineData("transport.walkers[0].cargo.fish", "-1", "but should have")]
    [InlineData("transport.walkers[0].cargo.fish", "0", "but should have")]
    [InlineData("transport.walkers[0].cargo.grain", "1", "but should have")] // Nobody fishes grain.
    [InlineData("transport.walkers[0].cargo.fish", "-1331", "cannot be negative")]
    [InlineData("transport.walkers[0].tool", "true", "has no use for a tool")] // Fishing never takes one.
    [InlineData("transport.walkers[0].plannedUnits", "+1", "cannot do")]
    [InlineData("transport.walkers[0].workRemainingSeconds", "1", "but should have")]
    [InlineData("transport.walkers[0].activity", "\"forage\"", "cannot do")]
    [InlineData("transport.walkers[1].tool", "false", "cannot do")] // 20 kg take 24,000 s by hand.
    [InlineData("transport.walkers[1].cargo.firewood", "+1", "but should have")]
    [InlineData("transport.walkers[1].cargo.tools", "1", "but should have")]
    [InlineData("transport.walkers[1].workRemainingSeconds", "-1", "but should have")]
    [InlineData("transport.walkers[1].workRemainingSeconds", "+1", "but should have")]
    [InlineData("transport.walkers[1].plannedUnits", "20001", "cannot plan")] // More than one person carries.
    // Land.
    [InlineData("environment.sites[0].fishGrams", "90001", "holds more than it can")]
    [InlineData("environment.sites[0].fishGrams", "-1", "the fish taken, left and renewed do not add up")]
    [InlineData("environment.sites[0].timberGrams", "1", "holds more than it can")]
    [InlineData("environment.sites[0]", "{\"cell\":1,\"fishGrams\":90000,\"forageGrams\":48000,\"timberGrams\":0}", "is full and must be left out")] // Full sites are left out.
    [InlineData("environment.sites[0].cell", "0", "holds more than it can")] // Nothing is gathered on the lake.
    [InlineData("environment.sites[0].cell", "5", "is repeated, out of order or off the map")]
    [InlineData("environment.sites[1].timberGrams", "100000001", "holds more than it can")]
    [InlineData("environment.sites[1].forageGrams", "48001", "holds more than it can")]
    // Weather.
    [InlineData("environment.weather.rainPercent", "+1", "the weather at tick")]
    [InlineData("environment.weather.rainPercent", "151", "the weather at tick")]
    [InlineData("environment.weather.startTick", "2160", "the weather at tick")]
    [InlineData("environment.weather.startTick", "1", "the weather at tick")]
    // Today's counters.
    [InlineData(Home + "days[0].totals.labourSeconds", "+1", "counters that today's trips do not explain")]
    [InlineData(Home + "days[0].totals.travelSeconds", "+1", "counters that today's trips do not explain")]
    [InlineData(Home + "days[0].totals.extracted.fish", "+1", "the fish taken, left and renewed do not add up")]
    [InlineData(Home + "days[0].totals.extracted.firewood", "-1", "the timber felled")]
    [InlineData(Home + "days[0].totals.seedGrams", "15", "counters that today's trips do not explain")]
    [InlineData(Home + "days[0].totals.foodDueMilli", "3200", "counters that today's trips do not explain")] // Meals are at midnight.
    [InlineData(Home + "days[0].totals.foodMissingMilli", "-1", "cannot be negative")]
    [InlineData(Home + "days[0].totals.extracted.grain", "1", "holds a good that it cannot have")]
    [InlineData("environment.days[0].totals.forageRetiredGrams", "1", "the land changed in a way")]
    public void ABrokenWorkingDayIsRefused(string path, string? value, string because) => Refused("fishing", because, (path, value));

    // "cutting" is 09:00 on 1 July, with 99 of 100 m² cut and both shortages open.
    [Theory]
    [InlineData(Field + "ripeGrams", "+1", "ripe after")]
    [InlineData(Field + "springRainPercent", "99", "ripe after")]
    [InlineData(Field + "springRainPercent", "null", "ripe after")]
    [InlineData(Field + "sownM2", "+1", "ripe after")]
    [InlineData(Field + "sownM2", "3001", "has impossible areas")]
    [InlineData(Field + "tendedM2", "101", "has impossible areas")]
    [InlineData(Field + "cutM2", "-1", "cannot cut")]
    [InlineData(Field + "storedGrams", "+1", "which does not leave")]
    [InlineData(Field + "storedGrams", "-9505", "cannot be negative")]
    [InlineData(Field + "lossRemainder", "1000000", "has a whole gram left to lose")]
    [InlineData(Field + "lossRemainder", "-1", "cannot be negative")]
    [InlineData(Field + "householdId", "2", "works on a field that is not its own")]
    [InlineData("environment.fields[0]", null, "works on a field that is not its own")]
    [InlineData("transport.walkers[0].cargo.grain", "9504", "but should have")] // It lies at the field until the last square metre.
    [InlineData("transport.walkers[0].plannedUnits", "101", "cannot do")]
    [InlineData(Home + "lossRemainder", "1000000", "has a whole gram left to lose")]
    [InlineData(Home + "lossRemainder", "-460001", "cannot be negative")]
    [InlineData(Home + "stock.grain", "-1", "cannot be negative")]
    // Accounts. Days 93 to 182 are closed.
    [InlineData(Home + "days[0]", null, "expected days")]
    [InlineData(Home + "days[5]", null, "expected days")]
    [InlineData(Home + "days[90]", null, "expected days")]
    [InlineData(Home + "days[3].day", "+1", "expected day ")]
    [InlineData(Home + "days[3].totals.foodMissingMilli", "3201", "more is missing than was due")]
    [InlineData(Home + "days[90].totals.cutGrams", "+1", "counters that today's trips do not explain")]
    [InlineData(Home + "months[0]", null, "the months do not follow from the closed days")]
    [InlineData(Home + "months[1]", null, "the months do not follow from the closed days")]
    [InlineData(Home + "months[3]", null, "the months do not follow from the closed days")]
    [InlineData(Home + "months[3].month", "5", "the months do not follow from the closed days")]
    [InlineData(Home + "months[0].year", "2", "the months do not follow from the closed days")]
    [InlineData(Home + "older.foodDueMilli", "1", "there is nothing older yet")]
    [InlineData("environment.days[0]", null, "expected days")]
    [InlineData("environment.months[2]", null, "the months do not follow from the closed days")]
    [InlineData("environment.older.fishRenewalGrams", "1", "there is nothing older yet")]
    // Shortages. The window since day 153 demands both.
    [InlineData(Home + "foodGap", "null", "does not match its start in history")]
    [InlineData(Home + "fuelGap", "null", "does not match its start in history")]
    [InlineData(Home + "foodGap.startEventId", "2", "does not match its start in history")]
    [InlineData(Home + "foodGap.startEventId", "4", "does not match its start in history")]
    [InlineData(Home + "foodGap.firstDay", "+1", "does not match the days since it began")]
    [InlineData(Home + "foodGap.shortDays", "3", "does not match the days since it began")]
    [InlineData(Home + "foodGap.missing", "8499", "does not match the days since it began")]
    [InlineData(Home + "fuelGap.shortDays", "0", "does not match the days since it began")]
    [InlineData(Home + "fuelGap.missing", "-1586000", "cannot be negative")]
    public void ABrokenHarvestIsRefused(string path, string? value, string because) => Refused("cutting", because, (path, value));

    [Theory]
    // Seed on its way. 2,000 s are behind the walker, and 22 m² are sown.
    [InlineData("sowing", "transport.walkers[0].cargo.grain", "+15", "but should have")]
    [InlineData("sowing", "transport.walkers[0].cargo.grain", "-15", "but should have")]
    [InlineData("sowing", Field + "sownM2", "+1", "the land changed in a way")]
    [InlineData("sowing", Home + "days[90].totals.seedGrams", "+15", "counters that today's trips do not explain")]
    // Before July a crop has neither a yield nor its rain.
    [InlineData("growing", Field + "ripeGrams", "9600", "ripe after")]
    [InlineData("growing", Field + "springRainPercent", "100", "ripe after")]
    [InlineData("growing", Field + "tendedM2", "1", "is tended too early")] // May is too early to tend.
    [InlineData("growing", Field + "cutM2", "1", "is cut too early")]
    [InlineData("growing", "environment.sites", "[{\"cell\":3,\"fishGrams\":0,\"forageGrams\":48000,\"timberGrams\":0}]", "holds more than it can")]
    // Forest, the camp itself, open water, soil that is too poor, and a cell off the map. Nobody is out at midnight.
    [InlineData("growing", Field + "cell", "4", NotForCrops)]
    [InlineData("growing", Field + "cell", "2", NotForCrops)]
    [InlineData("growing", Field + "cell", "0", NotForCrops)]
    [InlineData("growing", Field + "cell", "1", NotForCrops)]
    [InlineData("growing", Field + "cell", "5", "off the map")]
    [InlineData("growing", Field + "householdId", "2", "has no owner")]
    [InlineData("reaped", Field + "cutM2", "101", "has impossible areas")]
    [InlineData("eaten", "environment.sites[1].cell", "1", "is repeated, out of order")]
    // A missed meal follows from what was eaten. These two were full, with 2,000 milli-rations of fish and 1,200 of grain.
    [InlineData("calm", Home + "days[0].totals.foodMissingMilli", "3200", "did not miss that on day 1")]
    [InlineData("calm", Home + "days[1].totals.foodMissingMilli", "3200", "did not miss that on day 2")]
    [InlineData("calm", Home + "days[0].totals.foodMissingMilli", "1", "did not miss that on day 1")]
    [InlineData("hungry", Home + "days[69].totals.foodMissingMilli", "-1", "did not miss that on day 70")]
    // After October nothing is left standing.
    [InlineData("autumn", Field + "sownM2", "100", "cannot be sown in month")]
    [InlineData("autumn", Field + "springRainPercent", "100", "ripe after")]
    [InlineData("autumn", Field + "ripeGrams", "9600", "ripe after")]
    // Deliveries of fresh food.
    [InlineData("fresh", Home + "lots[0].grams", "+1", "fresh food that its lots do not explain")]
    [InlineData("fresh", Home + "stock.fish", "-1", "fresh food that its lots do not explain")]
    [InlineData("fresh", Home + "lots[0]", "{\"day\":1,\"good\":\"fish\",\"grams\":0}", "has a lot of")]
    [InlineData("fresh", Home + "lots[0].day", "0", "has a lot of")]
    [InlineData("fresh", Home + "lots[0].day", "3", "has a lot of")] // Tomorrow.
    [InlineData("fresh", Home + "lots[0].good", "\"grain\"", "has a lot of")]
    [InlineData("fresh", Home + "lots[0].good", "\"bread\"", "unknown key")]
    [InlineData("fresh", Home + "lots", "[{\"day\":1,\"good\":\"fish\",\"grams\":200},{\"day\":1,\"good\":\"fish\",\"grams\":15000}]", "has lots out of order")]
    [InlineData("fresh", Home + "lots", "[]", "fresh food that its lots do not explain")]
    // Shortages that the record does not support, or that ended long ago.
    [InlineData("calm", Home + "foodGap", "{\"firstDay\":1,\"missing\":1,\"shortDays\":3,\"startEventId\":1}", "does not match its start in history")]
    [InlineData("calm", Home + "fuelGap", "{\"firstDay\":4,\"missing\":4000,\"shortDays\":1,\"startEventId\":1}", "does not match its start in history")]
    [InlineData("hungry", Home + "foodGap", "null", "does not match its start in history")]
    [InlineData("hungry", Home + "foodGap.missing", "+1", "does not match the days since it began")] // All of its days survive, so the sum is known.
    [InlineData("hungry", Home + "foodGap.shortDays", "+1", "does not match the days since it began")]
    [InlineData("recovered", Home + "fuelGap", "{\"firstDay\":1,\"missing\":5100,\"shortDays\":51,\"startEventId\":2}", "does not match its start in history")]
    [InlineData("episode", Home + "fuelGap.shortDays", "47", "does not match the days since it began")] // 3 at the start and 45 in the kept days after it.
    [InlineData("episode", Home + "fuelGap.missing", "-5000", "does not match the days since it began")]
    // Older tiers. Day 821 is the first to push a month out.
    [InlineData("third-year", Home + "months[0]", null, "the months do not follow from the closed days")]
    [InlineData("third-year", Home + "months[23]", null, "the months do not follow from the closed days")]
    [InlineData("third-year", Home + "months[0].month", "1", "the months do not follow from the closed days")]
    // A region without a camp keeps the same calendar.
    [InlineData("plain", "environment.days[0]", null, "expected days")]
    [InlineData("plain", "environment.days[2].day", "+1", "expected day ")]
    [InlineData("plain", "environment.weather.startTick", "2160", "the weather at tick")]
    [InlineData("plain", "environment.months", "[{\"month\":1,\"totals\":" + NoRenewal + ",\"year\":1}]", "the months do not follow from the closed days")]
    public void OneBrokenRuleIsRefused(string world, string path, string? value, string because) => Refused(world, because, (path, value));

    [Fact]
    public void AMonthCannotAppearBeforeItsDaysAreOld()
    {
        string day = SavedText.Part(World("eaten"), Home + "days[0].totals");
        Refused("eaten", "the months do not follow", (Home + "months", "[{\"month\":1,\"totals\":" + day + ",\"year\":1}]"));
        string first = SavedText.Part(World("eaten"), Home + "days[0]");
        string second = SavedText.Part(World("eaten"), Home + "days[1]");
        Refused("eaten", "expected days", (Home + "days", $"[{first},{first},{second}]"));
        Refused("eaten", "expected days", (Home + "days", $"[{first},{second},{second.Replace("\"day\":2", "\"day\":3")}]"));
    }

    [Fact]
    public void HistoryCannotLoseOrInventAShortageWhileItsDaysAreKept()
    {
        // Short on days 1 to 3 and full ever since, so the episode began at tick 72 and ended with day 33.
        WorldState over = World("over");
        Assert.Equal([(72UL, SubsistenceEvents.ShortageStarted), (792UL, SubsistenceEvents.ShortageEnded)], over.Events.Skip(1).Select(e => (e.Tick, e.Kind)));
        Refused("over", "lacks or invents a fuel shortage", ("history.events[2]", null), ("history.events[1]", null), ("core.nextIds.event", "2"));

        // The same camp was never short here. Its opening event keeps its own facts.
        string events = SavedText.Part(over, "history.events");
        Refused("full", "does not match the days before it", ("history.events", events), ("core.nextIds.event", "4"));
        // A day later its three short days still lie in the window, but it should have begun already.
        Refused("over", "lacks or invents a fuel shortage", ("history.events[1].tick", "96"), ("history.events[2].tick", "816"));
    }

    [Fact]
    public void AnEpisodeOlderThanTheDailyAccountsStillFollowsFromTheWindow()
    {
        // Without its start, the food shortage of the worked camp would leave its latest days unexplained.
        Refused("cutting", "the food shortage of household 1 must be open", (Home + "foodGap", "null"),
            ("history.events[3].id", "3"), ("history.events[2]", null), ("core.nextIds.event", "4"));
        // Without its end, the long one would still be open after 30 full days.
        Refused("recovered", "the fuel shortage of household 1 must have ended",
            (Home + "fuelGap", "{\"firstDay\":1,\"missing\":5100,\"shortDays\":51,\"startEventId\":2}"),
            ("history.events[2]", null), ("core.nextIds.event", "3"));
    }

    [Fact]
    public void AHouseholdHasOneField()
    {
        // Households 1 and 2 each sowed a field on the same day.
        Assert.Equal([1UL, 2], World("two-fields").Environment.Fields.Select(f => f.HouseholdId));
        Refused("two-fields", "household 1 has two fields", ("environment.fields[1].householdId", "1"));
        string one = SavedText.Part(World("two-fields"), "environment.fields[0]");
        string two = SavedText.Part(World("two-fields"), "environment.fields[1]");
        Refused("two-fields", "is repeated, out of order", ("environment.fields", $"[{two},{one}]"));
        Refused("two-fields", "is repeated, out of order", ("environment.fields[1].cell", $"{WalkMaps.Camp + 1}"));
        // Each worker on the other's field.
        Refused("claiming", "works on a field that is not its own", ("environment.fields[0].householdId", "2"), ("environment.fields[1].householdId", "1"));
    }

    [Fact]
    public void AToolIsOnlyInOnePairOfHands()
    {
        // The sower was given the tool. The woodcutter's plan is right for somebody who also had one.
        WorldState world = World("sowing-and-wood");
        Assert.Equal([(true, 9_000), (false, 6_000)], world.Transport.Walkers.Select(w => (w.Tool, w.PlannedWorkSeconds)));
        Refused("sowing-and-wood", "has more tools out than it owns", ("transport.walkers[1].tool", "true"),
            ("transport.walkers[1].plannedWorkSeconds", "3600"), ("transport.walkers[1].workRemainingSeconds", "3600"));
    }

    [Fact]
    public void WeatherMustComeFromTheSameDefinitions()
    {
        // The dry spring is right for the definitions that drew it and stale for any other.
        WorldSimulation dry = WorkedCamp.Start(WorkedCamp.DrySpring);
        dry.Run(2_200);
        byte[] file = SavedText.Pack(FoundingMaps.Text(dry.World));
        Assert.Equal(50, SaveFiles.Load(file, WorkedCamp.DrySpring).Environment.Weather.RainPercent);
        SavedText.Refused(file, WorkedCamp.Normal, "the weather at tick");
        // Another roster is another catalogue, which is refused before anything in the state is looked at.
        Assert.Equal(SaveErrors.ContentMismatch, Assert.Throws<SaveException>(() => SaveFiles.Load(file)).Code);
    }

    [Fact]
    public void ARefusedHarvestLeavesTheLiveHostAlone()
    {
        using var folder = new TemporaryFolder();
        string path = folder.File("world.society");
        byte[] bad = SavedText.Edited(World("cutting"), (Field + "ripeGrams", "+1"));
        File.WriteAllBytes(path, bad);
        WorldSimulation simulation = WorkedCamp.Start();
        simulation.Run(4_352);
        var host = new WorldHost(simulation);
        IWorldView view = host.Current;
        string before = host.Digest().Root;
        Assert.Equal(SaveErrors.InvalidState, Assert.Throws<SaveException>(() =>
            new SaveSlot(path, world => WalkMaps.With(world, WorkedCamp.Planted), WorkedCamp.Normal).Resume()).Code);
        Assert.Same(view, host.Current);
        Assert.Equal((before, true), (host.Digest().Root, host.IsPaused));
        Assert.Equal(bad, File.ReadAllBytes(path));
        Assert.True(host.TryStep());
        Assert.Equal(FoundingMaps.Text(World("cutting")), FoundingMaps.Text(simulation.World));
    }

    [Fact]
    public void AGeneratedCampLoadsOnItsBusyDays()
    {
        WorldState world = FoundingMaps.Founded(TerrainGenerator.Generate(42, 64, 48, new TerrainSettings()));
        WorldSimulation simulation = WorldSimulation.CreateStandard(world);
        WorldState resumed = SaveFiles.RoundTrip(world);
        foreach (ulong day in new ulong[] { 1, 2, 91, 92, 152, 182, 274 })
        {
            ulong skip = SimulationCalendar.DayStart(day) - world.Tick;
            simulation.Run(skip);
            WorldSimulation.CreateStandard(resumed).Run(skip);
            // With plans made, then at work, late in the day, and after the meal.
            foreach (ulong hours in new ulong[] { 7, 1, 5, 11 })
            {
                simulation.Run(hours);
                WorldSimulation.CreateStandard(resumed).Run(hours);
                resumed = SaveFiles.RoundTrip(resumed);
            }

            Assert.Equal(FoundingMaps.Text(world), FoundingMaps.Text(resumed));
        }
    }

    private static WorldState World(string name) => Worlds.GetOrAdd(name, static key => key switch
    {
        "fishing" => After(WorkedCamp.Start(options: WorkedCamp.SmallCatch), 10),
        "eaten" => After(WorkedCamp.Start(), 24),
        "calm" => After(WorkedCamp.Start(), 96),
        "hungry" => After(WorkedCamp.Start(), 1_752),
        "sowing" => After(WorkedCamp.Start(), 2_168),
        "growing" => After(WorkedCamp.Start(), 3_000),
        "cutting" => After(WorkedCamp.Start(), 4_353),
        "reaped" => After(WorkedCamp.Start(), 4_368),
        "autumn" => After(WorkedCamp.Start(), 6_576),
        "fresh" => After(WorkedCamp.Start(
            new Definitions(StarterCatalogue.OneHousehold(("wild.fishGramsPerHour", "20000")), (_, _, _) => 100),
            WalkMaps.Script(day => day == 1 ? [new WorkOrder(1, Activities.Fish, WorkedCamp.Shore, 20_000)] : [])), 24),
        "sowing-and-wood" => After(WorkedCamp.Start(options: WalkMaps.Script(day => day == WorkedCamp.SowDay
            ? [new WorkOrder(1, Activities.Sow, WorkedCamp.Field, 100), new WorkOrder(2, Activities.Wood, WorkedCamp.Wood, 5_000)] : [])), 2_167),
        "claiming" => After(Farms(), 2_167),
        "two-fields" => After(Farms(), 2_184),
        "episode" => After(ShortDays.Start(ShortDays.Odd), 2_390),
        "recovered" => After(ShortDays.Start(ShortDays.Odd), 3_144),
        "over" => After(ShortDays.Start(ShortDays.On(day => day <= 3)), 40 * 24),
        "full" => After(ShortDays.Start(ShortDays.On(_ => false)), 40 * 24),
        "third-year" => After(ShortDays.Start(ShortDays.On(_ => true)), 821 * 24),
        "plain" => After(WorldSimulation.CreateStandard(new WorldState(7, FoundingMaps.SmallRiver)), 50),
        _ => throw new ArgumentException(key),
    });

    private static WorldSimulation Farms() => WalkMaps.Simulation(WalkMaps.Trail(2), WalkMaps.Script(day => day == WorkedCamp.SowDay
        ? [new WorkOrder(1, Activities.Sow, WalkMaps.Camp + 1, 100), new WorkOrder(5, Activities.Sow, WalkMaps.Camp + 2, 100)] : []));

    private static WorldState After(WorldSimulation simulation, ulong tick)
    {
        simulation.Run(tick);
        return simulation.World;
    }

    private static void Refused(string name, string because, params (string Path, string? Value)[] edits) =>
        SavedText.Refused(SavedText.Edited(World(name), edits), World(name).Definitions, because);
}
