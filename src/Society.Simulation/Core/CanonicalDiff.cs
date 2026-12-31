using System.Text.Json;

namespace Society.Simulation;

/// <summary>Explains a digest mismatch as field paths, such as <c>terrain.cells[3][0]: 4000 != 4001</c>.</summary>
public static class CanonicalDiff
{
    public static IReadOnlyList<string> Compare(ReadOnlyMemory<byte> left, ReadOnlyMemory<byte> right, int limit = 50)
    {
        using var a = JsonDocument.Parse(left);
        using var b = JsonDocument.Parse(right);
        return Walk("", a.RootElement, b.RootElement).Take(limit).ToArray();
    }

    private static IEnumerable<string> Walk(string path, JsonElement? left, JsonElement? right)
    {
        if (left is { ValueKind: JsonValueKind.Object } leftObject
            && right is { ValueKind: JsonValueKind.Object } rightObject)
        {
            var names = leftObject.EnumerateObject().Concat(rightObject.EnumerateObject())
                .Select(p => p.Name).Distinct().Order(StringComparer.Ordinal);
            return names.SelectMany(name => Walk(
                path.Length == 0 ? name : $"{path}.{name}", Property(leftObject, name), Property(rightObject, name)));
        }

        if (left is { ValueKind: JsonValueKind.Array } leftArray
            && right is { ValueKind: JsonValueKind.Array } rightArray)
        {
            return WalkArray(path, leftArray, rightArray);
        }

        string leftText = left?.GetRawText() ?? "(missing)";
        string rightText = right?.GetRawText() ?? "(missing)";
        return leftText == rightText ? [] : [$"{path}: {leftText} != {rightText}"];
    }

    private static IEnumerable<string> WalkArray(string path, JsonElement left, JsonElement right)
    {
        // Enumerate both sides once. Indexing a JsonElement array is linear for each access.
        using var a = left.EnumerateArray().GetEnumerator();
        using var b = right.EnumerateArray().GetEnumerator();
        for (int i = 0; ; i++)
        {
            JsonElement? leftItem = a.MoveNext() ? a.Current : null;
            JsonElement? rightItem = b.MoveNext() ? b.Current : null;
            if (leftItem is null && rightItem is null)
            {
                yield break;
            }

            foreach (string line in Walk($"{path}[{i}]", leftItem, rightItem))
            {
                yield return line;
            }
        }
    }

    private static JsonElement? Property(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) ? value : null;
}
