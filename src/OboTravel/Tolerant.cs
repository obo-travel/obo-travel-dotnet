using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace OneBookingOnline.OboTravel;

/// <summary>JSON helpers of the wire format.</summary>
internal static class Wire
{
    public static readonly JsonElement EmptyObject = Parse("{}");

    /// <summary>Requests: snake case names, null left out, false and 0 kept.</summary>
    public static readonly JsonSerializerOptions RequestOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    public static JsonObject Arguments(object request) =>
        JsonSerializer.SerializeToNode(request, request.GetType(), RequestOptions) as JsonObject ?? [];

    /// <summary>The wire name of a property: its JsonPropertyName, or else its name in snake case.</summary>
    public static string NameOf(PropertyInfo property) =>
        property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
        ?? JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name);

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

/// <summary>
/// Reads JSON into the result records without ever failing on the shape: unknown
/// fields are ignored, missing ones keep their default, and a value whose JSON type
/// does not fit the property is skipped, so the property keeps its default.
/// </summary>
internal static class Tolerant
{
    private sealed record Member(PropertyInfo Property, string Name, bool AllowsNull);

    private static readonly ConcurrentDictionary<Type, Member[]> Members = new();
    private static readonly NullabilityInfoContext Nullability = new();

    /// <summary>Reads an object of <paramref name="type"/>; anything but a JSON object gives an empty one.</summary>
    public static object Read(Type type, JsonElement element)
    {
        var instance = Create(type);
        if (element.ValueKind == JsonValueKind.Object)
        {
            Fill(instance, element);
        }

        return instance;
    }

    private static object Create(Type type)
    {
        if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null)
        {
            throw new InvalidOperationException($"{type.Name} needs a public parameterless constructor to be read");
        }

        return Activator.CreateInstance(type)!;
    }

    private static Member[] MembersOf(Type type) => Members.GetOrAdd(type, static t =>
    {
        lock (Nullability)
        {
            return t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0)
                .Where(p => p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
                .Select(p => new Member(p, Wire.NameOf(p), AllowsNull(p)))
                .ToArray();
        }
    });

    private static bool AllowsNull(PropertyInfo property)
    {
        if (property.PropertyType.IsValueType)
        {
            return Nullable.GetUnderlyingType(property.PropertyType) is not null;
        }

        return Nullability.Create(property).WriteState != NullabilityState.NotNull;
    }

    private static void Fill(object instance, JsonElement obj)
    {
        foreach (var member in MembersOf(instance.GetType()))
        {
            if (!obj.TryGetProperty(member.Name, out var value) || !TryRead(member.Property.PropertyType, value, out var read))
            {
                continue;
            }

            if (read is null && !member.AllowsNull)
            {
                continue;
            }

            member.Property.SetValue(instance, read);
        }
    }

    private static bool TryRead(Type type, JsonElement e, out object? value)
    {
        value = null;
        var underlying = Nullable.GetUnderlyingType(type);
        if (e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            if (type == typeof(JsonElement))
            {
                value = e.Clone();
                return true;
            }

            return underlying is not null || !type.IsValueType;
        }

        var t = underlying ?? type;
        if (t == typeof(JsonElement))
        {
            value = e.Clone();
            return true;
        }

        if (t == typeof(string))
        {
            value = e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            return value is not null;
        }

        if (t == typeof(bool))
        {
            if (e.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                value = e.GetBoolean();
                return true;
            }

            return false;
        }

        if (e.ValueKind == JsonValueKind.Number && TryReadNumber(t, e, out value))
        {
            return true;
        }

        if (t.IsPrimitive || t == typeof(decimal))
        {
            return false;
        }

        if (e.ValueKind == JsonValueKind.Array && ListItemType(t) is { } itemType)
        {
            var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType))!;
            foreach (var item in e.EnumerateArray())
            {
                if (TryRead(itemType, item, out var read) && read is not null)
                {
                    list.Add(read);
                }
            }

            if (t.IsArray)
            {
                var array = Array.CreateInstance(itemType, list.Count);
                list.CopyTo(array, 0);
                value = array;
            }
            else
            {
                value = list;
            }

            return true;
        }

        if (e.ValueKind == JsonValueKind.Object && DictionaryValueType(t) is { } valueType)
        {
            var map = (System.Collections.IDictionary)Activator.CreateInstance(
                typeof(Dictionary<,>).MakeGenericType(typeof(string), valueType))!;
            var holdsNull = !valueType.IsValueType || Nullable.GetUnderlyingType(valueType) is not null;
            foreach (var property in e.EnumerateObject())
            {
                if (TryRead(valueType, property.Value, out var read))
                {
                    map[property.Name] = read;
                }
                else if (holdsNull)
                {
                    map[property.Name] = null;
                }
            }

            value = map;
            return true;
        }

        if (e.ValueKind == JsonValueKind.Object && t.IsClass && t != typeof(object) &&
            !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null)
        {
            value = Read(t, e);
            return true;
        }

        return false;
    }

    private static bool TryReadNumber(Type t, JsonElement e, out object? value)
    {
        value = null;
        if (t == typeof(double))
        {
            if (e.TryGetDouble(out var d) && double.IsFinite(d))
            {
                value = d;
            }
        }
        else if (t == typeof(float))
        {
            if (e.TryGetDouble(out var d) && double.IsFinite(d) && Math.Abs(d) <= float.MaxValue)
            {
                value = (float)d;
            }
        }
        else if (t == typeof(decimal))
        {
            if (e.TryGetDecimal(out var m))
            {
                value = m;
            }
        }
        else if (t == typeof(long))
        {
            if (WholeNumber(e) is { } n)
            {
                value = n;
            }
        }
        else if (t == typeof(int))
        {
            if (WholeNumber(e) is { } n and >= int.MinValue and <= int.MaxValue)
            {
                value = (int)n;
            }
        }

        return value is not null;
    }

    /// <summary>A whole number; 3.0 counts as 3.</summary>
    private static long? WholeNumber(JsonElement e)
    {
        if (e.TryGetInt64(out var n))
        {
            return n;
        }

        if (e.TryGetDouble(out var d) && d % 1 == 0 && Math.Abs(d) < 9.0e15)
        {
            return (long)d;
        }

        return null;
    }

    private static Type? ListItemType(Type t)
    {
        if (t.IsArray)
        {
            return t.GetElementType();
        }

        if (!t.IsGenericType)
        {
            return null;
        }

        var definition = t.GetGenericTypeDefinition();
        return definition == typeof(IReadOnlyList<>) || definition == typeof(IList<>) || definition == typeof(List<>) ||
               definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyCollection<>) ||
               definition == typeof(ICollection<>)
            ? t.GetGenericArguments()[0]
            : null;
    }

    private static Type? DictionaryValueType(Type t)
    {
        if (!t.IsGenericType)
        {
            return null;
        }

        var definition = t.GetGenericTypeDefinition();
        var args = t.GetGenericArguments();
        return (definition == typeof(IReadOnlyDictionary<,>) || definition == typeof(IDictionary<,>) ||
                definition == typeof(Dictionary<,>)) && args[0] == typeof(string)
            ? args[1]
            : null;
    }
}
