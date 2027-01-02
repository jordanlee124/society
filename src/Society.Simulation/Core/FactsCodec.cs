using System.Collections.Immutable;
using System.Text.Json;
using static Society.Simulation.RecordCodec;

namespace Society.Simulation;

/// <summary>Writes and reads the numbers of an event. Each kind has one shape, and a kind without facts an empty object.</summary>
internal static class FactsCodec
{
    public static void Write(CanonicalWriter writer, EventFacts? facts)
    {
        writer.BeginObject();
        switch (facts)
        {
            case null:
                break;
            case FoundingFacts founding:
                WriteFounding(writer, founding);
                break;
            case HarvestFacts harvest:
                writer.Key("cutM2").Number((long)harvest.CutM2)
                    .Key("grams").Number(harvest.Grams)
                    .Key("sownM2").Number((long)harvest.SownM2)
                    .Key("springRainPercent").Number((long)harvest.SpringRainPercent);
                break;
            case CropFailureFacts crop:
                writer.Key("cutM2").Number((long)crop.CutM2)
                    .Key("fertilityPpm").Number((long)crop.FertilityPpm)
                    .Key("lostGrams").Number(crop.LostGrams)
                    .Key("normalGrams").Number(crop.NormalGrams)
                    .Key("reliable").Bool(crop.Reliable)
                    .Key("ripeGrams").Number(crop.RipeGrams)
                    .Key("sownM2").Number((long)crop.SownM2)
                    .Key("springRainPercent").Number((long)crop.SpringRainPercent)
                    .Key("tendedM2").Number((long)crop.TendedM2);
                break;
            case ShortageFacts shortage:
                writer.Key("available").Number(shortage.Available)
                    .Key("due").Number(shortage.Due)
                    .Key("firstDay").Number(shortage.FirstDay)
                    .Key("missing").Number(shortage.Missing)
                    .Key("shortDays").Number(shortage.ShortDays);
                break;
            default:
                throw new ArgumentException($"No encoding for {facts.GetType().Name}.", nameof(facts));
        }

        writer.EndObject();
    }

    /// <summary>Kinds come after facts in an event, so the keys tell the shape and the caller matches it to the kind.</summary>
    public static EventFacts? Read(ref CanonicalReader reader)
    {
        reader.BeginObject();
        if (!reader.NextKey(out string first))
        {
            return null;
        }

        EventFacts facts = first switch
        {
            "eligibleCount" => ReadFounding(ref reader),
            "available" => ReadShortage(ref reader),
            "cutM2" => ReadCrop(ref reader),
            _ => throw new JsonException("no event has this field"),
        };
        reader.EndObject();
        return facts;
    }

    private static ShortageFacts ReadShortage(ref CanonicalReader reader)
    {
        long available = reader.Signed();
        Require(available >= 0, "cannot be negative");
        long due = ReadAmount(ref reader, "due");
        reader.Key("firstDay");
        ulong firstDay = reader.Unsigned();
        long missing = ReadAmount(ref reader, "missing");
        return new ShortageFacts(firstDay, ReadAmount(ref reader, "shortDays"), due, available, missing);
    }

    private static EventFacts ReadCrop(ref CanonicalReader reader)
    {
        int cut = reader.Int32();
        Require(cut >= 0, "cannot be negative");
        Require(reader.NextKey(out string next), "expected more fields");
        if (next == "grams")
        {
            long grams = reader.Signed();
            int sown = ReadCount(ref reader, "sownM2");
            return new HarvestFacts(sown, cut, ReadCount(ref reader, "springRainPercent"), grams);
        }

        Require(next == "fertilityPpm", "expected fertilityPpm or grams");
        int fertility = reader.Int32();
        long lost = ReadAmount(ref reader, "lostGrams");
        long normal = ReadAmount(ref reader, "normalGrams");
        reader.Key("reliable");
        bool reliable = reader.Bool();
        long ripe = ReadAmount(ref reader, "ripeGrams");
        int planted = ReadCount(ref reader, "sownM2");
        int rain = ReadCount(ref reader, "springRainPercent");
        return new CropFailureFacts(planted, ReadCount(ref reader, "tendedM2"), cut, fertility, rain, reliable, normal, ripe, lost);
    }

    private static void WriteFounding(CanonicalWriter writer, FoundingFacts facts)
    {
        writer.Key("eligibleCount").Number((long)facts.EligibleCount);
        WriteStock(writer.Key("openingStock"), facts.OpeningStock);
        writer.Key("rejected").BeginObject();
        foreach (var (reason, count) in facts.Rejected)
        {
            writer.Key(reason).Number((long)count);
        }

        writer.EndObject();
        WriteCandidate(writer.Key("runnerUp"), facts.RunnerUp);
        WriteCandidate(writer.Key("winner"), facts.Winner);
    }

    private static void WriteCandidate(CanonicalWriter writer, FoundingCandidate? site)
    {
        if (site is null)
        {
            writer.Null();
            return;
        }

        writer.BeginObject()
            .Key("column").Number(site.Column)
            .Key("floodRiskPpm").Number(site.FloodRiskPpm)
            .Key("foodPpm").Number(site.FoodPpm)
            .Key("foundingPpm").Number(site.FoundingPpm)
            .Key("geographyPpm").Number(site.GeographyPpm)
            .Key("groundPpm").Number(site.GroundPpm)
            .Key("row").Number(site.Row)
            .Key("tradePpm").Number(site.TradePpm)
            .Key("waterPpm").Number(site.WaterPpm)
            .Key("woodDistanceCm").Number(site.WoodDistanceCm)
            .Key("woodPpm").Number(site.WoodPpm)
            .EndObject();
    }

    private static FoundingFacts ReadFounding(ref CanonicalReader reader)
    {
        int eligible = reader.Int32();
        reader.Key("openingStock");
        Stock opening = ReadStock(ref reader);
        reader.Key("rejected");
        reader.BeginObject();
        var rejected = ImmutableSortedDictionary.CreateBuilder<string, int>(StringComparer.Ordinal);
        foreach (string reason in SiteRejections.InOrder.Order(StringComparer.Ordinal))
        {
            rejected.Add(reason, ReadCount(ref reader, reason));
        }

        reader.EndObject();
        reader.Key("runnerUp");
        FoundingCandidate? runnerUp = ReadCandidate(ref reader);
        reader.Key("winner");
        return new FoundingFacts(eligible, opening, rejected.ToImmutable(), runnerUp, ReadCandidate(ref reader));
    }

    private static FoundingCandidate? ReadCandidate(ref CanonicalReader reader)
    {
        if (!reader.BeginOptional(JsonTokenType.StartObject))
        {
            return null;
        }

        reader.Key("column");
        int column = reader.Int32();
        reader.Key("floodRiskPpm");
        int flood = reader.Int32();
        reader.Key("foodPpm");
        int food = reader.Int32();
        reader.Key("foundingPpm");
        int founding = reader.Int32();
        reader.Key("geographyPpm");
        int geography = reader.Int32();
        reader.Key("groundPpm");
        int ground = reader.Int32();
        reader.Key("row");
        int row = reader.Int32();
        reader.Key("tradePpm");
        int trade = reader.Int32();
        reader.Key("waterPpm");
        int water = reader.Int32();
        reader.Key("woodDistanceCm");
        long distance = reader.Signed();
        reader.Key("woodPpm");
        int wood = reader.Int32();
        reader.EndObject();
        return new FoundingCandidate(column, row, founding, geography, water, food, ground, trade, flood, wood, distance);
    }
}
