using Society.Simulation;

namespace Society.Game;

/// <summary>Sentences about harvests, lost crops and shortages. Has no Godot types.</summary>
public static class EventReadout
{
    /// <summary>The events that have a sentence, newest first.</summary>
    public static IReadOnlyList<string> Describe(IReadOnlyList<HistoryEvent> events) =>
        [.. events.Reverse().Select(Describe).OfType<string>()];

    /// <summary>The date and what happened, or null for a kind that is told elsewhere.</summary>
    public static string? Describe(HistoryEvent entry)
    {
        string? text = entry.Facts switch
        {
            HarvestFacts => "cut its first grain.",
            CropFailureFacts { RipeGrams: 0 } crop => $"lost its crop. Nothing ripened on {Amount.Number(crop.SownM2)} m².",
            CropFailureFacts crop => $"left {Amount.Kilograms(crop.LostGrams)} of ripe grain uncut, and lost it.",
            ShortageFacts shortage when entry.Kind == SubsistenceEvents.ShortageStarted =>
                $"is running short of {entry.Reason}. The first short day was {Amount.Date(SimulationCalendar.DayStart(shortage.FirstDay))}.",
            ShortageFacts shortage => $"is no longer short of {entry.Reason}. It had {Amount.Number(shortage.ShortDays)} short "
                + $"{(shortage.ShortDays == 1 ? "day" : "days")} and missed {Missing(entry.Reason, shortage.Missing)}.",
            _ => null,
        };
        // A shortage is found at midnight and belongs to the day that has just ended.
        ulong tick = entry.Facts is ShortageFacts && entry.Tick > 0 ? entry.Tick - 1 : entry.Tick;
        return text is null ? null
            : $"{Amount.UpperFirst(Amount.Date(tick))}: household {Amount.Number(entry.Subject.Id)} {text}";
    }

    private static string Missing(string? need, long missing) =>
        need == SubsistenceEvents.Food ? Amount.Rations(missing) : Amount.Kilograms(missing);
}
