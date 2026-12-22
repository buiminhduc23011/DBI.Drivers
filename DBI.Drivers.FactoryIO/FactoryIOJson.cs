using System.Text.Json;
using DBI.Drivers.Core;

namespace DBI.Drivers.FactoryIO;

internal static class FactoryIOJson
{
    internal static Dictionary<string, FactoryIOTag> Catalog(JsonElement response, int maxTags)
    {
        var tags = new Dictionary<string, FactoryIOTag>(StringComparer.Ordinal);
        foreach (var tag in Array(response, maxTags))
        {
            var id = Identifier(tag);
            var type = Text(tag, "type").ToLowerInvariant() switch
            {
                "bit" => PlcDataType.Bool,
                "int" => PlcDataType.Int32,
                "float" => PlcDataType.Float32,
                _ => throw PlcException.Frame("Unexpected Factory I/O tag type.")
            };
            var kind = Text(tag, "kind").ToLowerInvariant() switch
            {
                "input" => FactoryIOKind.Input,
                "output" => FactoryIOKind.Output,
                _ => throw PlcException.Frame("Unexpected Factory I/O tag kind.")
            };
            var item = new FactoryIOTag(id, Text(tag, "name"), Property(tag, "address").GetInt32(), type, kind,
                Decode(type, Property(tag, "value")), Property(tag, "openCircuit").GetBoolean(),
                Property(tag, "shortCircuit").GetBoolean(), Property(tag, "isForced").GetBoolean(),
                Decode(type, Property(tag, "forcedValue")));
            if (!tags.TryAdd(id, item)) throw PlcException.Frame("Duplicate Factory I/O tag ID.");
        }
        return tags;
    }

    internal static Dictionary<string, (object? Value, PlcError? Error)> Results(JsonElement response,
        IReadOnlyDictionary<string, PlcDataType> expected, bool writing)
    {
        var results = new Dictionary<string, (object? Value, PlcError? Error)>(StringComparer.Ordinal);
        foreach (var item in Array(response, expected.Count))
        {
            string id = Identifier(item);
            if (!expected.TryGetValue(id, out var type) || results.ContainsKey(id))
                throw PlcException.Frame("Unexpected or duplicate Factory I/O response ID.");
            if (item.TryGetProperty("code", out var code))
            {
                if (code.GetUInt32() is not (>= 400 and <= 599) || item.TryGetProperty("value", out _) ||
                    Property(item, "error").ValueKind != JsonValueKind.String)
                    throw PlcException.Frame("Malformed Factory I/O error.");
                results.Add(id, (null, new(PlcErrorKind.Device, "Factory I/O tag error.", code.GetUInt32())));
            }
            else
            {
                if (writing || item.TryGetProperty("error", out _))
                    throw PlcException.Frame("Unexpected Factory I/O result.");
                try { results.Add(id, (Decode(type, Property(item, "value")), null)); }
                catch (PlcException ex) { results.Add(id, (null, ex.Error)); }
            }
        }
        return results;
    }

    internal static bool CanEncode(PlcDataType type, object? value) => (type, value) switch
    {
        (PlcDataType.Bool, bool) or (PlcDataType.Int32, int) => true,
        (PlcDataType.Float32, float f) => float.IsFinite(f),
        _ => false
    };

    internal static Type ClrType(PlcDataType type) => type switch
    {
        PlcDataType.Bool => typeof(bool),
        PlcDataType.Int32 => typeof(int),
        PlcDataType.Float32 => typeof(float),
        _ => typeof(void)
    };

    static object Decode(PlcDataType type, JsonElement value) => (type, value.ValueKind) switch
    {
        (PlcDataType.Bool, JsonValueKind.True or JsonValueKind.False) => value.GetBoolean(),
        (PlcDataType.Int32, JsonValueKind.Number) when value.TryGetInt32(out var n) => n,
        (PlcDataType.Float32, JsonValueKind.Number) when value.TryGetSingle(out var f) && float.IsFinite(f) => f,
        _ => throw PlcException.Conversion("Invalid Factory I/O value or range.")
    };

    static JsonElement.ArrayEnumerator Array(JsonElement data, int limit)
    {
        if (data.ValueKind != JsonValueKind.Array || data.GetArrayLength() > limit)
            throw PlcException.Frame("Invalid Factory I/O response count.");
        return data.EnumerateArray();
    }

    static string Identifier(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) throw PlcException.Frame("Expected Factory I/O JSON object.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in item.EnumerateObject())
            if (seen.Count >= 32 || !seen.Add(property.Name)) throw PlcException.Frame("Invalid JSON fields.");
        string id = Text(item, "id");
        if (string.IsNullOrWhiteSpace(id) || id.Length > 256) throw PlcException.Frame("Invalid Factory I/O ID.");
        return id;
    }

    static JsonElement Property(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) ? value : throw PlcException.Frame("Missing Factory I/O field.");

    static string Text(JsonElement item, string key) =>
        Property(item, key).GetString() ?? throw PlcException.Frame("Invalid Factory I/O text field.");
}
