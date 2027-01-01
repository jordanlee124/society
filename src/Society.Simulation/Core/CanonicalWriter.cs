using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Society.Simulation;

/// <summary>
/// Writes the restricted JSON subset of canonical state v1. Object keys must arrive in ordinal order,
/// so an encoder that would produce ambiguous bytes fails instead.
/// </summary>
public sealed class CanonicalWriter
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    private readonly ArrayBufferWriter<byte> _buffer = new();
    private readonly Stack<Scope> _scopes = new();
    private bool _afterKey;
    private bool _rootWritten;

    private sealed class Scope(bool isObject)
    {
        public bool IsObject { get; } = isObject;
        public string? LastKey { get; set; }
        public bool HasItems { get; set; }
    }

    public static void ValidateIdentifier(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        if (!char.IsAsciiLetter(value[0])
            || value.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
        {
            throw new ArgumentException($"'{value}' is not an ASCII identifier.", nameof(value));
        }
    }

    public CanonicalWriter BeginObject() => Begin(isObject: true);

    public CanonicalWriter EndObject() => End(isObject: true);

    public CanonicalWriter BeginArray() => Begin(isObject: false);

    public CanonicalWriter EndArray() => End(isObject: false);

    public CanonicalWriter Key(string key)
    {
        ValidateIdentifier(key);
        if (_afterKey || !_scopes.TryPeek(out Scope? scope) || !scope.IsObject)
        {
            throw new InvalidOperationException($"Key '{key}' is not allowed here.");
        }

        if (scope.LastKey is not null && string.CompareOrdinal(scope.LastKey, key) >= 0)
        {
            throw new InvalidOperationException(
                $"Key '{key}' must be unique and follow '{scope.LastKey}' in ordinal order.");
        }

        if (scope.HasItems)
        {
            Raw(","u8);
        }

        scope.LastKey = key;
        scope.HasItems = true;
        Quoted(key);
        Raw(":"u8);
        _afterKey = true;
        return this;
    }

    public CanonicalWriter Number(long value) => Integer(value);

    public CanonicalWriter Number(ulong value) => Integer(value);

    /// <summary>A number, or null if absent.</summary>
    public CanonicalWriter Optional(ulong? value) => value is { } number ? Number(number) : Null();

    public CanonicalWriter Bool(bool value)
    {
        BeforeValue();
        Raw(value ? "true"u8 : "false"u8);
        return this;
    }

    public CanonicalWriter Null()
    {
        BeforeValue();
        Raw("null"u8);
        return this;
    }

    public CanonicalWriter Text(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        BeforeValue();
        Quoted(value);
        return this;
    }

    public CanonicalWriter Reference(EntityRef value)
    {
        if (value.IsAbsent)
        {
            return Null();
        }

        return BeginObject().Key("id").Number(value.Id).Key("type").Text(value.Type!).EndObject();
    }

    public byte[] ToArray()
    {
        if (!_rootWritten || _scopes.Count > 0)
        {
            throw new InvalidOperationException("The canonical document is incomplete.");
        }

        return _buffer.WrittenSpan.ToArray();
    }

    /// <summary>Embeds a complete canonical document as one value.</summary>
    internal CanonicalWriter Embed(ReadOnlySpan<byte> canonicalValue)
    {
        BeforeValue();
        Raw(canonicalValue);
        return this;
    }

    public static string Digest(ReadOnlySpan<byte> canonicalBytes) =>
        Convert.ToHexStringLower(SHA256.HashData(canonicalBytes));

    private CanonicalWriter Begin(bool isObject)
    {
        BeforeValue();
        _scopes.Push(new Scope(isObject));
        Raw(isObject ? "{"u8 : "["u8);
        return this;
    }

    private CanonicalWriter End(bool isObject)
    {
        if (_afterKey || !_scopes.TryPeek(out Scope? scope) || scope.IsObject != isObject)
        {
            throw new InvalidOperationException("Mismatched end of canonical object or array.");
        }

        _scopes.Pop();
        Raw(isObject ? "}"u8 : "]"u8);
        return this;
    }

    private CanonicalWriter Integer<T>(T value)
        where T : IUtf8SpanFormattable
    {
        BeforeValue();
        Span<byte> digits = _buffer.GetSpan(20);
        value.TryFormat(digits, out int written, default, CultureInfo.InvariantCulture);
        _buffer.Advance(written);
        return this;
    }

    private void BeforeValue()
    {
        if (_scopes.TryPeek(out Scope? scope))
        {
            if (scope.IsObject)
            {
                if (!_afterKey)
                {
                    throw new InvalidOperationException("An object value needs a key.");
                }

                _afterKey = false;
                return;
            }

            if (scope.HasItems)
            {
                Raw(","u8);
            }

            scope.HasItems = true;
            return;
        }

        if (_rootWritten)
        {
            throw new InvalidOperationException("A canonical document has one root value.");
        }

        _rootWritten = true;
    }

    private void Quoted(string value)
    {
        var escaped = new StringBuilder(value.Length + 2).Append('"');
        foreach (char c in value)
        {
            if (c is '"' or '\\')
            {
                escaped.Append('\\').Append(c);
            }
            else if (c < 0x20)
            {
                escaped.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            }
            else
            {
                escaped.Append(c);
            }
        }

        // Strict encoding throws on unpaired surrogates.
        Raw(StrictUtf8.GetBytes(escaped.Append('"').ToString()));
    }

    private void Raw(ReadOnlySpan<byte> bytes) => _buffer.Write(bytes);
}
