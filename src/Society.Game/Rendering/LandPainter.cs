using System;
using Godot;
using Society.Simulation;

namespace Society.Game;

/// <summary>Draws claimed fields and felled woods over the terrain image. Seen close up only.</summary>
public static class LandPainter
{
    private const int Glades = 25;
    private const int GladesPerSide = 5;

    private static readonly Color Boundary = Color.FromHtml("5b3d22");

    /// <param name="cell">The whole cell on screen.</param>
    public static void DrawField(Control layer, Rect2 cell, Field field)
    {
        layer.DrawRect(cell, Rgb(FieldPicture.Entries[0].Ground) with { A = 0.55f });
        foreach (FieldPart part in FieldPicture.Parts(field))
        {
            DrawCrop(layer, new Rect2(
                cell.Position + cell.Size * new Vector2((float)part.X, (float)part.Y),
                cell.Size * new Vector2((float)part.Width, (float)part.Height)), part.Look, Mathf.Max(cell.Size.X / 30, 4));
        }

        float width = Mathf.Clamp(cell.Size.X / 40, 1.5f, 4);
        layer.DrawRect(cell.Grow(-width / 2), Boundary, false, width);
    }

    public static void DrawFieldSwatch(Control swatch, FieldLook look)
    {
        var area = new Rect2(Vector2.Zero, swatch.Size);
        if (look == FieldLook.Fallow)
        {
            swatch.DrawRect(area, Rgb(FieldPicture.Entries[0].Ground));
        }
        else
        {
            DrawCrop(swatch, area, look, 5);
        }

        swatch.DrawRect(area.Grow(-1), Boundary, false, 2);
    }

    /// <summary>Opens glades in the forest in step with the lost timber. A cell always loses the same ones first.</summary>
    public static void DrawThinWood(Control layer, Rect2 cell, int index, double lost)
    {
        Color grass = Rgb(TerrainPalette.RgbOf(Biomes.Grass));
        layer.DrawRect(cell, grass with { A = (float)(0.5 * lost) });
        float step = cell.Size.X / GladesPerSide;
        int count = (int)Math.Ceiling(lost * Glades);
        for (int i = 0; i < count; i++)
        {
            // Seven has no factor in common with the number of glades, so each place comes up once.
            int place = (int)((index * 11L + i * 7) % Glades);
            int mix = (int)((index * 7919L + place * 104_729L) % 1_000);
            var centre = new Vector2(
                (place % GladesPerSide + 0.35f + 0.3f * (mix % 10) / 9) * step,
                (place / GladesPerSide + 0.35f + 0.3f * (mix / 10 % 10) / 9) * step) + cell.Position;
            // A few trees fewer than one glade holds show as a smaller glade.
            float size = (float)Math.Min(1, lost * Glades - i);
            layer.DrawCircle(centre, step * (0.3f + 0.25f * size), grass, true, -1, true);
            if (step >= 12)
            {
                layer.DrawCircle(centre, step * 0.08f, Color.FromHtml("8a6238"), true, -1, true);
            }
        }
    }

    public static void DrawThinWoodSwatch(Control swatch)
    {
        foreach (Vector2 at in new[] { new Vector2(0.2f, 0.35f), new Vector2(0.5f, 0.7f), new Vector2(0.8f, 0.3f) })
        {
            swatch.DrawCircle(at * swatch.Size, 4, Rgb(TerrainPalette.RgbOf(Biomes.Grass)), true, -1, true);
        }
    }

    private static void DrawCrop(Control layer, Rect2 area, FieldLook look, float spacing)
    {
        (_, _, int ground, int rows) = FieldPicture.Entries[(int)look];
        layer.DrawRect(area, Rgb(ground));
        // Too small to tell rows apart.
        if (area.Size.Y < 10)
        {
            return;
        }

        for (float x = area.Position.X + spacing / 2; x < area.End.X; x += spacing)
        {
            layer.DrawLine(new Vector2(x, area.Position.Y + 1), new Vector2(x, area.End.Y - 1), Rgb(rows), spacing * 0.35f);
        }
    }

    private static Color Rgb(int rgb) => Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8 & 0xFF), (byte)(rgb & 0xFF));
}
