using System.Collections.Immutable;
using System.Text.Json;
using static Society.Simulation.RecordCodec;

namespace Society.Simulation;

/// <summary>Reads one household with its fresh food, accounts and open shortages.</summary>
internal static class AccountReader
{
    public static Household ReadHousehold(ref CanonicalReader reader, ulong clock, Catalogue catalogue)
    {
        ImmutableArray<DayEntry<Totals>> days = ReadDays(ref reader, ReadTotals);
        Gap? food = ReadGap(ref reader, "foodGap");
        Gap? fuel = ReadGap(ref reader, "fuelGap");
        reader.Key("id");
        ulong id = reader.Unsigned();
        long remainder = ReadAmount(ref reader, "lossRemainder");
        reader.Key("lots");
        var lots = ImmutableArray.CreateBuilder<Lot>();
        reader.BeginArray();
        while (reader.NextInner(JsonTokenType.StartObject))
        {
            reader.Key("day");
            ulong day = reader.Unsigned();
            reader.Key("good");
            string good = reader.Text(Goods.All);
            lots.Add(new Lot(day, good, ReadAmount(ref reader, "grams")));
            reader.EndObject();
        }

        var (months, older) = ReadMonthsAndOlder(ref reader, ReadTotals);
        reader.Key("settlementId");
        ulong settlement = reader.Unsigned();
        reader.Key("stock");
        return new Household(id, settlement, ReadStock(ref reader))
        {
            Lots = lots.ToImmutable(), LossRemainder = remainder, FoodGap = food, FuelGap = fuel,
            Accounts = Checked(days, months, older, clock, catalogue.Records),
        };
    }

    private static Gap? ReadGap(ref CanonicalReader reader, string key)
    {
        reader.Key(key);
        if (!reader.BeginOptional(JsonTokenType.StartObject))
        {
            return null;
        }

        reader.Key("firstDay");
        ulong first = reader.Unsigned();
        long missing = ReadAmount(ref reader, "missing");
        long days = ReadAmount(ref reader, "shortDays");
        reader.Key("startEventId");
        var gap = new Gap(first, reader.Unsigned(), days, missing);
        reader.EndObject();
        return gap;
    }
}
