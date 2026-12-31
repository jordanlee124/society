using Society.Simulation;

namespace Society.Game;

/// <summary>Biome colours and the terrain image, one RGBA8 texel per cell. Has no Godot types.</summary>
public static class TerrainPalette
{
    /// <summary>Colours as 0xRRGGBB, in legend order.</summary>
    public static readonly IReadOnlyList<(string BiomeKey, int Rgb)> Entries =
    [
        (Biomes.Sea, 0x2F5D8C),
        (Biomes.Lake, 0x6DB1D3),
        (Biomes.Grass, 0xA3BF6F),
        (Biomes.Forest, 0x3F7048),
        (Biomes.Wetland, 0x5E9A8B),
        (Biomes.Desert, 0xDFC78C),
        (Biomes.SaltPan, 0xF3EDE2),
        (Biomes.Tundra, 0xD0DAD8),
        (Biomes.Rock, 0x8D8780),
    ];

    public static int RgbOf(string biomeKey)
    {
        foreach ((string key, int rgb) in Entries)
        {
            if (key == biomeKey)
            {
                return rgb;
            }
        }

        throw new ArgumentException($"No colour for biome key '{biomeKey}'.", nameof(biomeKey));
    }

    /// <summary>Builds the image in row order from the top left, and lists the biomes it contains.</summary>
    public static (byte[] Rgba, IReadOnlySet<string> BiomeKeys) BuildImage(IWorldView view)
    {
        var rgba = new byte[view.WidthCells * view.HeightCells * 4];
        var present = new HashSet<string>();
        int offset = 0;
        for (int row = 0; row < view.HeightCells; row++)
        {
            for (int column = 0; column < view.WidthCells; column++)
            {
                if (!view.TryCell(column, row, out CellView cell))
                {
                    throw new InvalidOperationException($"The view has no cell ({column}, {row}).");
                }

                int rgb = RgbOf(cell.BiomeKey);
                present.Add(cell.BiomeKey);
                rgba[offset++] = (byte)(rgb >> 16);
                rgba[offset++] = (byte)(rgb >> 8 & 0xFF);
                rgba[offset++] = (byte)(rgb & 0xFF);
                rgba[offset++] = 0xFF;
            }
        }

        return (rgba, present);
    }
}
