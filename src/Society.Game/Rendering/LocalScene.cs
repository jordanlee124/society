using Society.Simulation;

namespace Society.Game;

/// <summary>Someone to draw, or several people standing on the same spot.</summary>
/// <param name="Ids">In rising order.</param>
/// <param name="CampId">The camp they stand in, or null.</param>
/// <param name="IsOut">Whether they are away on a trip.</param>
public sealed record Figure(double XCm, double YCm, IReadOnlyList<ulong> Ids, ulong? CampId, bool IsMoving, bool IsOut);

/// <summary>
/// What the map shows of one committed tick in one area. Reads the view again only when the tick or the area changes.
/// Has no Godot types.
/// </summary>
public sealed class LocalScene
{
    private readonly SortedDictionary<ulong, (PersonRow? Person, WalkRow? Walk)> _people = [];
    private IWorldView? _view;
    private (BoundsCm Bounds, bool IsLocal) _area;

    public IReadOnlyList<CampRow> Camps { get; private set; } = [];

    /// <summary>Established paths only.</summary>
    public IReadOnlyList<WearRow> Paths { get; private set; } = [];

    /// <summary>Whether anyone in the area walked in the last completed hour.</summary>
    public bool HasWalks { get; private set; }

    /// <summary>How often the view was read, to check that drawing a frame does not read it.</summary>
    public int Reads { get; private set; }

    /// <summary>Forgets the world, so that nothing of it is drawn after a replacement.</summary>
    public void Clear()
    {
        _view = null;
        _people.Clear();
        Camps = [];
        Paths = [];
        HasWalks = false;
    }

    /// <param name="isLocal">Whether to read people and paths. Otherwise only camps are read.</param>
    /// <returns>Whether anything was read.</returns>
    public bool Update(IWorldView view, BoundsCm bounds, bool isLocal)
    {
        if (ReferenceEquals(view, _view) && _area == (bounds, isLocal))
        {
            return false;
        }

        Clear();
        _view = view;
        _area = (bounds, isLocal);
        Reads++;
        Camps = view.CampsIn(bounds);
        if (!isLocal)
        {
            return true;
        }

        Paths = [.. view.WearIn(bounds).Where(wear => wear.IsPath)];
        foreach (PersonRow person in Pages((after, limit) => view.PeopleIn(bounds, after, limit)))
        {
            _people[person.Id] = (person, null);
        }

        foreach (WalkRow walk in Pages((after, limit) => view.WalksThrough(bounds, after, limit)))
        {
            _people[walk.Id] = (_people.GetValueOrDefault(walk.Id).Person, walk);
            HasWalks = true;
        }

        return true;
    }

    /// <param name="fraction">The part of the last hour to show, or null for committed positions.</param>
    /// <param name="replay">Shows one person from a replay, and everyone else at committed positions.</param>
    public IReadOnlyList<Figure> Figures(double? fraction, WalkReplay? replay)
    {
        var figures = new List<Figure>();
        var standing = new Dictionary<(double X, double Y), (List<ulong> Ids, bool IsOut)>();
        foreach ((ulong id, (PersonRow? person, WalkRow? walk)) in _people)
        {
            WalkSample? at = id == replay?.Stop.Walk.Id ? replay.Position
                : fraction is { } part && walk is not null ? WalkTrack.At(walk.Waypoints, part * WalkTrack.SecondsPerTick)
                : person is not null ? new WalkSample(person.XCm, person.YCm, false)
                : null;
            if (at is not var (x, y, isMoving))
            {
                // Passed through, but ended the hour outside the area.
                continue;
            }

            bool isOut = person is null || person.Activity is WalkStages.Outbound or WalkStages.Survey or WalkStages.Return;
            if (isMoving)
            {
                figures.Add(new Figure(x, y, [id], null, true, true));
            }
            else if (standing.TryGetValue((x, y), out var group))
            {
                group.Ids.Add(id);
                standing[(x, y)] = (group.Ids, group.IsOut || isOut);
            }
            else
            {
                standing.Add((x, y), ([id], isOut));
            }
        }

        foreach (((double x, double y), (List<ulong> ids, bool isOut)) in standing)
        {
            ulong? camp = Camps.FirstOrDefault(c => c.XCm == x && c.YCm == y)?.Id;
            figures.Add(new Figure(x, y, ids, camp, false, isOut && camp is null));
        }

        return figures;
    }

    private static IEnumerable<T> Pages<T>(Func<ulong, int, QueryPage<T>> read)
    {
        ulong? after = 0;
        while (after is { } cursor)
        {
            QueryPage<T> page = read(cursor, IWorldView.MaxPageSize);
            foreach (T row in page.Rows)
            {
                yield return row;
            }

            after = page.Next;
        }
    }
}
