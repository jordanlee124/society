namespace Society.Game;

/// <summary>The screen area that selects something, in logical pixels.</summary>
public readonly record struct HitBox(ulong Id, double CentreX, double CentreY, double Width, double Height);

/// <summary>Chooses what a click means within one layer. Has no Godot types.</summary>
public static class Picking
{
    /// <summary>The hit with the nearest centre, then the lowest ID, or null.</summary>
    public static ulong? Nearest(IEnumerable<HitBox> boxes, double x, double y)
    {
        (double Distance, ulong Id)? best = null;
        foreach (HitBox box in boxes)
        {
            double dx = x - box.CentreX;
            double dy = y - box.CentreY;
            if (Math.Abs(dx) <= box.Width / 2 && Math.Abs(dy) <= box.Height / 2)
            {
                (double, ulong) hit = (dx * dx + dy * dy, box.Id);
                best = best is { } other && other.CompareTo(hit) <= 0 ? best : hit;
            }
        }

        return best?.Id;
    }
}
