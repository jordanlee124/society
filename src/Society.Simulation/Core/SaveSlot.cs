namespace Society.Simulation;

/// <summary>
/// One save file with its previous generation beside it as <c>.bak</c>. Every replacement is an atomic rename,
/// so an interrupted write leaves the earlier files usable.
/// </summary>
public sealed class SaveSlot(string path)
{
    public const string Extension = ".society";

    public string Path { get; } = path;

    public string BackupPath => Path + ".bak";

    /// <summary>Runs before each rename with the path about to be replaced. Tests inject failures here.</summary>
    internal Action<string>? BeforeReplace { get; init; }

    /// <summary>Writes the world's last committed tick, keeping the save it replaces as the backup.</summary>
    /// <exception cref="InvalidOperationException">The world is part-way through a step.</exception>
    /// <exception cref="SaveException">Nothing was replaced, or only the backup by an equally good newer save.</exception>
    public void Write(WorldState world)
    {
        ArgumentNullException.ThrowIfNull(world);
        byte[] payload = CanonicalState.Encode(world);
        byte[] file = SaveContainer.Pack(payload);
        InputOutput(() =>
        {
            string temporary = Temporary();
            string temporaryPrior = Temporary();
            try
            {
                WriteDurably(temporary, file);
                Load(temporary);
                string? keepAs = null;
                if (File.Exists(Path))
                {
                    // Judge the copy, so that what is kept is exactly what was checked.
                    WriteDurably(temporaryPrior, File.ReadAllBytes(Path));
                    keepAs = PlaceFor(temporaryPrior);
                }

                if (keepAs is not null)
                {
                    BeforeReplace?.Invoke(keepAs);
                    File.Move(temporaryPrior, keepAs, overwrite: true);
                }

                BeforeReplace?.Invoke(Path);
                File.Move(temporary, Path, overwrite: true);
                return true;
            }
            finally
            {
                DeleteQuietly(temporary);
                DeleteQuietly(temporaryPrior);
            }
        });
    }

    /// <summary>Loads the save into a new world. Never falls back to the backup by itself.</summary>
    public WorldState Read() => Load(Path);

    public WorldState ReadBackup() => Load(BackupPath);

    /// <summary>The tick of the backup if it can be loaded, so that a host can offer it.</summary>
    public ulong? BackupTick()
    {
        try
        {
            return ReadBackup().Tick;
        }
        catch (SaveException)
        {
            return null;
        }
    }

    private static WorldState Load(string path) => WorldStateReader.Read(ReadPayload(path));

    /// <summary>
    /// Where the save being replaced is kept. A usable one becomes the backup and a corrupt one is dropped. An intact
    /// one from another build gets a name of its own, so that updating the game cannot silently destroy it.
    /// </summary>
    private string? PlaceFor(string prior)
    {
        try
        {
            Load(prior);
            return BackupPath;
        }
        catch (SaveException error) when (error.Code is SaveErrors.UnsupportedContainer or SaveErrors.UnsupportedSchema
            or SaveErrors.IncompatibleRules or SaveErrors.ContentMismatch)
        {
            return Enumerable.Range(1, int.MaxValue).Select(n => $"{Path}.other-build-{n}").First(p => !File.Exists(p));
        }
        catch (SaveException error) when (error.Code != SaveErrors.Io)
        {
            return null;
        }
    }

    private static byte[] ReadPayload(string path) => InputOutput(() =>
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var start = new byte[SaveContainer.HeaderBytes];
        int read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        SaveContainer.Header header = SaveContainer.ReadHeader(start.AsSpan(0, read), stream.Length);
        var compressed = new byte[header.CompressedBytes];
        stream.ReadExactly(compressed);
        return SaveContainer.Unpack(header, compressed);
    });

    private static void WriteDurably(string path, byte[] bytes)
    {
        using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private string Temporary() => $"{Path}.{Guid.NewGuid():N}.tmp";

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An orphan is harmless: nothing ever reads a temporary file again.
        }
    }

    private static T InputOutput<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            throw new SaveException(SaveErrors.Io, error.Message, error);
        }
    }
}
