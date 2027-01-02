using Society.Simulation;

namespace Society.Game;

/// <summary>Text about a claimed field and its crop. Has no Godot types.</summary>
public static class FieldReadout
{
    /// <summary>How far this year's crop has come.</summary>
    public static string State(Field field) => field switch
    {
        { SownM2: 0 } => "Fallow",
        { SpringRainPercent: null, TendedM2: 0 } => "Sown",
        { SpringRainPercent: null } => field.TendedM2 < field.SownM2 ? "Partly tended" : "Tended",
        { RipeGrams: 0 } => "Failed",
        { CutM2: 0 } => "Ripe",
        _ => field.CutM2 < field.SownM2 ? "Partly cut" : "Cut",
    };

    /// <summary>Progress against the area that a household can sow in a year, and the grain that came of it.</summary>
    public static IReadOnlyList<(string Label, string Value)> Progress(FieldView view)
    {
        Field field = view.Field;
        return
        [
            ("Crop", State(field)),
            ("Sown", Area(field.SownM2)),
            ("Tended", Area(field.TendedM2)),
            ("Cut", Area(field.CutM2)),
            // Fixed in July for the whole sown area, and not reduced as it is cut.
            ("Ripened", field.SpringRainPercent is null ? "Nothing yet" : Amount.Kilograms(field.RipeGrams)),
            ("Grain at field", Amount.Kilograms(field.StoredGrams)),
        ];

        string Area(int area) => $"{Amount.Number(area)} of {Amount.Number(view.TargetM2)} m²";
    }
}
