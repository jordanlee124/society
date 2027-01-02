using System.Collections.Immutable;
using System.Text.Json;

namespace Society.Simulation;

/// <summary>The balance values in <c>data/phase2.json</c>, validated.</summary>
public sealed class Catalogue
{
    /// <summary>Parts of food in a ration. Every kind of food divides it exactly, so mixed meals need no fractions.</summary>
    public const int PartsPerRation = 12_000;

    private const int SupportedVersion = 3;
    private const int HouseholdSize = 4;
    private const int MinAdultYears = 18;
    private const int MaxAdultYears = 80;
    private const int MaxChildYears = 15;
    private const int MinParentGapYears = 16;
    private const int Ppm = (int)PpmAccrual.Scale;
    private const int SecondsPerHour = 3_600;
    private const int SecondsPerDay = 24 * SecondsPerHour;
    private const int CellM2 = 10_000;
    private const int MaxDays = 3_650;

    // A million tonnes. Keeps sums over a whole map and over the years within 64 bits.
    private const long MaxGrams = 1_000_000_000_000;

    private static readonly Lazy<Catalogue> Embedded = new(LoadEmbedded);

    private Catalogue(
        int version, ImmutableArray<FounderAges> founders, Stock stockPerHousehold, CropRules crop, NutritionRules nutrition,
        RecordRules records, SiteRules site, WalkingRules walking, WeatherRules weather, WildRules wild, WorkRules work)
    {
        Version = version;
        Founders = founders;
        StockPerHousehold = stockPerHousehold;
        Crop = crop;
        Nutrition = nutrition;
        Records = records;
        Site = site;
        Walking = walking;
        Weather = weather;
        Wild = wild;
        Work = work;
        Digest = CanonicalWriter.Digest(Encode());
    }

    /// <summary>The definitions embedded in this assembly, read and validated once.</summary>
    public static Catalogue Current => Embedded.Value;

    public int Version { get; }

    /// <summary>SHA-256 of the canonical form, so that whitespace and key order do not matter.</summary>
    public string Digest { get; }

    public ImmutableArray<FounderAges> Founders { get; }

    /// <summary>Opening quantity of each of <see cref="Goods.All"/> for every household.</summary>
    public Stock StockPerHousehold { get; }

    public CropRules Crop { get; }

    public NutritionRules Nutrition { get; }

    public RecordRules Records { get; }

    public SiteRules Site { get; }

    public WalkingRules Walking { get; }

    public WeatherRules Weather { get; }

    public WildRules Wild { get; }

    public WorkRules Work { get; }

    /// <exception cref="FormatException">A field is missing, extra, repeated, of the wrong type or out of range.</exception>
    public static Catalogue Parse(ReadOnlySpan<byte> utf8Json)
    {
        var root = new Section(ReadDocument(utf8Json), "", "crop", "founders", "nutrition", "records", "site", "version",
            "walking", "weather", "wild", "work");
        int version = root.Int("version", SupportedVersion, SupportedVersion);

        Section founders = root.Child("founders", "agesYears", "stockPerHousehold");
        ImmutableArray<FounderAges> ages = Ages(founders["agesYears"], "founders.agesYears");

        // Capping each quantity here means the whole camp's total always fits.
        Section stock = founders.Child("stockPerHousehold", [.. Goods.All]);
        Stock stockPerHousehold = Goods.All.Aggregate(
            Stock.Empty, (sum, good) => sum.With(good, stock.Long(good, 0, long.MaxValue / ages.Length)));

        RecordRules records = RecordsOf(root);
        NutritionRules nutrition = NutritionOf(root, records);
        Int128 opening = (Int128)stockPerHousehold.Grain * (PartsPerRation / nutrition.GrainGramsPerRation)
            + (Int128)stockPerHousehold.Fish * (PartsPerRation / nutrition.FishGramsPerRation)
            + (Int128)stockPerHousehold.ForagedFood * (PartsPerRation / nutrition.ForageGramsPerRation);
        if (opening * ages.Length > long.MaxValue / 2)
        {
            throw Invalid(stock.Path, "holds more food than a meal can be counted from");
        }

        WeatherRules weather = WeatherOf(root);
        WorkRules work = WorkOf(root, nutrition);
        return new Catalogue(
            version, ages, stockPerHousehold, CropOf(root, weather, work), nutrition, records, SiteOf(root), WalkingOf(root),
            weather, WildOf(root), work);
    }

