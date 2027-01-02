using System.Collections.Concurrent;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Loading and refusing food, fuel, fields and accounts, from "Saved records" in docs/subsistence.md.</summary>
public class SubsistenceSaveTests
{
    private const string Home = "settlements.households[0].";
    private const string Field = "environment.fields[0].";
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
    [InlineData("autumn")]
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
    [InlineData("transport.walkers[0].cargo.fish", "+1")]
    [InlineData("transport.walkers[0].cargo.fish", "-1")]
    [InlineData("transport.walkers[0].cargo.fish", "0")]
    [InlineData("transport.walkers[0].cargo.grain", "1")] // Nobody fishes grain.
    [InlineData("transport.walkers[0].cargo.fish", "-1331")]
    [InlineData("transport.walkers[0].tool", "true")] // Fishing never takes one.
    [InlineData("transport.walkers[0].plannedUnits", "+1")]
    [InlineData("transport.walkers[0].workRemainingSeconds", "1")]
    [InlineData("transport.walkers[0].activity", "\"forage\"")]
    [InlineData("transport.walkers[1].tool", "false")] // 20 kg take 24,000 s by hand.
    [InlineData("transport.walkers[1].cargo.firewood", "+1")]
    [InlineData("transport.walkers[1].cargo.tools", "1")]
    [InlineData("transport.walkers[1].workRemainingSeconds", "-1")]
    [InlineData("transport.walkers[1].workRemainingSeconds", "+1")]
    [InlineData("transport.walkers[1].plannedUnits", "20001")] // More than one person carries.
    // Land.
    [InlineData("environment.sites[0].fishGrams", "90001")]
    [InlineData("environment.sites[0].fishGrams", "-1")]
    [InlineData("environment.sites[0].timberGrams", "1")]
    [InlineData("environment.sites[0]", "{\"cell\":1,\"fishGrams\":90000,\"forageGrams\":48000,\"timberGrams\":0}")] // Full sites are left out.
    [InlineData("environment.sites[0].cell", "4")]
    [InlineData("environment.sites[0].cell", "0")] // Nothing is gathered on the lake.
    [InlineData("environment.sites[0].cell", "5")]
    [InlineData("environment.sites[1].timberGrams", "100000001")]
    [InlineData("environment.sites[1].forageGrams", "48001")]
    // Weather.
    [InlineData("environment.weather.rainPercent", "+1")]
    [InlineData("environment.weather.rainPercent", "151")]
    [InlineData("environment.weather.startTick", "2160")]
    [InlineData("environment.weather.startTick", "1")]
    // Today's counters.
    [InlineData(Home + "days[0].totals.labourSeconds", "+1")]
    [InlineData(Home + "days[0].totals.travelSeconds", "+1")]
    [InlineData(Home + "days[0].totals.extracted.fish", "+1")]
    [InlineData(Home + "days[0].totals.extracted.firewood", "-1")]
    [InlineData(Home + "days[0].totals.seedGrams", "15")]
    [InlineData(Home + "days[0].totals.foodDueMilli", "3200")] // Meals are at midnight.
    [InlineData(Home + "days[0].totals.foodMissingMilli", "-1")]
    [InlineData(Home + "days[0].totals.extracted.grain", "1")]
    [InlineData("environment.days[0].totals.forageRetiredGrams", "1")]
    public void ABrokenWorkingDayIsRefused(string path, string? value) => Refused("fishing", (path, value));

