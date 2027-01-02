using Society.Simulation;

namespace Society.Game;

public enum FieldLook
{
    /// <summary>Claimed, with nothing sown.</summary>
    Fallow,
    Sown,
    Tended,
    Ripe,
    Cut,

    /// <summary>Sown, but nothing ripened.</summary>
    Failed,
}

/// <summary>A part of a cell, in fractions of its side.</summary>
public readonly record struct FieldPart(FieldLook Look, double X, double Y, double Width, double Height);

/// <summary>Divides the sown part of a cell by what has been done to it, true to scale. Has no Godot types.</summary>
public static class FieldPicture
{
    private const double CellM2 = 10_000;
    private const double Margin = 0.05;

    /// <summary>Legend names and colours as 0xRRGGBB, for the ground and the rows on it.</summary>
    public static readonly IReadOnlyList<(FieldLook Look, string Name, int Ground, int Rows)> Entries =
    [
        (FieldLook.Fallow, "Field, fallow", 0xBFA878, 0xBFA878),
        (FieldLook.Sown, "Field, sown", 0x8A6238, 0xB9C46A),
        (FieldLook.Tended, "Field, tended", 0x5E9134, 0x3F6B22),
        (FieldLook.Ripe, "Field, ripe", 0xE8B83A, 0xB9811C),
        (FieldLook.Cut, "Field, cut", 0xEFE2B4, 0xBFA565),
        (FieldLook.Failed, "Field, failed crop", 0x8F8475, 0x5F564A),
    ];

    /// <summary>Areas by look. Together they are the sown area, and empty on fallow ground.</summary>
    public static IReadOnlyList<(FieldLook Look, int AreaM2)> Areas(Field field)
    {
        (FieldLook Look, int AreaM2)[] areas = field.SpringRainPercent is null
            ? [(FieldLook.Tended, field.TendedM2), (FieldLook.Sown, field.SownM2 - field.TendedM2)]
            : [(FieldLook.Cut, field.CutM2), (field.RipeGrams == 0 ? FieldLook.Failed : FieldLook.Ripe, field.SownM2 - field.CutM2)];
        return [.. areas.Where(part => part.AreaM2 > 0)];
    }

    /// <summary>
    /// The sown block in the lower part of the cell, clear of the worker at the centre and the label above, cut into its
    /// looks from left to right. Each part covers its true share of the cell.
    /// </summary>
    public static IReadOnlyList<FieldPart> Parts(Field field)
    {
        double share = field.SownM2 / CellM2;
        double width = Math.Max(1 - 2 * Margin, Math.Sqrt(share));
        double height = share / width;
        double x = (1 - width) / 2;
        double y = Math.Max(0, 1 - Margin - height);
        var parts = new List<FieldPart>();
        foreach ((FieldLook look, int area) in Areas(field))
        {
            double part = width * area / field.SownM2;
            parts.Add(new FieldPart(look, x, y, part, height));
            x += part;
        }

        return parts;
    }
}
