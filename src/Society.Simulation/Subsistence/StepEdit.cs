using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>Gathers the transfers of one system in one step, so that each list is rebuilt at most once.</summary>
internal sealed class StepEdit(StepContext context)
{
    private readonly WorldRecords _before = context.Records;
    private readonly SortedDictionary<ulong, Household> _households = [];
    private readonly SortedDictionary<int, Field> _fields = [];
    private readonly SortedDictionary<int, Site> _sites = [];
    private Renewal _renewal = Renewal.Zero;

    public Catalogue Catalogue => _before.Catalogue;

    public Household HouseholdOf(ulong id) => _households.GetValueOrDefault(id) ?? _before.Households[IndexOf(id)];

    public void Set(Household household) => _households[household.Id] = household;

    /// <summary>Adds to the household's totals of the day in progress.</summary>
    public void Count(ulong householdId, Totals amount)
    {
        Household household = HouseholdOf(householdId);
        Set(household with { Accounts = household.Accounts.Add(amount) });
    }

    public void Count(Renewal amount) => _renewal += amount;

    public Field FieldAt(int cell) => _fields.GetValueOrDefault(cell) ?? _before.Environment.FieldAt(cell)
        ?? throw new InvalidOperationException($"Cell {cell} is not a field.");

    public void Set(Field field) => _fields[field.Cell] = field;

    public Site SiteAt(int cell) => _sites.GetValueOrDefault(cell) ?? WildStocks.At(_before, cell);

    public void Set(Site site) => _sites[site.Cell] = site;

    /// <summary>Makes a cell somebody's field for good. Its foraged food is gone, and its fish stay.</summary>
    public void Claim(int cell, ulong householdId)
    {
        Site site = SiteAt(cell);
        Count(Renewal.Zero with { ForageRetiredGrams = site.ForageGrams });
        Set(site with { ForageGrams = 0 });
        Set(Field.Claimed(cell, householdId));
    }

    public void Commit()
    {
        if (_households.Count > 0)
        {
            ImmutableArray<Household>.Builder households = _before.Households.ToBuilder();
            foreach (var (id, household) in _households)
            {
                households[IndexOf(id)] = household;
            }

            context.ReplaceHouseholds(households.MoveToImmutable());
        }

        if (_fields.Count > 0 || _sites.Count > 0 || _renewal != Renewal.Zero)
        {
            WorldEnvironment old = context.Environment;
            ImmutableArray<Field> fields = Merge(old.Fields, _fields, f => f.Cell, _ => true);
            WorldEnvironment changed = old with { Fields = fields };
            context.ReplaceEnvironment(changed with
            {
                Sites = Merge(old.Sites, _sites, s => s.Cell, s =>
                    s != WildStocks.Full(_before.Terrain, s.Cell, changed.FieldAt(s.Cell) is not null, Catalogue.Wild)),
                Renewals = _renewal == Renewal.Zero ? old.Renewals : old.Renewals.Add(_renewal),
            });
        }
    }

    private int IndexOf(ulong householdId)
    {
        ImmutableArray<Household> households = _before.Households;
        int low = 0;
        int high = households.Length - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (households[middle].Id == householdId)
            {
                return middle;
            }

            (low, high) = households[middle].Id < householdId ? (middle + 1, high) : (low, middle - 1);
        }

        throw new InvalidOperationException($"There is no household {householdId}.");
    }

    /// <summary>Puts changed entries into a list sorted by cell, and leaves out those not worth keeping.</summary>
    private static ImmutableArray<T> Merge<T>(
        ImmutableArray<T> sorted, SortedDictionary<int, T> changes, Func<T, int> cell, Func<T, bool> isKept)
    {
        if (changes.Count == 0)
        {
            return sorted;
        }

        var merged = ImmutableArray.CreateBuilder<T>(sorted.Length + changes.Count);
        int at = 0;
        foreach (var (key, change) in changes)
        {
            while (at < sorted.Length && cell(sorted[at]) < key)
            {
                merged.Add(sorted[at++]);
            }

            if (at < sorted.Length && cell(sorted[at]) == key)
            {
                at++;
            }

            if (isKept(change))
            {
                merged.Add(change);
            }
        }

        while (at < sorted.Length)
        {
            merged.Add(sorted[at++]);
        }

        return merged.DrainToImmutable();
    }
}
