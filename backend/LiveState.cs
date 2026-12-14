using System.Collections.Concurrent;
using System.Text.Json;

namespace NewcastleLive;

/// <summary>In-memory picture of the city right now. Sources replace whole lists; readers never lock.</summary>
public class LiveState
{
    public volatile IReadOnlyList<Train> Trains = [];
    public volatile IReadOnlyList<StationBoard> Boards = [];
    public volatile IReadOnlyList<Bus> Buses = [];
    public volatile IReadOnlyList<Camera> Cameras = [];
    public volatile IReadOnlyList<TrafficItem> Traffic = [];
    public volatile IReadOnlyList<CarPark> CarParks = [];
    public volatile IReadOnlyList<JourneyTime> JourneyTimes = [];
    public volatile Weather? Weather;
    public readonly ConcurrentDictionary<string, SourceStatus> Sources = new();

    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public void Status(string source, string mode, string message = "") =>
        Sources[source] = new SourceStatus(mode, message, Now);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string SnapshotJson() => JsonSerializer.Serialize(new
    {
        now = Now,
        trains = Trains,
        boards = Boards,
        // id, lat, lon, bearing, line, operator, destination
        buses = Buses.Select(b => new object?[] { b.Id, Math.Round(b.Lat, 5), Math.Round(b.Lon, 5), b.Bearing, b.Line, b.Operator, b.Destination }),
        cameras = Cameras,
        traffic = Traffic,
        carParks = CarParks,
        journeyTimes = JourneyTimes,
        weather = Weather,
        sources = Sources
    }, Json);
}

/// <summary>Tolerant JSON reading: the UTMC spec and the live feed disagree on a few field names and nesting.</summary>
public static class J
{
    /// <summary>Depth-first search for the first property with one of these names (case-insensitive).</summary>
    public static JsonElement? Find(JsonElement el, params string[] names)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in el.EnumerateObject())
                if (names.Any(n => string.Equals(n, p.Name, StringComparison.OrdinalIgnoreCase)) && p.Value.ValueKind != JsonValueKind.Null)
                    return p.Value;
            foreach (var p in el.EnumerateObject())
                if (p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array && Find(p.Value, names) is { } hit) return hit;
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            // newest entry last in UTMC "dynamics"; fall back through the rest
            for (int i = el.GetArrayLength() - 1; i >= 0; i--)
                if (Find(el[i], names) is { } hit) return hit;
        }
        return null;
    }
    public static string Str(JsonElement el, params string[] names) =>
        Find(el, names) is { } v ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()).Trim() : "";
    public static double? Num(JsonElement el, params string[] names)
    {
        if (Find(el, names) is not { } v) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        return double.TryParse(v.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
    }
    public static long? Time(JsonElement el, params string[] names) =>
        DateTimeOffset.TryParse(Str(el, names), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t.ToUnixTimeMilliseconds() : null;
}