    private static CropRules CropOf(Section root, WeatherRules weather, WorkRules work)
    {
        Section crop = root.Child(
            "crop", "closeMonth", "cutMonth", "cutSecondsPerM2", "maxAreaM2", "maxRainCreditPercent", "maxSlopeExclusivePpm",
            "minFertilityPpm", "normalGramsPerM2", "preferredWalkSeconds", "seedGramsPerM2", "sowMonth", "sowSecondsPerM2",
            "tendMonth", "tendSecondsPerM2", "untendedPpm");
        // Sowing and tending are spring work. The yield is fixed when summer starts and lost when autumn does.
        int sow = crop.Int("sowMonth", 4, 5);
        int tend = crop.Int("tendMonth", sow + 1, 6);
        int area = crop.Int("maxAreaM2", 1, CellM2);
        int credit = crop.Int("maxRainCreditPercent", 100, weather.MaxRainPercent);
        return new CropRules(
            sow, tend, crop.Int("cutMonth", 7, 9), crop.Int("closeMonth", 10, 10), area,
            crop.Int("minFertilityPpm", 0, Ppm), crop.Int("maxSlopeExclusivePpm", 0, Ppm),
            crop.Int("preferredWalkSeconds", 1, SecondsPerDay), crop.Long("seedGramsPerM2", 1, work.LoadGrams),
            // The best harvest has to fit, and so do the parts of food in it.
            crop.Long("normalGramsPerM2", 1, Math.Min(MaxGrams, long.MaxValue / PartsPerRation / ((long)area * credit))),
            crop.Int("sowSecondsPerM2", 1, SecondsPerDay), crop.Int("tendSecondsPerM2", 1, SecondsPerDay),
            crop.Int("cutSecondsPerM2", 1, SecondsPerDay), credit, crop.Int("untendedPpm", 0, Ppm));
    }

    private static NutritionRules NutritionOf(Section root, RecordRules records)
    {
        const int AdultMilliRations = 1_000;
        Section nutrition = root.Child(
            "nutrition", "adultDailyMilliRations", "fishGramsPerRation", "forageGramsPerRation", "freshMeals",
            "fuelGramsPerPerson", "grainGramsPerRation", "grainLossPpmPerMonth", "olderChildMilliRations",
            "olderChildUnderYears", "seedReleaseAfterMisses", "smallChildMilliRations", "smallChildUnderYears");
        int adult = nutrition.Int("adultDailyMilliRations", AdultMilliRations, AdultMilliRations);
        int smallYears = nutrition.Int("smallChildUnderYears", 1, MaxAdultYears);
        int smallMilli = nutrition.Int("smallChildMilliRations", 1, adult - 2);
        return new NutritionRules(
            adult, GramsPerRation("grainGramsPerRation"), GramsPerRation("fishGramsPerRation"),
            GramsPerRation("forageGramsPerRation"), smallYears, smallMilli,
            nutrition.Int("olderChildUnderYears", smallYears + 1, MaxAdultYears + 1),
            nutrition.Int("olderChildMilliRations", smallMilli + 1, adult - 1), nutrition.Int("freshMeals", 1, MaxDays),
            nutrition.Longs("fuelGramsPerPerson", 1, MaxGrams), nutrition.Int("grainLossPpmPerMonth", 0, Ppm),
            nutrition.Int("seedReleaseAfterMisses", 1, records.Days));

        long GramsPerRation(string key)
        {
            long grams = nutrition.Long(key, 1, PartsPerRation);
            return PartsPerRation % grams == 0
                ? grams
                : throw Invalid($"{nutrition.Path}.{key}", $"must divide {PartsPerRation} exactly but is {grams}");
        }
    }

    private static RecordRules RecordsOf(Section root)
    {
        Section records = root.Child(
            "records", "days", "months", "shortageRecoveryDays", "shortageStartDays", "shortageWindowDays");
        int days = records.Int("days", 1, MaxDays);
        int recovery = records.Int("shortageRecoveryDays", 1, days);
        int window = records.Int("shortageWindowDays", 1, recovery);
        return new RecordRules(
            days, records.Int("months", 1, MaxDays), records.Int("shortageStartDays", 1, window), window, recovery);
    }

