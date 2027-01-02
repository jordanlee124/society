namespace Society.Simulation;

/// <summary>
/// One save file with its previous generation beside it as <c>.bak</c>. Every replacement is an atomic rename,
/// so an interrupted write leaves the earlier files usable.
/// </summary>
/// <param name="path">The save file.</param>
/// <param name="simulate">
/// Attaches the program's systems and handlers to a loaded world, which decides what it can continue. It can throw a
/// <see cref="SaveException"/> to refuse a world. Uses <see cref="WorldSimulation.CreateStandard"/> if left out.
/// </param>
/// <param name="definitions">What the saved world was made with. Uses <see cref="Definitions.Standard"/> if left out.</param>
public sealed class SaveSlot(string path, Func<WorldState, WorldSimulation>? simulate = null, Definitions? definitions = null)
{
    private readonly Func<WorldState, WorldSimulation> _simulate = simulate ?? WorldSimulation.CreateStandard;

    public const string Extension = ".society";

    public string Path { get; } = path;

    public string BackupPath => Path + ".bak";

    /// <summary>Runs before each rename with the path about to be replaced. Tests inject failures here.</summary>
    internal Action<string>? BeforeReplace { get; init; }

    /// <summary>
    /// Writes the world's last committed tick, keeping the save it replaces as the backup. Does not check
    /// that this program can continue the world, so a host must refuse to save one it only loaded for inspection.
    /// </summary>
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

                if (keepAs == BackupPath && File.Exists(BackupPath)
                    && PlaceFor(BackupPath) is { } place && place != BackupPath)
                {
                    BeforeReplace?.Invoke(place);
                    File.Move(BackupPath, place, overwrite: true);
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

    /// <summary>
    /// Loads the save for inspection, whether or not this program can continue it. Never falls back to the backup.
    /// </summary>
    public WorldState Read() => Load(Path);

    /// <summary>Loads the save ready to continue. Never falls back to the backup by itself.</summary>
    /// <exception cref="SaveException">It cannot be read, or holds queued work this program cannot resolve.</exception>
    public WorldSimulation Resume() => Resume(Path);

    public WorldSimulation ResumeBackup() => Resume(BackupPath);

    /// <summary>The tick of the backup if this program can continue it, so that a host can offer it.</summary>
    public ulong? BackupTick()
    {
        try
        {
            return ResumeBackup().World.Tick;
        }
        catch (SaveException)
        {
            return null;
        }
    }

    private WorldSimulation Resume(string path)
    {
        WorldSimulation simulation = _simulate(Load(path));
        return simulation.UnsupportedKinds() is { Count: > 0 } kinds
            ? throw new SaveException(SaveErrors.InvalidState,
                $"core: this program cannot resolve the queued {string.Join(", ", kinds)}.")
            : simulation;
    }

    private WorldState Load(string path) => WorldStateReader.Read(ReadPayload(path), definitions ?? Definitions.Standard);

    /// <summary>
    /// Where a save about to be replaced is kept. Only one that this program can continue becomes the backup. A damaged
    /// one is dropped. An intact one that needs another program or build gets a name of its own, so that neither it
    /// nor a playable backup is lost.
    /// </summary>
    private string? PlaceFor(string prior)
    {
        try
        {
            Resume(prior);
            return BackupPath;
        }
        catch (SaveException error) when (error.Code != SaveErrors.Io)
        {
            return IsIntact(prior, error.Code)
                ? OtherBuildPath(File.ReadAllBytes(prior))
                : null;
        }
    }

    /// <summary>A free name, or the one that already holds these bytes after an earlier attempt failed.</summary>
    private string OtherBuildPath(byte[] bytes) =>
        Enumerable.Range(1, int.MaxValue).Select(n => $"{Path}.other-build-{n}")
            .First(place => !File.Exists(place) || File.ReadAllBytes(place).AsSpan().SequenceEqual(bytes));

    private bool IsIntact(string path, string code)
    {
        if (code != SaveErrors.InvalidState)
        {
            return code is SaveErrors.UnsupportedContainer or SaveErrors.UnsupportedSchema
                or SaveErrors.IncompatibleRules or SaveErrors.ContentMismatch;
        }

        // Invalid state is either damage or a sound world with work for another program. Only the second loads.
        try
        {
            Load(path);
            return true;
        }
        catch (SaveException error) when (error.Code == SaveErrors.InvalidState)
        {
            return false;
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