    // "cutting" is 09:00 on 1 July, with 99 of 100 m² cut and both shortages open.
    [Theory]
    [InlineData(Field + "ripeGrams", "+1")]
    [InlineData(Field + "springRainPercent", "99")]
    [InlineData(Field + "springRainPercent", "null")]
    [InlineData(Field + "sownM2", "+1")]
    [InlineData(Field + "sownM2", "3001")]
    [InlineData(Field + "tendedM2", "101")]
    [InlineData(Field + "cutM2", "101")]
    [InlineData(Field + "cutM2", "-1")]
    [InlineData(Field + "storedGrams", "+1")]
    [InlineData(Field + "storedGrams", "-9505")]
    [InlineData(Field + "lossRemainder", "1000000")]
    [InlineData(Field + "lossRemainder", "-1")]
    [InlineData(Field + "householdId", "2")]
    [InlineData(Field + "cell", "4")]
    [InlineData(Field + "cell", "5")]
    [InlineData("environment.fields[0]", null)]
    [InlineData("transport.walkers[0].cargo.grain", "9504")] // It lies at the field until the last square metre.
    [InlineData("transport.walkers[0].plannedUnits", "101")]
    [InlineData(Home + "lossRemainder", "1000000")]
    [InlineData(Home + "lossRemainder", "-460001")]
    [InlineData(Home + "stock.grain", "-1")]
    // Accounts. Days 93 to 182 are closed.
    [InlineData(Home + "days[0]", null)]
    [InlineData(Home + "days[5]", null)]
    [InlineData(Home + "days[90]", null)]
    [InlineData(Home + "days[3].day", "+1")]
    [InlineData(Home + "days[3].totals.foodMissingMilli", "3201")]
    [InlineData(Home + "days[90].totals.cutGrams", "+1")]
    [InlineData(Home + "months[0]", null)]
    [InlineData(Home + "months[1]", null)]
    [InlineData(Home + "months[3]", null)]
    [InlineData(Home + "months[3].month", "5")]
    [InlineData(Home + "months[0].year", "2")]
    [InlineData(Home + "older.foodDueMilli", "1")]
    [InlineData("environment.days[0]", null)]
    [InlineData("environment.months[2]", null)]
    [InlineData("environment.older.fishRenewalGrams", "1")]
    // Shortages. The window since day 153 demands both.
    [InlineData(Home + "foodGap", "null")]
    [InlineData(Home + "fuelGap", "null")]
    [InlineData(Home + "foodGap.startEventId", "2")]
    [InlineData(Home + "foodGap.startEventId", "4")]
    [InlineData(Home + "foodGap.firstDay", "+1")]
    [InlineData(Home + "foodGap.shortDays", "3")]
    [InlineData(Home + "foodGap.missing", "8499")]
    [InlineData(Home + "fuelGap.shortDays", "0")]
    [InlineData(Home + "fuelGap.missing", "-1586000")]
    public void ABrokenHarvestIsRefused(string path, string? value) => Refused("cutting", (path, value));

    [Theory]
    // Seed on its way. 2,000 s are behind the walker, and 22 m² are sown.
    [InlineData("sowing", "transport.walkers[0].cargo.grain", "+15")]
    [InlineData("sowing", "transport.walkers[0].cargo.grain", "-15")]
    [InlineData("sowing", Field + "sownM2", "+1")]
    [InlineData("sowing", Home + "days[90].totals.seedGrams", "+15")]
    // Before July a crop has neither a yield nor its rain.
    [InlineData("growing", Field + "ripeGrams", "9600")]
    [InlineData("growing", Field + "springRainPercent", "100")]
    [InlineData("growing", Field + "tendedM2", "1")] // May is too early to tend.
    [InlineData("growing", Field + "cutM2", "1")]
    [InlineData("growing", "environment.sites", "[{\"cell\":3,\"fishGrams\":0,\"forageGrams\":48000,\"timberGrams\":0}]")]
    // After October nothing is left standing.
    [InlineData("autumn", Field + "sownM2", "100")]
    [InlineData("autumn", Field + "springRainPercent", "100")]
    [InlineData("autumn", Field + "ripeGrams", "9600")]
    // Deliveries of fresh food.
    [InlineData("fresh", Home + "lots[0].grams", "+1")]
    [InlineData("fresh", Home + "stock.fish", "-1")]
    [InlineData("fresh", Home + "lots[0]", "{\"day\":1,\"good\":\"fish\",\"grams\":0}")]
    [InlineData("fresh", Home + "lots[0].day", "0")]
    [InlineData("fresh", Home + "lots[0].day", "3")] // Tomorrow.
    [InlineData("fresh", Home + "lots[0].good", "\"grain\"")]
    [InlineData("fresh", Home + "lots[0].good", "\"bread\"")]
    [InlineData("fresh", Home + "lots", "[{\"day\":1,\"good\":\"fish\",\"grams\":200},{\"day\":1,\"good\":\"fish\",\"grams\":15000}]")]
    [InlineData("fresh", Home + "lots", "[]")]
    // Shortages that the record does not support, or that ended long ago.
    [InlineData("calm", Home + "foodGap", "{\"firstDay\":1,\"missing\":1,\"shortDays\":3,\"startEventId\":1}")]
    [InlineData("calm", Home + "fuelGap", "{\"firstDay\":4,\"missing\":4000,\"shortDays\":1,\"startEventId\":1}")]
    [InlineData("hungry", Home + "foodGap", "null")]
    [InlineData("hungry", Home + "foodGap.missing", "+1")] // All of its days survive, so the sum is known.
    [InlineData("hungry", Home + "foodGap.shortDays", "+1")]
    [InlineData("recovered", Home + "fuelGap", "{\"firstDay\":1,\"missing\":5100,\"shortDays\":51,\"startEventId\":2}")]
    [InlineData("episode", Home + "fuelGap.shortDays", "47")] // 3 at the start and 45 in the kept days after it.
    [InlineData("episode", Home + "fuelGap.missing", "-5000")]
    // Older tiers. Day 821 is the first to push a month out.
    [InlineData("third-year", Home + "months[0]", null)]
    [InlineData("third-year", Home + "months[23]", null)]
    [InlineData("third-year", Home + "months[0].month", "1")]
    // A region without a camp keeps the same calendar.
    [InlineData("plain", "environment.days[0]", null)]
    [InlineData("plain", "environment.days[2].day", "+1")]
    [InlineData("plain", "environment.weather.startTick", "2160")]
    [InlineData("plain", "environment.months", "[{\"month\":1,\"totals\":" + NoRenewal + ",\"year\":1}]")]
    public void OneBrokenRuleIsRefused(string world, string path, string? value) => Refused(world, (path, value));

