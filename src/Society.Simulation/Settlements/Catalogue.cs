using System.Collections.Immutable;
using System.Text.Json;

namespace Society.Simulation;

/// <summary>Ages in completed years of one four-person founding household.</summary>
public readonly record struct FounderAges(int Mother, int Father, int OlderChild, int YoungerChild);

/// <summary>How access to wood counts towards a camp site.</summary>
public sealed record SiteRules(long WoodFullCreditCm, long WoodReachCm, int WoodWeightPercent);

/// <summary>Time budgets, fords and wear for people on foot. Terrain speeds are in <see cref="SiteMap"/>.</summary>
/// <param name="StartHour">When the day's walkers are chosen and the first leaves.</param>
/// <param name="EndHour">Nobody walks or works from this hour on.</param>
/// <param name="DailySeconds">What one person may spend on travel and work in a day.</param>
/// <param name="SurveyWalkers">Adults sent each day. Each leaves <paramref name="DepartureGapHours"/> after the last.</param>
/// <param name="PathDiscountPercent">Saved from the walking time of an edge with a path, but not from its fords.</param>
/// <param name="WearCap">Most passes an edge can hold.</param>
/// <param name="PathStartsAt">Passes at which wear becomes a path.</param>
/// <param name="PathEndsBelow">Passes below which a path is lost.</param>
/// <param name="NightlyDecay">Passes every edge loses at midnight.</param>
public sealed record WalkingRules(
    int AdultYears, int StartHour, int EndHour, int DailySeconds, int SurveyWalkers, int DepartureGapHours, int SurveySeconds,
    int FordSeconds, int PathDiscountPercent, int WearCap, int PathStartsAt, int PathEndsBelow, int NightlyDecay);

/// <summary>The balance values in <c>data/phase2.json</c>, validated.</summary>
public sealed class Catalogue
{
    private const int SupportedVersion = 2;
    private const int HouseholdSize = 4;
    private const int MinAdultYears = 18;
    private const int MaxAdultYears = 80;
    private const int MaxChildYears = 15;
    private const int MinParentGapYears = 16;

    private static readonly Lazy<Catalogue> Embedded = new(LoadEmbedded);

    private Catalogue(
        int version, ImmutableArray<FounderAges> founders, ImmutableSortedDictionary<string, long> stockPerHousehold,
        long adultDailyMilliRations, long grainGramsPerRation, SiteRules site, WalkingRules walking)
    {
        Version = version;
        Founders = founders;
        StockPerHousehold = stockPerHousehold;
        AdultDailyMilliRations = adultDailyMilliRations;
        GrainGramsPerRation = grainGramsPerRation;
        Site = site;
        Walking = walking;
        Digest = CanonicalWriter.Digest(Encode());
    }

    /// <summary>The definitions embedded in this assembly, read and validated once.</summary>
    public static Catalogue Current => Embedded.Value;

    public int Version { get; }

    /// <summary>SHA-256 of the canonical form, so that whitespace and key order do not matter.</summary>
    public string Digest { get; }

    public ImmutableArray<FounderAges> Founders { get; }

    /// <summary>Opening quantity of each of <see cref="Goods.All"/> for every household.</summary>
    public ImmutableSortedDictionary<string, long> StockPerHousehold { get; }

    public long AdultDailyMilliRations { get; }

    public long GrainGramsPerRation { get; }

    public SiteRules Site { get; }

    public WalkingRules Walking { get; }