    private static SiteRules SiteOf(Section root)
    {
        Section site = root.Child("site", "woodFullCreditCm", "woodReachCm", "woodWeightPercent");
        long fullCredit = site.Long("woodFullCreditCm", 0, long.MaxValue - 1);
        return new SiteRules(
            fullCredit, site.Long("woodReachCm", fullCredit + 1, long.MaxValue), site.Int("woodWeightPercent", 0, 100));
    }

    private static WalkingRules WalkingOf(Section root)
    {
        const int MaxWear = 1_000_000;
        Section walking = root.Child(
            "walking", "adultYears", "dailySeconds", "endHour", "fordSeconds", "nightlyDecay",
            "pathDiscountPercent", "pathEndsBelow", "pathStartsAt", "startHour", "wearCap");
        // Midnight clears the day's trips, so nobody can be sent then.
        int start = walking.Int("startHour", 1, 23);
        int end = walking.Int("endHour", start + 1, 24);
        int daily = walking.Int("dailySeconds", 1, (end - start) * SecondsPerHour);
        int cap = walking.Int("wearCap", 1, MaxWear);
        int starts = walking.Int("pathStartsAt", 1, cap);
        return new WalkingRules(
            walking.Int("adultYears", 1, MaxAdultYears), start, end, daily, walking.Int("fordSeconds", 0, SecondsPerDay),
            walking.Int("pathDiscountPercent", 0, 99), cap, starts, walking.Int("pathEndsBelow", 1, starts),
            walking.Int("nightlyDecay", 1, MaxWear));
    }

    private static WeatherRules WeatherOf(Section root)
    {
        const int MaxRain = 1_000;
        const int MaxOffsetDeciC = 1_000;
        Section weather = root.Child(
            "weather", "maxRainPercent", "minRainPercent", "normalRainPercent", "temperatureOffsetsDeciC");
        ImmutableArray<int> shares = weather.Ints("normalRainPercent", 0, 100);
        return shares.Sum() == 100
            ? new WeatherRules(
                weather.Int("minRainPercent", 0, 100), weather.Int("maxRainPercent", 100, MaxRain), shares,
                weather.Ints("temperatureOffsetsDeciC", -MaxOffsetDeciC, MaxOffsetDeciC))
            : throw Invalid($"{weather.Path}.normalRainPercent", $"must add up to 100 but adds up to {shares.Sum()}");
    }

    private static WildRules WildOf(Section root)
    {
        Section wild = root.Child(
            "wild", "fishGramsPerHour", "fishGramsPerSeason", "forageGramsPerHour", "forageGramsPerSeason", "riverMeanLps",
            "woodCapacityGrams", "woodGramsPerHour", "woodRegrowthGramsPerSeason");
        return new WildRules(
            wild.Long("fishGramsPerSeason", 1, MaxGrams), wild.Long("fishGramsPerHour", 1, MaxGrams),
            wild.Long("forageGramsPerSeason", 1, MaxGrams), wild.Longs("forageGramsPerHour", 1, MaxGrams),
            wild.Int("riverMeanLps", 1, int.MaxValue), wild.Long("woodCapacityGrams", 1, MaxGrams),
            wild.Long("woodGramsPerHour", 1, MaxGrams), wild.Long("woodRegrowthGramsPerSeason", 0, MaxGrams));
    }

    private static WorkRules WorkOf(Section root, NutritionRules nutrition)
    {
        Section work = root.Child(
            "work", "foodBufferDays", "freshBufferDays", "fuelBufferDays", "haulGramsPerHour", "loadGrams", "withoutToolPpm");
        return new WorkRules(
            work.Int("foodBufferDays", 1, MaxDays), work.Int("freshBufferDays", 1, nutrition.FreshMeals),
            work.Int("fuelBufferDays", 1, MaxDays), work.Long("haulGramsPerHour", 1, MaxGrams),
            work.Long("loadGrams", 1, MaxGrams), work.Int("withoutToolPpm", 1, Ppm));
    }

