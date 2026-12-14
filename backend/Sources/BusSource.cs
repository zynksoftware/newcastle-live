using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Options;

namespace NewcastleLive.Sources;

/// <summary>Live bus positions from the DfT Bus Open Data Service (SIRI-VM).
/// With an API key: the datafeed API, already cut to our bounding box by the server.
/// Without one: DfT's public all-England download (a ~2.5 MB zip, refreshed every few seconds), cut to the box here.</summary>
public class BusSource(LiveState state, IOptions<LiveOptions> opt, IHttpClientFactory http, ILogger<BusSource> log) : BackgroundService
{
    readonly LiveOptions _o = opt.Value;
    static readonly XNamespace S = "http://www.siri.org.uk/siri";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var client = http.CreateClient(); client.Timeout = TimeSpan.FromSeconds(60);
        var keyed = !string.IsNullOrWhiteSpace(_o.Bus.ApiKey);
        var b = _o.BoundingBox;
        var url = keyed
            ? FormattableString.Invariant($"{_o.Bus.Url}?boundingBox={b[0]},{b[1]},{b[2]},{b[3]}&api_key={Uri.EscapeDataString(_o.Bus.ApiKey)}")
            : _o.Bus.BulkUrl;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var body = new MemoryStream();
                await using (var s = await client.GetStreamAsync(url, ct)) await s.CopyToAsync(body, ct);
                body.Position = 0;
                using var zip = keyed ? null : new ZipArchive(body);
                await using var xml = zip?.Entries[0].Open() ?? body;
                state.Buses = Parse(Activities(xml), DateTimeOffset.UtcNow.AddMinutes(-10), _o.InBox);
                state.Status("bus", "live", $"{state.Buses.Count} vehicles");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning("BODS: {Msg}", ex.Message); state.Status("bus", "error", ex.Message); }
            // ponytail: the keyless download is all of England (~2.5 MB a go, ~7 GB/day at 30 s), so it polls less often. Add a BODS key to cut that to a few KB.
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(keyed ? 10 : 30, _o.Bus.PollSeconds)), ct);
        }
    }

    /// <summary>Streams VehicleActivity elements one at a time, so a 30 MB file never sits in memory as one document.</summary>
    static IEnumerable<XElement> Activities(Stream s)
    {
        using var r = XmlReader.Create(s);
        r.MoveToContent();
        while (!r.EOF)
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "VehicleActivity") yield return (XElement)XNode.ReadFrom(r);
            else r.Read();
    }

    public static List<Bus> Parse(IEnumerable<XElement> activities, DateTimeOffset notBefore, Func<double, double, bool> inBox)
    {
        var list = new List<Bus>();
        foreach (var va in activities)
        {
            var j = va.Element(S + "MonitoredVehicleJourney"); if (j is null) continue;
            if (DateTimeOffset.TryParse(va.Element(S + "RecordedAtTime")?.Value, out var rec) && rec < notBefore) continue; // parked / stale
            var loc = j.Element(S + "VehicleLocation");
            if (!double.TryParse(loc?.Element(S + "Latitude")?.Value, System.Globalization.CultureInfo.InvariantCulture, out var lat) ||
                !double.TryParse(loc?.Element(S + "Longitude")?.Value, System.Globalization.CultureInfo.InvariantCulture, out var lon) ||
                !inBox(lat, lon)) continue;
            double? bearing = double.TryParse(j.Element(S + "Bearing")?.Value, System.Globalization.CultureInfo.InvariantCulture, out var br) ? br : null;
            var op = j.Element(S + "OperatorRef")?.Value ?? "";
            list.Add(new Bus($"{op}:{j.Element(S + "VehicleRef")?.Value}", lat, lon, bearing,
                j.Element(S + "PublishedLineName")?.Value ?? j.Element(S + "LineRef")?.Value ?? "?", op,
                j.Element(S + "DestinationName")?.Value ?? ""));
        }
        return list;
    }
}
