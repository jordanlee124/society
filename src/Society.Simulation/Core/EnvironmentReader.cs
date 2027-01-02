using System.Collections.Immutable;
using System.Text.Json;
using static Society.Simulation.RecordCodec;

namespace Society.Simulation;

/// <summary>Reads weather, fields and wild stocks.</summary>
internal static class EnvironmentReader
{
    public static WorldEnvironment Read(ref CanonicalReader reader, ulong clock, Catalogue catalogue)
    {
        reader.Section("environment");
        reader.Key("environment");
        reader.BeginObject();
        ImmutableArray<DayEntry<Renewal>> days = ReadDays(ref reader, ReadRenewal);
        reader.Key("fields");
        reader.Section("environment.fields");
        var fields = ImmutableArray.CreateBuilder<Field>();
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            int cell = ReadCount(ref reader, "cell");
            int cut = ReadCount(ref reader, "cutM2");
            reader.Key("householdId");
            ulong household = reader.Unsigned();
            long remainder = ReadAmount(ref reader, "lossRemainder");
            long ripe = ReadAmount(ref reader, "ripeGrams");
            int sown = ReadCount(ref reader, "sownM2");
            reader.Key("springRainPercent");
            int? rain = reader.OptionalInt32();
            long stored = ReadAmount(ref reader, "storedGrams");
            fields.Add(new Field(cell, household, sown, ReadCount(ref reader, "tendedM2"), cut, rain, ripe, stored, remainder));
            reader.EndObject();
        }

        reader.Section("environment");
        var (months, older) = ReadMonthsAndOlder(ref reader, ReadRenewal);
        reader.Key("sites");
        reader.Section("environment.sites");
        var sites = ImmutableArray.CreateBuilder<Site>();
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            int cell = ReadCount(ref reader, "cell");
            long fish = ReadAmount(ref reader, "fishGrams");
            long forage = ReadAmount(ref reader, "forageGrams");
            sites.Add(new Site(cell, fish, forage, ReadAmount(ref reader, "timberGrams")));
            reader.EndObject();
        }

        reader.Section("environment");
        reader.Key("weather");
        reader.BeginObject();
        int percent = ReadCount(ref reader, "rainPercent");
        reader.Key("startTick");
        var weather = new Weather(reader.Unsigned(), percent);
        reader.EndObject();
        reader.EndObject();
        return new WorldEnvironment(
            weather, fields.ToImmutable(), sites.ToImmutable(), Checked(days, months, older, clock, catalogue.Records));
    }
}
