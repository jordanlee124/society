using System.Collections.Immutable;

namespace Society.Simulation;

/// <summary>
/// Finds values near a place without reading the rest. Immutable, and a changed index shares the buckets that did not
/// change, so an older view stays valid at little cost.
/// </summary>
/// <remarks>Holds no authoritative state. Hosts build it from a world and never save it.</remarks>
internal sealed class SpatialIndex<T>
    where T : class
{
    private const long BucketCm = 16 * WorldScale.CmPerCell;

    private readonly ImmutableDictionary<(long X, long Y), ImmutableArray<Entry>> _buckets;
    private readonly Func<T, IEnumerable<BoundsCm>> _boxes;

    /// <param name="boxes">The parts of a value as rectangles, here with all four edges included.</param>
    public SpatialIndex(Func<T, IEnumerable<BoundsCm>> boxes)
        : this(boxes, ImmutableDictionary<(long X, long Y), ImmutableArray<Entry>>.Empty)
    {
    }

    private SpatialIndex(Func<T, IEnumerable<BoundsCm>> boxes, ImmutableDictionary<(long X, long Y), ImmutableArray<Entry>> buckets)
    {
        _boxes = boxes;
        _buckets = buckets;
    }

    /// <summary>Replaces values by key. Either side is null for a value that appears or goes.</summary>
    public SpatialIndex<T> With(IEnumerable<(ulong Key, T? Old, T? New)> changes)
    {
        var edits = new Dictionary<(long X, long Y), SortedDictionary<ulong, T>>();
        foreach (var (key, before, after) in changes)
        {
            foreach (var bucket in before is null ? [] : BucketsOf(before))
            {
                Edit(bucket).Remove(key);
            }

            foreach (var bucket in after is null ? [] : BucketsOf(after))
            {
                Edit(bucket)[key] = after!;
            }
        }

        if (edits.Count == 0)
        {
            return this;
        }

        var buckets = _buckets.ToBuilder();
        foreach (var (bucket, entries) in edits)
        {
            if (entries.Count == 0)
            {
                buckets.Remove(bucket);
            }
            else
            {
                buckets[bucket] = [.. entries.Select(e => new Entry(e.Key, e.Value))];
            }
        }

        return new SpatialIndex<T>(_boxes, buckets.ToImmutable());

        SortedDictionary<ulong, T> Edit((long X, long Y) bucket)
        {
            if (!edits.TryGetValue(bucket, out SortedDictionary<ulong, T>? entries))
            {
                entries = [];
                foreach (Entry entry in _buckets.GetValueOrDefault(bucket, []))
                {
                    entries.Add(entry.Key, entry.Value);
                }

                edits.Add(bucket, entries);
            }

            return entries;
        }
    }

    /// <summary>The first values by key after a cursor that hit the bounds, which must lie within the map.</summary>
    public QueryPage<T> Read(BoundsCm bounds, ulong after, int limit, Func<T, bool> hits)
    {
        if (bounds.IsEmpty)
        {
            return new QueryPage<T>([], null, 0, 0);
        }

        int visited = 0;
        int examined = 0;
        var found = new SortedDictionary<ulong, T>();
        (long left, long top, long right, long bottom) =
            (bounds.Left / BucketCm, bounds.Top / BucketCm, (bounds.Right - 1) / BucketCm, (bounds.Bottom - 1) / BucketCm);
        // A wide read of a sparse map is cheaper by the buckets that exist.
        if ((right - left + 1) * (bottom - top + 1) > _buckets.Count)
        {
            foreach (var (bucket, entries) in _buckets)
            {
                visited++;
                if (bucket.X >= left && bucket.X <= right && bucket.Y >= top && bucket.Y <= bottom)
                {
                    Examine(entries);
                }
            }
        }
        else
        {
            for (long y = top; y <= bottom; y++)
            {
                for (long x = left; x <= right; x++)
                {
                    visited++;
                    if (_buckets.TryGetValue((x, y), out ImmutableArray<Entry> entries))
                    {
                        Examine(entries);
                    }
                }
            }
        }

        bool more = found.Count > limit;
        T[] rows = [.. found.Values.Take(limit)];
        return new QueryPage<T>(rows, more ? found.Keys.ElementAt(limit - 1) : null, visited, examined);

        void Examine(ImmutableArray<Entry> entries)
        {
            // Entries are in key order, so those up to the cursor are skipped without a test.
            int low = 0;
            int high = entries.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                (low, high) = entries[middle].Key <= after ? (middle + 1, high) : (low, middle);
            }

            int kept = 0;
            for (int i = low; i < entries.Length && kept <= limit; i++)
            {
                examined++;
                if (found.ContainsKey(entries[i].Key))
                {
                    kept++;
                }
                else if (hits(entries[i].Value))
                {
                    found.Add(entries[i].Key, entries[i].Value);
                    kept++;
                }
            }
        }
    }

    private HashSet<(long X, long Y)> BucketsOf(T value)
    {
        var buckets = new HashSet<(long X, long Y)>();
        foreach (BoundsCm box in _boxes(value))
        {
            for (long y = box.Top / BucketCm; y <= box.Bottom / BucketCm; y++)
            {
                for (long x = box.Left / BucketCm; x <= box.Right / BucketCm; x++)
                {
                    buckets.Add((x, y));
                }
            }
        }

        return buckets;
    }

    private readonly record struct Entry(ulong Key, T Value);
}
