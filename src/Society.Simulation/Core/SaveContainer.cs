using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Society.Simulation;

/// <summary>
/// The save file format: a 60-byte header, then one Brotli stream of canonical state.
/// Knows nothing about what the state means.
/// </summary>
internal static class SaveContainer
{
    public const uint Version = 1;
    public const int HeaderBytes = 60;

    /// <summary>Limit on each byte count in version 1, when writing and when reading.</summary>
    public const long MaxBytes = 1L << 30;

    // Level 4 packs a regional map several times faster than the higher levels.
    private const int BrotliQuality = 4;
    private const int BrotliWindowBits = 22;
    private const int FirstBufferBytes = 1 << 20;

    private static ReadOnlySpan<byte> Magic => "SOCSAVE\0"u8;

    /// <summary>Sizes and digest from a header that passed its own checks.</summary>
    public readonly record struct Header(long CompressedBytes, long PayloadBytes, byte[] Digest)
    {
        public long FileBytes => HeaderBytes + CompressedBytes;
    }

    public static byte[] Pack(ReadOnlySpan<byte> payload, long maxBytes = MaxBytes)
    {
        RequireSize("uncompressed", (ulong)payload.Length, maxBytes);
        var file = new byte[HeaderBytes + BrotliEncoder.GetMaxCompressedLength(payload.Length)];
        if (!BrotliEncoder.TryCompress(
            payload, file.AsSpan(HeaderBytes), out int compressed, BrotliQuality, BrotliWindowBits))
        {
            throw new InvalidOperationException("The canonical state could not be compressed.");
        }

        RequireSize("compressed", (ulong)compressed, maxBytes);
        Magic.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), Version);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(12), (ulong)compressed);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(20), (ulong)payload.Length);
        SHA256.HashData(payload, file.AsSpan(28, SHA256.HashSizeInBytes));
        return file.AsSpan(0, HeaderBytes + compressed).ToArray();
    }

    /// <param name="start">The first bytes of the file, at most <see cref="HeaderBytes"/>.</param>
    /// <param name="fileBytes">Length of the whole file, so that nothing is allocated for a false size.</param>
    public static Header ReadHeader(ReadOnlySpan<byte> start, long fileBytes)
    {
        if (start.Length < HeaderBytes || !start.StartsWith(Magic))
        {
            throw new SaveException(SaveErrors.InvalidHeader, "This is not a Society save, or its header is cut short.");
        }

        uint version = BinaryPrimitives.ReadUInt32LittleEndian(start[8..]);
        if (version != Version)
        {
            throw new SaveException(
                SaveErrors.UnsupportedContainer, $"Expected container version {Version} but found {version}.");
        }

        ulong compressed = BinaryPrimitives.ReadUInt64LittleEndian(start[12..]);
        ulong payload = BinaryPrimitives.ReadUInt64LittleEndian(start[20..]);
        RequireSize("compressed", compressed, MaxBytes);
        RequireSize("uncompressed", payload, MaxBytes);
        var header = new Header((long)compressed, (long)payload, start.Slice(28, SHA256.HashSizeInBytes).ToArray());
        return fileBytes == header.FileBytes
            ? header
            : throw Corrupt($"Expected a file of {header.FileBytes} bytes but found {fileBytes}.");
    }

    /// <summary>Unpacks a stream that must decode to exactly the stated size and digest.</summary>
    public static byte[] Unpack(Header header, ReadOnlySpan<byte> compressed)
    {
        // Grows with real output, so a small file that states a huge size cannot claim memory for it.
        var payload = new byte[Math.Min(header.PayloadBytes, FirstBufferBytes)];
        int read = 0;
        int written = 0;
        using var decoder = new BrotliDecoder();
        while (true)
        {
            OperationStatus status = decoder.Decompress(
                compressed[read..], payload.AsSpan(written), out int consumed, out int produced);
            read += consumed;
            written += produced;
            if (status == OperationStatus.Done)
            {
                break;
            }

            if (status != OperationStatus.DestinationTooSmall)
            {
                throw Corrupt("The compressed stream is broken or cut short.");
            }

            if (payload.Length == header.PayloadBytes)
            {
                throw Corrupt($"The stream holds more than the stated {header.PayloadBytes} bytes.");
            }

            Array.Resize(ref payload, (int)Math.Min(header.PayloadBytes, 2L * payload.Length));
        }

        if (read != compressed.Length || written != header.PayloadBytes)
        {
            throw Corrupt($"Expected {header.PayloadBytes} bytes from {compressed.Length} compressed bytes "
                + $"but found {written} from {read}.");
        }

        return SHA256.HashData(payload).AsSpan().SequenceEqual(header.Digest)
            ? payload
            : throw Corrupt($"Expected digest {Convert.ToHexStringLower(header.Digest)} "
                + $"but found {CanonicalWriter.Digest(payload)}.");
    }

    private static void RequireSize(string name, ulong bytes, long maxBytes)
    {
        if (bytes == 0 || bytes > (ulong)maxBytes)
        {
            throw Corrupt($"The {name} size must be from 1 to {maxBytes} bytes, not {bytes}.");
        }
    }

    private static SaveException Corrupt(string detail) => new(SaveErrors.CorruptSave, detail);
}