    private static Catalogue LoadEmbedded()
    {
        using Stream stream = typeof(Catalogue).Assembly.GetManifestResourceStream("phase2.json")
            ?? throw new InvalidOperationException("The assembly has no embedded phase2.json.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return Parse(bytes.ToArray());
    }

    private static ImmutableArray<FounderAges> Ages(object value, string path)
    {
        List<object> rows = Items(value, path);
        if (rows.Count == 0)
        {
            throw Invalid(path, "needs at least one household");
        }

        var households = ImmutableArray.CreateBuilder<FounderAges>(rows.Count);
        for (int row = 0; row < rows.Count; row++)
        {
            string rowPath = $"{path}[{row}]";
            List<object> ages = Items(rows[row], rowPath);
            if (ages.Count != HouseholdSize)
            {
                throw Invalid(rowPath, $"needs {HouseholdSize} ages but has {ages.Count}");
            }

            int older = Age(2, 0, MaxChildYears);
            var household = new FounderAges(
                Age(0, MinAdultYears, MaxAdultYears), Age(1, MinAdultYears, MaxAdultYears), older, Age(3, 0, MaxChildYears));
            if (household.YoungerChild >= older)
            {
                throw Invalid($"{rowPath}[3]", $"must be below the older child's {older} years");
            }

            // Birthdays fall on different days, so a gap in whole years alone can be up to a year too generous.
            for (int parent = 0; parent < 2; parent++)
            {
                for (int child = 2; child < HouseholdSize; child++)
                {
                    if (EntryHours(parent) - EntryHours(child) < MinParentGapYears * Person.HoursPerYear)
                    {
                        throw Invalid(
                            $"{rowPath}[{parent}]",
                            $"must be {MinParentGapYears} full years above {rowPath}[{child}] once birthdays are counted");
                    }
                }
            }

            households.Add(household);

            int Age(int column, int min, int max) => (int)Integer(ages[column], $"{rowPath}[{column}]", min, max);

            // Founders are the first people in a world, so their IDs follow from their place in the roster.
            long EntryHours(int column) =>
                FounderRoster.AgeAtEntryHours((int)(long)ages[column], (ulong)((long)row * HouseholdSize + column + 1));
        }

        return households.MoveToImmutable();
    }

    private byte[] Encode()
    {
        CanonicalWriter writer = new CanonicalWriter().BeginObject();

        writer.Key("crop").BeginObject();
        Number("closeMonth", Crop.CloseMonth);
        Number("cutMonth", Crop.CutMonth);
        Number("cutSecondsPerM2", Crop.CutSecondsPerM2);
        Number("maxAreaM2", Crop.MaxAreaM2);
        Number("maxRainCreditPercent", Crop.MaxRainCreditPercent);
        Number("maxSlopeExclusivePpm", Crop.MaxSlopeExclusivePpm);
        Number("minFertilityPpm", Crop.MinFertilityPpm);
        Number("normalGramsPerM2", Crop.NormalGramsPerM2);
        Number("preferredWalkSeconds", Crop.PreferredWalkSeconds);
        Number("seedGramsPerM2", Crop.SeedGramsPerM2);
        Number("sowMonth", Crop.SowMonth);
        Number("sowSecondsPerM2", Crop.SowSecondsPerM2);
        Number("tendMonth", Crop.TendMonth);
        Number("tendSecondsPerM2", Crop.TendSecondsPerM2);
        Number("untendedPpm", Crop.UntendedPpm);
        writer.EndObject();

        writer.Key("founders").BeginObject().Key("agesYears").BeginArray();
        foreach (FounderAges ages in Founders)
        {
            writer.BeginArray()
                .Number((long)ages.Mother).Number((long)ages.Father)
                .Number((long)ages.OlderChild).Number((long)ages.YoungerChild)
                .EndArray();
        }

        writer.EndArray().Key("stockPerHousehold").BeginObject();
        foreach (var (good, quantity) in StockPerHousehold)
        {
            Number(good, quantity);
        }

        writer.EndObject().EndObject();

        writer.Key("nutrition").BeginObject();
        Number("adultDailyMilliRations", Nutrition.AdultDailyMilliRations);
        Number("fishGramsPerRation", Nutrition.FishGramsPerRation);
        Number("forageGramsPerRation", Nutrition.ForageGramsPerRation);
        Number("freshMeals", Nutrition.FreshMeals);
        Numbers("fuelGramsPerPerson", Nutrition.FuelGramsPerPerson);
        Number("grainGramsPerRation", Nutrition.GrainGramsPerRation);
        Number("grainLossPpmPerMonth", Nutrition.GrainLossPpmPerMonth);
        Number("olderChildMilliRations", Nutrition.OlderChildMilliRations);
        Number("olderChildUnderYears", Nutrition.OlderChildUnderYears);
        Number("seedReleaseAfterMisses", Nutrition.SeedReleaseAfterMisses);
        Number("smallChildMilliRations", Nutrition.SmallChildMilliRations);
        Number("smallChildUnderYears", Nutrition.SmallChildUnderYears);
        writer.EndObject();

        writer.Key("records").BeginObject();
        Number("days", Records.Days);
        Number("months", Records.Months);
        Number("shortageRecoveryDays", Records.ShortageRecoveryDays);
        Number("shortageStartDays", Records.ShortageStartDays);
        Number("shortageWindowDays", Records.ShortageWindowDays);
        writer.EndObject();

        writer.Key("site").BeginObject();
        Number("woodFullCreditCm", Site.WoodFullCreditCm);
        Number("woodReachCm", Site.WoodReachCm);
        Number("woodWeightPercent", Site.WoodWeightPercent);
        writer.EndObject();

        Number("version", Version);

        writer.Key("walking").BeginObject();
        Number("adultYears", Walking.AdultYears);
        Number("dailySeconds", Walking.DailySeconds);
        Number("endHour", Walking.EndHour);
        Number("fordSeconds", Walking.FordSeconds);
        Number("nightlyDecay", Walking.NightlyDecay);
        Number("pathDiscountPercent", Walking.PathDiscountPercent);
        Number("pathEndsBelow", Walking.PathEndsBelow);
        Number("pathStartsAt", Walking.PathStartsAt);
        Number("startHour", Walking.StartHour);
        Number("wearCap", Walking.WearCap);
        writer.EndObject();

        writer.Key("weather").BeginObject();
        Number("maxRainPercent", Weather.MaxRainPercent);
        Number("minRainPercent", Weather.MinRainPercent);
        Numbers("normalRainPercent", Weather.NormalRainPercent.Select(v => (long)v));
        Numbers("temperatureOffsetsDeciC", Weather.TemperatureOffsetsDeciC.Select(v => (long)v));
        writer.EndObject();

        writer.Key("wild").BeginObject();
        Number("fishGramsPerHour", Wild.FishGramsPerHour);
        Number("fishGramsPerSeason", Wild.FishGramsPerSeason);
        Numbers("forageGramsPerHour", Wild.ForageGramsPerHour);
        Number("forageGramsPerSeason", Wild.ForageGramsPerSeason);
        Number("riverMeanLps", Wild.RiverMeanLps);
        Number("woodCapacityGrams", Wild.WoodCapacityGrams);
        Number("woodGramsPerHour", Wild.WoodGramsPerHour);
        Number("woodRegrowthGramsPerSeason", Wild.WoodRegrowthGramsPerSeason);
        writer.EndObject();

        writer.Key("work").BeginObject();
        Number("foodBufferDays", Work.FoodBufferDays);
        Number("freshBufferDays", Work.FreshBufferDays);
        Number("fuelBufferDays", Work.FuelBufferDays);
        Number("haulGramsPerHour", Work.HaulGramsPerHour);
        Number("loadGrams", Work.LoadGrams);
        Number("withoutToolPpm", Work.WithoutToolPpm);
        writer.EndObject();

        return writer.EndObject().ToArray();

        void Number(string key, long value) => writer.Key(key).Number(value);

        void Numbers(string key, IEnumerable<long> values)
        {
            writer.Key(key).BeginArray();
            foreach (long value in values)
            {
                writer.Number(value);
            }

            writer.EndArray();
        }
    }

    /// <summary>Reads the whole document before checking its fields, so that nothing repeated or trailing is missed.</summary>
    private static object ReadDocument(ReadOnlySpan<byte> utf8Json)
    {
        var json = new Utf8JsonReader(utf8Json);
        string path = "";
        try
        {
            json.Read();
            object root = ReadValue(ref json, ref path);
            path = "";
            json.Read();
            return root;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // The reader reports a key that is not valid Unicode as an invalid operation.
            throw Invalid(path, $"is not valid JSON: {e.Message.TrimEnd('.')}", e);
        }
    }

    /// <summary>Returns a dictionary, a list or a long. The catalogue holds nothing else.</summary>
    /// <param name="path">Where the reader is. Left at the point of failure when this throws.</param>
    private static object ReadValue(ref Utf8JsonReader json, ref string path)
    {
        string here = path;
        switch (json.TokenType)
        {
            case JsonTokenType.StartObject:
                var fields = new Dictionary<string, object>(StringComparer.Ordinal);
                while (json.Read() && json.TokenType == JsonTokenType.PropertyName)
                {
                    path = here;
                    string key = json.GetString()!;
                    path = Join(here, key);
                    if (fields.ContainsKey(key))
                    {
                        throw Invalid(path, "appears more than once");
                    }

                    json.Read();
                    fields.Add(key, ReadValue(ref json, ref path));
                }

                path = here;
                return fields;

            case JsonTokenType.StartArray:
                var items = new List<object>();
                path = $"{here}[0]";
                while (json.Read() && json.TokenType != JsonTokenType.EndArray)
                {
                    items.Add(ReadValue(ref json, ref path));
                    path = $"{here}[{items.Count}]";
                }

                path = here;
                return items;

            case JsonTokenType.Number:
                return json.TryGetInt64(out long number)
                    ? number
                    : throw Invalid(path, "must be a whole number in plain digits that fits in 64 bits");

            default:
                throw Invalid(path, $"cannot be {json.TokenType}");
        }
    }

    /// <summary>One object of the document with exactly the given keys.</summary>
    private sealed class Section
    {
        private const int Seasons = 4;

        private readonly Dictionary<string, object> _fields;

        public Section(object value, string path, params string[] keys)
        {
            Path = path;
            _fields = Fields(value, path, keys);
        }

        public string Path { get; }

        public object this[string key] => _fields[key];

        public Section Child(string key, params string[] keys) => new(_fields[key], Join(Path, key), keys);

        public long Long(string key, long min, long max) => Integer(_fields[key], Join(Path, key), min, max);

        public int Int(string key, int min, int max) => (int)Long(key, min, max);

        /// <summary>One value for each season.</summary>
        public ImmutableArray<long> Longs(string key, long min, long max)
        {
            string path = Join(Path, key);
            List<object> items = Items(_fields[key], path);
            return items.Count == Seasons
                ? [.. items.Select((item, i) => Integer(item, $"{path}[{i}]", min, max))]
                : throw Invalid(path, $"needs {Seasons} seasons but has {items.Count}");
        }

        public ImmutableArray<int> Ints(string key, int min, int max) => [.. Longs(key, min, max).Select(v => (int)v)];
    }

    private static Dictionary<string, object> Fields(object value, string path, params string[] keys)
    {
        var fields = value as Dictionary<string, object> ?? throw Invalid(path, "must be an object");
        foreach (string key in fields.Keys)
        {
            if (!keys.Contains(key))
            {
                throw Invalid(Join(path, key), "is not a known field");
            }
        }

        foreach (string key in keys)
        {
            if (!fields.ContainsKey(key))
            {
                throw Invalid(Join(path, key), "is missing");
            }
        }

        return fields;
    }

    private static List<object> Items(object value, string path) =>
        value as List<object> ?? throw Invalid(path, "must be an array");

    private static long Integer(object value, string path, long min, long max) => value switch
    {
        long number when number >= min && number <= max => number,
        long number => throw Invalid(path, $"must be from {min} to {max} but is {number}"),
        _ => throw Invalid(path, "must be a whole number"),
    };

    private static string Join(string path, string key) => path.Length == 0 ? key : $"{path}.{key}";

    private static FormatException Invalid(string path, string problem, Exception? cause = null) =>
        new($"Catalogue {(path.Length == 0 ? "document" : $"field '{path}'")} {problem}.", cause);
}
