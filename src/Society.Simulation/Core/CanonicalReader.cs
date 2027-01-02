using System.Text.Json;

namespace Society.Simulation;

/// <summary>
/// Reads canonical state fields in their one permitted order and remembers where it is, so that a failure can name
/// the field. Unexpected input throws. The caller proves canonical form by encoding the result again.
/// </summary>
internal ref struct CanonicalReader(ReadOnlySpan<byte> payload)
{
    private Utf8JsonReader _json = new(payload);
    private string _section = "";
    private string _field = "";
    private int _item = -1;

    /// <summary>The field being read, such as <c>terrain.cells[3]</c> or <c>core.pendingCommands[0].kind</c>.</summary>
    public readonly string Where =>
        _section.Length == 0 ? "payload"
        : _section + (_item >= 0 ? $"[{_item}]" : "") + (_field.Length > 0 ? $".{_field}" : "");

    /// <summary>Names the subsystem or collection that the following fields belong to.</summary>
    public void Section(string name)
    {
        _section = name;
        _field = "";
        _item = -1;
    }

    public void BeginObject() => Expect(JsonTokenType.StartObject);

    public void EndObject() => Expect(JsonTokenType.EndObject);

    public void BeginArray() => Expect(JsonTokenType.StartArray);

    public void EndArray() => Expect(JsonTokenType.EndArray);

    /// <summary>Moves to the next item of the section's array, or past its end.</summary>
    public bool NextItem(JsonTokenType start)
    {
        _item++;
        _field = "";
        Advance();
        if (_json.TokenType == JsonTokenType.EndArray)
        {
            _item = -1;
            return false;
        }

        return _json.TokenType == start ? true : throw new JsonException($"expected {start} but found {_json.TokenType}");
    }

    /// <summary>Moves to the next item of an array inside an item of the section's array, or past its end.</summary>
    public bool NextInner(JsonTokenType start)
    {
        Advance();
        return _json.TokenType != JsonTokenType.EndArray
            && (_json.TokenType == start ? true : throw new JsonException($"expected {start} but found {_json.TokenType}"));
    }

    public void Key(string name)
    {
        _field = name;
        Expect(JsonTokenType.PropertyName);
        if (!_json.ValueTextEquals(name))
        {
            throw new JsonException($"expected this field but found '{_json.GetString()}'");
        }
    }

    /// <summary>Moves to the next key of an object whose keys are data, or past its end.</summary>
    public bool NextKey(out string key)
    {
        Advance();
        key = _json.TokenType == JsonTokenType.PropertyName ? _json.GetString()! : "";
        _field = key;
        return _json.TokenType is JsonTokenType.PropertyName or JsonTokenType.EndObject
            ? _json.TokenType == JsonTokenType.PropertyName
            : throw new JsonException($"expected a key but found {_json.TokenType}");
    }

    public ulong Unsigned()
    {
        Expect(JsonTokenType.Number);
        return _json.GetUInt64();
    }

    public long Signed()
    {
        Expect(JsonTokenType.Number);
        return _json.GetInt64();
    }

    public int Int32()
    {
        Expect(JsonTokenType.Number);
        return _json.GetInt32();
    }

    public ulong? OptionalUnsigned()
    {
        Advance();
        return _json.TokenType == JsonTokenType.Null ? null : _json.GetUInt64();
    }

    public string? OptionalText()
    {
        Advance();
        return _json.TokenType is JsonTokenType.Null or JsonTokenType.String
            ? _json.GetString() : throw new JsonException($"expected a string or null but found {_json.TokenType}");
    }

    /// <summary>Opens an object or array, or returns false for null.</summary>
    public bool BeginOptional(JsonTokenType start)
    {
        Advance();
        return _json.TokenType == start || (_json.TokenType == JsonTokenType.Null
            ? false : throw new JsonException($"expected {start} or null but found {_json.TokenType}"));
    }

    /// <summary>Reads an array of unsigned numbers inside an item.</summary>
    public List<ulong> UnsignedArray()
    {
        var values = new List<ulong>();
        BeginArray();
        while (!AtArrayEnd())
        {
            values.Add(_json.GetUInt64());
        }

        return values;
    }

    /// <summary>Reads an array of 32-bit numbers inside an item.</summary>
    public List<int> Int32Array()
    {
        var values = new List<int>();
        BeginArray();
        while (!AtArrayEnd())
        {
            values.Add(_json.GetInt32());
        }

        return values;
    }

    public int? OptionalInt32()
    {
        Advance();
        return _json.TokenType == JsonTokenType.Null ? null : _json.GetInt32();
    }

    /// <summary>Reads an array of references inside an item.</summary>
    public List<EntityRef> ReferenceArray()
    {
        var values = new List<EntityRef>();
        BeginArray();
        while (!AtArrayEnd())
        {
            values.Add(CurrentReference());
        }

        return values;
    }

    public bool Bool()
    {
        Advance();
        return _json.GetBoolean();
    }

    public string Text()
    {
        Expect(JsonTokenType.String);
        return _json.GetString()!;
    }

    /// <summary>Reads one of a few known strings without allocating a copy of it for each use.</summary>
    public string Text(IReadOnlyList<string> known)
    {
        Expect(JsonTokenType.String);
        for (int i = 0; i < known.Count; i++)
        {
            if (_json.ValueTextEquals(known[i]))
            {
                return known[i];
            }
        }

        throw new JsonException($"unknown key '{_json.GetString()}'");
    }

    public EntityRef Reference()
    {
        Advance();
        return _json.TokenType == JsonTokenType.Null ? default : CurrentReference();
    }

    private EntityRef CurrentReference()
    {
        if (_json.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"expected a reference or null but found {_json.TokenType}");
        }

        string field = _field;
        Key("id");
        ulong id = Unsigned();
        Key("type");
        string type = Text();
        EndObject();
        _field = field;
        return new EntityRef(type, id);
    }

    public void End()
    {
        Section("");
        if (_json.Read())
        {
            throw new JsonException("expected the end of the state");
        }
    }

    private bool AtArrayEnd()
    {
        Advance();
        return _json.TokenType == JsonTokenType.EndArray;
    }

    private void Expect(JsonTokenType type)
    {
        Advance();
        if (_json.TokenType != type)
        {
            throw new JsonException($"expected {type} but found {_json.TokenType}");
        }
    }

    private void Advance()
    {
        if (!_json.Read())
        {
            throw new JsonException("the state ends too early");
        }
    }
}
