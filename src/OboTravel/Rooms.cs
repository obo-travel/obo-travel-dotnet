using System.Text.Json;
using System.Text.Json.Serialization;

namespace OneBookingOnline.OboTravel;

/// <summary>One room in a list of rooms: the adults in it and the age (0 to 17) of each child.</summary>
/// <param name="Adults">Adults in this room (1 to 8).</param>
/// <param name="ChildrenAges">The age of each child in this room; empty for none.</param>
public sealed record RoomSpec(int Adults, IReadOnlyList<int>? ChildrenAges = null);

/// <summary>
/// The <c>rooms</c> argument: a number of rooms with the same occupancy each, or the
/// occupancy of each room. An <see cref="int"/> converts to it, so <c>Rooms = 2</c> works.
/// </summary>
[JsonConverter(typeof(RoomsConverter))]
public sealed class Rooms
{
    private Rooms(int? count, IReadOnlyList<RoomSpec>? perRoom)
    {
        Count = count;
        PerRoom = perRoom;
    }

    /// <summary>The number of rooms, or null when <see cref="PerRoom"/> is set.</summary>
    public int? Count { get; }

    /// <summary>The occupancy of each room, or null when <see cref="Count"/> is set.</summary>
    public IReadOnlyList<RoomSpec>? PerRoom { get; }

    /// <summary><paramref name="count"/> rooms (1 to 8), each with the adults and children of the request.</summary>
    /// <param name="count">The number of rooms.</param>
    public static Rooms Of(int count) => new(count, null);

    /// <summary>One <see cref="RoomSpec"/> per room.</summary>
    /// <param name="rooms">The rooms.</param>
    public static Rooms Of(params RoomSpec[] rooms) => new(null, rooms.ToArray());

    /// <summary>A number of rooms.</summary>
    /// <param name="count">The number of rooms.</param>
    public static implicit operator Rooms(int count) => Of(count);

    /// <inheritdoc />
    public override string ToString() =>
        Count is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{PerRoom!.Count} rooms";
}

/// <summary>Writes <see cref="Rooms"/> as a number or as <c>[{"adults": 2, "children": [7]}]</c>.</summary>
internal sealed class RoomsConverter : JsonConverter<Rooms>
{
    public override Rooms Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("rooms are only written");

    public override void Write(Utf8JsonWriter writer, Rooms value, JsonSerializerOptions options)
    {
        if (value.Count is { } count)
        {
            writer.WriteNumberValue(count);
            return;
        }

        writer.WriteStartArray();
        foreach (var room in value.PerRoom!)
        {
            writer.WriteStartObject();
            writer.WriteNumber("adults", room.Adults);
            if (room.ChildrenAges is { Count: > 0 } ages)
            {
                writer.WriteStartArray("children");
                foreach (var age in ages)
                {
                    writer.WriteNumberValue(age);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }
}
