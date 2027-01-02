using System.Text;
using System.Text.Json.Nodes;
using Society.Simulation;
using Xunit;

namespace Society.Tests;

/// <summary>Edits a saved state by path, so that a test can break one rule and leave the rest alone.</summary>
internal static class SavedText
{
    /// <summary>
    /// Changes values such as "settlements.households[0].stock.grain" and returns a valid container around the result.
    /// "+1" and "-1" change the number that is there, a null text removes the key or item, and anything else is the new
    /// value as JSON. A key that is not there yet has to be written with its whole object, so that keys stay in order.
    /// </summary>
    public static byte[] Edited(WorldState world, params (string Path, string? Value)[] edits) => Pack(Edit(FoundingMaps.Text(world), edits));

    public static string Edit(string text, params (string Path, string? Value)[] edits)
    {
        JsonNode root = JsonNode.Parse(text)!;
        foreach ((string path, string? value) in edits)
        {
            JsonNode? node = At(root, path, out JsonNode parent);
            if (value is null)
            {
                Assert.True(parent is JsonArray list ? list.Remove(node) : parent.AsObject().Remove(path[(path.LastIndexOf('.') + 1)..]), path);
                continue;
            }

            JsonNode? changed = value is ['+' or '-', ..] && node is JsonValue
                ? JsonValue.Create(checked(node.GetValue<long>() + long.Parse(value, System.Globalization.CultureInfo.InvariantCulture)))
                : JsonNode.Parse(value);
            if (parent is JsonArray array)
            {
                array[array.IndexOf(node)] = changed;
            }
            else
            {
                parent[path[(path.LastIndexOf('.') + 1)..]] = changed;
            }
        }

        // A slip in an edit would otherwise look like a rule that is missing.
        string result = root.ToJsonString();
        Assert.NotEqual(text, result);
        return result;
    }

    /// <summary>The part of a state at a path, as its JSON.</summary>
    public static string Part(WorldState world, string path) => At(JsonNode.Parse(FoundingMaps.Text(world))!, path, out _)?.ToJsonString() ?? "null";

    public static byte[] Pack(string text) => SaveContainer.Pack(Encoding.UTF8.GetBytes(text));

    /// <param name="because">Part of the message of the broken rule, where another rule could refuse the same file.</param>
    public static void Refused(byte[] file, Definitions? definitions = null, string? because = null)
    {
        Exception? error = Record.Exception(() => SaveFiles.Load(file, definitions));
        Assert.True(error is SaveException { Code: SaveErrors.InvalidState }, $"Expected invalid-state but got: {error?.Message ?? "a loaded world"}");
        if (because is not null)
        {
            Assert.Contains(because, error!.Message);
        }
    }

    private static JsonNode? At(JsonNode root, string path, out JsonNode parent)
    {
        parent = root;
        JsonNode? node = root;
        foreach (string step in path.Replace("[", ".[").Split('.'))
        {
            parent = node ?? throw new ArgumentException($"Nothing at {step} in {path}.");
            if (step[0] == '[')
            {
                node = parent[int.Parse(step[1..^1], System.Globalization.CultureInfo.InvariantCulture)];
            }
            else if (!parent.AsObject().TryGetPropertyValue(step, out node))
            {
                throw new ArgumentException($"No {step} in {path}.");
            }
        }

        return node;
    }
}