    [Fact]
    public void AMonthCannotAppearBeforeItsDaysAreOld()
    {
        string day = SavedText.Part(World("eaten"), Home + "days[0].totals");
        Refused("eaten", (Home + "months", "[{\"month\":1,\"totals\":" + day + ",\"year\":1}]"));
        string first = SavedText.Part(World("eaten"), Home + "days[0]");
        string second = SavedText.Part(World("eaten"), Home + "days[1]");
        Refused("eaten", (Home + "days", $"[{first},{first},{second}]"));
        Refused("eaten", (Home + "days", $"[{first},{second},{second.Replace("\"day\":2", "\"day\":3")}]"));
    }

    [Fact]
    public void AHouseholdHasOneField()
    {
        // Households 1 and 2 each sowed a field on the same day.
        Assert.Equal([1UL, 2], World("two-fields").Environment.Fields.Select(f => f.HouseholdId));
        Refused("two-fields", ("environment.fields[1].householdId", "1"));
        string one = SavedText.Part(World("two-fields"), "environment.fields[0]");
        string two = SavedText.Part(World("two-fields"), "environment.fields[1]");
        Refused("two-fields", ("environment.fields", $"[{two},{one}]"));
        Refused("two-fields", ("environment.fields[1].cell", $"{WalkMaps.Camp + 1}"));
        Refused("two-fields", ("environment.fields[1].cell", $"{WalkMaps.Camp}"));
        // Each worker on the other's field.
        Refused("claiming", ("environment.fields[0].householdId", "2"), ("environment.fields[1].householdId", "1"));
    }

    [Fact]
    public void AToolIsOnlyInOnePairOfHands()
    {
        // The sower was given the tool. The woodcutter's plan is right for somebody who also had one.
        WorldState world = World("sowing-and-wood");
        Assert.Equal([(true, 9_000), (false, 6_000)], world.Transport.Walkers.Select(w => (w.Tool, w.PlannedWorkSeconds)));
        Refused("sowing-and-wood", ("transport.walkers[1].tool", "true"),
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
        SavedText.Refused(file, WorkedCamp.Normal);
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

    private static void Refused(string name, params (string Path, string? Value)[] edits) =>
        SavedText.Refused(SavedText.Edited(World(name), edits), World(name).Definitions);
}
