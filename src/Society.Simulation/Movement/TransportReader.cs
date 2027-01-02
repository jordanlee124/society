using System.Collections.Immutable;
using System.Text.Json;

namespace Society.Simulation;

/// <summary>Reads trips and wear, and checks them against the land, the people and the saved clock.</summary>
internal static class TransportReader
{
    private const int SecondsPerHour = 3_600;

    public static Transport Read(ref CanonicalReader reader)
    {
        reader.Section("transport");
        reader.Key("transport");
        reader.BeginObject();
        reader.Key("dispatchTick");
        ulong? dispatch = reader.OptionalUnsigned();
        reader.Key("outcome");
        string outcome = reader.Text(WalkOutcomes.All);
        reader.Key("walkers");
        reader.Section("transport.walkers");
        var walkers = ImmutableArray.CreateBuilder<Walker>();
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            reader.Key("activity");
            string activity = reader.Text(Activities.All);
            reader.Key("cargo");
            Stock cargo = RecordCodec.ReadStock(ref reader);
            reader.Key("cells");
            List<int> cells = reader.Int32Array();
            reader.Key("departTick");
            ulong depart = reader.Unsigned();
            reader.Key("edgeElapsedSeconds");
            int elapsed = reader.Int32();
            reader.Key("edgeIndex");
            int? edge = reader.OptionalInt32();
            reader.Key("edgeSeconds");
            List<int> seconds = reader.Int32Array();
            reader.Key("personId");
            ulong person = reader.Unsigned();
            long units = RecordCodec.ReadAmount(ref reader, "plannedUnits");
            int work = RecordCodec.ReadCount(ref reader, "plannedWorkSeconds");
            reader.Key("stage");
            string stage = reader.Text(WalkStages.All);
            reader.Key("tool");
            bool tool = reader.Bool();
            reader.Key("usedSeconds");
            int used = reader.Int32();
            reader.Key("workRemainingSeconds");
            walkers.Add(new Walker(
                person, activity, stage, [.. cells], [.. seconds], depart, edge, elapsed, units, work, reader.Int32(), tool, cargo, used));
            reader.EndObject();
        }

        reader.Section("transport");
        reader.Key("wear");
        reader.Section("transport.wear");
        var wear = ImmutableArray.CreateBuilder<Wear>();
        reader.BeginArray();
        while (reader.NextItem(JsonTokenType.StartObject))
        {
            reader.Key("active");
            bool active = reader.Bool();
            reader.Key("dawnActive");
            bool dawnActive = reader.Bool();
            reader.Key("dawnPasses");
            int dawnPasses = reader.Int32();
            reader.Key("highCell");
            int high = reader.Int32();
            reader.Key("lowCell");
            int low = reader.Int32();
            reader.Key("passes");
            wear.Add(new Wear(low, high, reader.Int32(), active, dawnPasses, dawnActive));
            reader.EndObject();
        }

        reader.Section("transport");
        reader.EndObject();
        return new Transport(dispatch, outcome, walkers.ToImmutable(), wear.ToImmutable());
    }

    public static void Check(WorldRecords records, ulong clock)
    {
        // Filled in with the rest of the P2.2 validation.
    }
}
