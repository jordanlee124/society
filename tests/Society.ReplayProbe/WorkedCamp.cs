using System.Collections.Immutable;
using Society.Simulation;

/// <summary>
/// The worked camp of docs/subsistence.md and its variants. One household on five cells does the same few trips in every
/// process. The choice of trips and the weather are fixed here. Everything else is the real simulation.
/// </summary>
internal static class WorkedCamp
{
    public const ulong Seed = 7;
    public const int Shore = 1;
    public const int Camp = 2;
    public const int Field = 3;
    public const int Wood = 4;

    public const ulong SowDay = 91; // 1 April
    public const ulong TendDay = 152; // 1 June
    public const ulong CutDay = 182; // 1 July

    /// <summary>The absolute start of the first spring.</summary>
    private const ulong SpringStart = 2_160;

    public static TerrainMap Map { get; } = Cells([]);

    /// <summary>
    /// The same land with a lasting stream that leaves the field northwards. It makes the field a reliable floodplain,
    /// and the bank convention keeps it out of everybody's way.
    /// </summary>
    public static TerrainMap Floodplain { get; } = Cells([new RiverSegment(35_000, 5_000, 35_000, 0, 100, 5)]);

    public static Definitions Normal { get; } = new(StarterCatalogue.OneHousehold(), (_, _, _) => 100);

    /// <summary>Half the normal rain in the first spring only.</summary>
    public static Definitions DrySpring { get; } = Normal with { Rain = (_, start, _) => start == SpringStart ? 50 : 100 };

    public static Definitions WithoutTools { get; } =
        Normal with { Catalogue = StarterCatalogue.OneHousehold(("founders.stockPerHousehold.tools", "0")) };

    public static SubsistenceOptions Planted { get; } = new((tick, _) => Orders(tick, 3_000, true));

    /// <summary>The first catch is small enough to be over in the third hour.</summary>
    public static SubsistenceOptions SmallCatch { get; } = new((tick, _) => Orders(tick, 1_330, true));

    /// <summary>No sowing, and none of the field work that depends on it.</summary>
    public static SubsistenceOptions Unsown { get; } = new((tick, _) => Orders(tick, 3_000, false), Sowing: false);

    public static WorldSimulation Start(Definitions? definitions = null, SubsistenceOptions? options = null, TerrainMap? map = null) =>
        new(WorldState.CreateFounders(Seed, map ?? Map, null, definitions ?? Normal), SubsistenceSystems.Create(options ?? Planted));

    private static ImmutableArray<WorkOrder> Orders(ulong tick, long firstCatch, bool farms)
    {
        ulong day = SimulationCalendar.DayAt(tick);
        var orders = ImmutableArray.CreateBuilder<WorkOrder>();
        if (day <= 30)
        {
            orders.Add(new WorkOrder(1, Activities.Fish, Shore, day == 1 ? firstCatch : 3_000));
        }

        if (day == 1)
        {
            orders.Add(new WorkOrder(2, Activities.Wood, Wood, 20_000));
        }

        if (farms && day is SowDay or TendDay or CutDay)
        {
            orders.Add(new WorkOrder(1, day switch { SowDay => Activities.Sow, TendDay => Activities.Tend, _ => Activities.Cut }, Field, 100));
        }

        return orders.ToImmutable();
    }

    private static TerrainMap Cells(RiverSegment[] rivers)
    {
        var grass = new CellView(1_000, 120, 800, 100_000, Biomes.Grass, false);
        return TerrainMap.Create(
            5, 1,
            [
                new CellView(0, 120, 800, 0, Biomes.Lake, true), grass, grass with { FertilityPpm = 1_000_000 },
                grass with { FertilityPpm = 800_000 }, grass with { BiomeKey = Biomes.Forest },
            ],
            rivers);
    }
}

/// <summary>
/// One household that needs 100 g of fuel a day, starts without any and gathers exactly that on chosen days. Every other
/// day is short by 100 g, which gives the shortage examples of docs/subsistence.md through real trips.
/// </summary>
internal static class ShortDays
{
    public static Definitions Definitions { get; } = new(
        StarterCatalogue.OneHousehold(
            ("founders.stockPerHousehold.firewood", "0"), ("founders.stockPerHousehold.grain", "2000000"),
            ("nutrition.fuelGramsPerPerson", "[25, 25, 25, 25]")),
        (_, _, _) => 100);

    public static SubsistenceOptions On(Func<ulong, bool> isShort) => new((tick, _) =>
        isShort(SimulationCalendar.DayAt(tick)) ? [] : [new WorkOrder(2, Activities.Wood, WorkedCamp.Wood, 100)]);

    /// <summary>Odd days from 1 to 101.</summary>
    public static SubsistenceOptions Odd { get; } = On(day => day % 2 == 1 && day <= 101);

    public static WorldSimulation Start(SubsistenceOptions options) => WorkedCamp.Start(Definitions, options);
}
