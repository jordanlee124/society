namespace Society.Simulation;

/// <summary>Stable codes for why a save cannot be written or loaded. See docs/save-contract.md.</summary>
public static class SaveErrors
{
    public const string Io = "io-error";
    public const string InvalidHeader = "invalid-header";
    public const string UnsupportedContainer = "unsupported-container";
    public const string CorruptSave = "corrupt-save";
    public const string UnsupportedSchema = "unsupported-schema";
    public const string IncompatibleRules = "incompatible-rules";
    public const string ContentMismatch = "content-mismatch";
    public const string InvalidState = "invalid-state";

    /// <summary>What the player can do about a failure.</summary>
    public static string ActionFor(string code) => code switch
    {
        Io => "Check the path, permissions and free space.",
        InvalidHeader => "Select a Society save or recover the backup.",
        UnsupportedContainer => "Open it with a build that supports that container.",
        CorruptSave => "Recover the backup.",
        UnsupportedSchema => "Use the build with the matching state schema.",
        IncompatibleRules => "Use the build with the matching simulation rules.",
        ContentMismatch => "Restore the matching data set.",
        InvalidState => "Report the failing field and try the backup.",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown save error."),
    };
}

/// <summary>A save that was refused. The live world is unchanged.</summary>
public sealed class SaveException(string code, string detail, Exception? cause = null)
    : Exception($"{code}: {detail}", cause)
{
    /// <summary>One of <see cref="SaveErrors"/>.</summary>
    public string Code { get; } = code;

    public string Detail { get; } = detail;
}
