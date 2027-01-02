using Society.Simulation;

namespace Society.Game;

/// <summary>Text about one household's stores, needs, field and work. Has no Godot types.</summary>
public static class HouseholdReadout
{
    public static InspectorText Describe(IWorldView view, HouseholdView household)
    {
        Stock home = household.Household.Stock;
        List<(string Label, string Value)> rows =
        [
            ("Tick", Amount.Number(view.Tick)),
            ("People", Amount.Number(household.Members.Length)),
            ("Food lasts", Amount.Days(household.FoodTenthDays)),
            ("Fuel lasts", Amount.Days(household.FuelTenthDays)),
            ("Food need", $"{Amount.Rations(household.Need.FoodMilli)} a day"),
            ("Fuel need", $"{Amount.Kilograms(household.Need.FuelGrams)} a day"),
            ("Grain", Amount.Kilograms(home.Grain)),
            ("Kept for seed", Amount.Kilograms(household.ProtectedSeedGrams)),
            ("Fish", Amount.Kilograms(home.Fish)),
            (Amount.Good(Goods.ForagedFood), Amount.Kilograms(home.ForagedFood)),
            ("Firewood", Amount.Kilograms(home.Firewood)),
            ("Tools", Amount.Number(home.Tools)),
            .. household.Carried.Where(item => item.Value > 0)
                .Select(item => ($"{Amount.Good(item.Key)} carried", Amount.Quantity(item.Key, item.Value))),
        ];
        if (household.Carried == Stock.Empty)
        {
            rows.Add(("Carried", "Nothing"));
        }

        if (household.Field is { } field)
        {
            rows.Add(("Field", Amount.Cell(field.Column, field.Row)));
            rows.AddRange(FieldReadout.Progress(field));
        }
        else
        {
            rows.Add(("Field", "None claimed yet"));
        }

        var links = new List<InspectorLink>();
        foreach (ulong id in household.Members)
        {
            if (view.TryPerson(id, out PersonView? person))
            {
                links.Add(new InspectorLink(LinkKind.Person, id, $"Person {Amount.Number(id)}: {WalkReadout.Doing(person)}"));
            }
        }

        links.Add(new InspectorLink(LinkKind.Camp, household.Household.SettlementId, "Back to the camp"));
        return new InspectorText($"Household {Amount.Number(household.Household.Id)}", Shortages(household.Household), rows, links);
    }

    /// <summary>Every open shortage with its first day and what it has cost so far.</summary>
    public static string Shortages(Household household)
    {
        string[] open =
        [
            .. household.FoodGap is { } food ? [Shortage("food", food, Amount.Rations(food.Missing))] : Array.Empty<string>(),
            .. household.FuelGap is { } fuel ? [Shortage("fuel", fuel, Amount.Kilograms(fuel.Missing))] : Array.Empty<string>(),
        ];
        return open.Length == 0 ? "No open shortage of food or fuel." : string.Join('\n', open);

        static string Shortage(string need, Gap gap, string missing) =>
            $"Short of {need} since {Amount.Date(SimulationCalendar.DayStart(gap.FirstDay))}. "
            + $"{Amount.Number(gap.ShortDays)} short {(gap.ShortDays == 1 ? "day" : "days")}, {missing} missing so far.";
    }

    /// <summary>One line in the camp's list.</summary>
    public static string Line(HouseholdView household) =>
        $"Household {Amount.Number(household.Household.Id)}: food {Amount.Number(household.FoodTenthDays / 10m)}, "
        + $"fuel {Amount.Days(household.FuelTenthDays)}";

    /// <summary>Reads every household of a camp, page by page.</summary>
    public static IReadOnlyList<HouseholdView> All(IWorldView view, ulong campId)
    {
        var households = new List<HouseholdView>();
        ulong? after = 0;
        while (after is { } cursor)
        {
            QueryPage<HouseholdView> page = view.HouseholdsOf(campId, cursor, IWorldView.MaxPageSize);
            households.AddRange(page.Rows);
            after = page.Next;
        }

        return households;
    }
}