    /// <exception cref="FormatException">A field is missing, extra, repeated, of the wrong type or out of range.</exception>
    public static Catalogue Parse(ReadOnlySpan<byte> utf8Json)
    {
        var root = Fields(ReadDocument(utf8Json), "", "founders", "nutrition", "site", "version", "walking");
        int version = (int)Integer(root["version"], "version", SupportedVersion, SupportedVersion);

        var founders = Fields(root["founders"], "founders", "agesYears", "stockPerHousehold");
        ImmutableArray<FounderAges> ages = Ages(founders["agesYears"], "founders.agesYears");

        // Capping each quantity here means the whole camp's total always fits.
        const string stockPath = "founders.stockPerHousehold";
        var stock = Fields(founders["stockPerHousehold"], stockPath, [.. Goods.All]);
        ImmutableSortedDictionary<string, long> stockPerHousehold = Goods.All.ToImmutableSortedDictionary(
            good => good,
            good => Integer(stock[good], $"{stockPath}.{good}", 0, long.MaxValue / ages.Length),
            StringComparer.Ordinal);

        var nutrition = Fields(root["nutrition"], "nutrition", "adultDailyMilliRations", "grainGramsPerRation");
        var site = Fields(root["site"], "site", "woodFullCreditCm", "woodReachCm", "woodWeightPercent");
        long fullCredit = Integer(site["woodFullCreditCm"], "site.woodFullCreditCm", 0, long.MaxValue - 1);
        return new Catalogue(
            version, ages, stockPerHousehold,
            Integer(nutrition["adultDailyMilliRations"], "nutrition.adultDailyMilliRations", 1, long.MaxValue),
            Integer(nutrition["grainGramsPerRation"], "nutrition.grainGramsPerRation", 1, long.MaxValue),
            new SiteRules(
                fullCredit,
                Integer(site["woodReachCm"], "site.woodReachCm", fullCredit + 1, long.MaxValue),
                (int)Integer(site["woodWeightPercent"], "site.woodWeightPercent", 0, 100)),
            WalkingOf(root["walking"]));
    }

    private static WalkingRules WalkingOf(object value)
    {
        const int SecondsPerHour = 3_600;
        const int MaxWear = 1_000_000;
        var fields = Fields(
            value, "walking", "adultYears", "dailySeconds", "departureGapHours", "endHour", "fordSeconds", "nightlyDecay",
            "pathDiscountPercent", "pathEndsBelow", "pathStartsAt", "startHour", "surveySeconds", "surveyWalkers", "wearCap");
        // Midnight clears the day's trips, so nobody can be sent then.
        int start = Number("startHour", 1, 23);
        int end = Number("endHour", start + 1, 24);
        int daily = Number("dailySeconds", 1, (end - start) * SecondsPerHour);
        int walkers = Number("surveyWalkers", 1, 1_000);
        int gap = Number("departureGapHours", 0, walkers == 1 ? 23 : (end - start - 1) / (walkers - 1));
        int cap = Number("wearCap", 1, MaxWear);
        int starts = Number("pathStartsAt", 1, cap);
        return new WalkingRules(
            Number("adultYears", 1, MaxAdultYears), start, end, daily, walkers, gap, Number("surveySeconds", 1, daily),
            Number("fordSeconds", 0, 24 * SecondsPerHour), Number("pathDiscountPercent", 0, 99), cap, starts,
            Number("pathEndsBelow", 1, starts), Number("nightlyDecay", 1, MaxWear));

        int Number(string key, int min, int max) => (int)Integer(fields[key], $"walking.{key}", min, max);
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
        CanonicalWriter writer = new CanonicalWriter().BeginObject()
            .Key("founders").BeginObject()
            .Key("agesYears").BeginArray();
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
            writer.Key(good).Number(quantity);
        }

        return writer.EndObject().EndObject()
            .Key("nutrition").BeginObject()
            .Key("adultDailyMilliRations").Number(AdultDailyMilliRations)
            .Key("grainGramsPerRation").Number(GrainGramsPerRation)
            .EndObject()
            .Key("site").BeginObject()
            .Key("woodFullCreditCm").Number(Site.WoodFullCreditCm)
            .Key("woodReachCm").Number(Site.WoodReachCm)
            .Key("woodWeightPercent").Number((long)Site.WoodWeightPercent)
            .EndObject()
            .Key("version").Number((long)Version)
            .Key("walking").BeginObject()
            .Key("adultYears").Number((long)Walking.AdultYears)
            .Key("dailySeconds").Number((long)Walking.DailySeconds)
            .Key("departureGapHours").Number((long)Walking.DepartureGapHours)
            .Key("endHour").Number((long)Walking.EndHour)
            .Key("fordSeconds").Number((long)Walking.FordSeconds)
            .Key("nightlyDecay").Number((long)Walking.NightlyDecay)
            .Key("pathDiscountPercent").Number((long)Walking.PathDiscountPercent)
            .Key("pathEndsBelow").Number((long)Walking.PathEndsBelow)
            .Key("pathStartsAt").Number((long)Walking.PathStartsAt)
            .Key("startHour").Number((long)Walking.StartHour)
            .Key("surveySeconds").Number((long)Walking.SurveySeconds)
            .Key("surveyWalkers").Number((long)Walking.SurveyWalkers)
            .Key("wearCap").Number((long)Walking.WearCap)
            .EndObject()
            .EndObject().ToArray();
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
