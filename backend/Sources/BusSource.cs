using System.Xml.Linq;
using Microsoft.Extensions.Options;

namespace NewcastleLive.Sources;

/// <summary>Live bus positions from the DfT Bus Open Data Service (SIRI-VM, filtered by bounding box).</summary>
public class BusSource(LiveState state, IOptions<LiveOptions> opt, IHttpClientFactory http, ILogger<BusSource> log) : BackgroundService
{
    readonly LiveOptions _o = opt.Value;
    static readonly XNamespace S = "http://www.siri.org.uk/siri";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_o.Bus.ApiKey))
        {
            if (_o.AllowDemoData) await Demo(ct); else state.Status("bus", "off", "No BODS API key");
            return;
        }
        var client = http.CreateClient(); client.Timeout = TimeSpan.FromSeconds(30);
        var b = _o.BoundingBox;
        var url = FormattableString.Invariant($"{_o.Bus.Url}?boundingBox={b[0]},{b[1]},{b[2]},{b[3]}&api_key={Uri.EscapeDataString(_o.Bus.ApiKey)}");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var stream = await client.GetStreamAsync(url, ct);
                var doc = await XDocument.LoadAsync(stream, LoadOptions.None, ct);
                state.Buses = Parse(doc, DateTimeOffset.UtcNow.AddMinutes(-10));
                state.Status("bus", "live", $"{state.Buses.Count} vehicles");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning("BODS: {Msg}", ex.Message); state.Status("bus", "error", ex.Message); }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, _o.Bus.PollSeconds)), ct);
        }
    }

    public static List<Bus> Parse(XDocument doc, DateTimeOffset notBefore)
    {
        var list = new List<Bus>();
        foreach (var va in doc.Descendants(S + "VehicleActivity"))
        {
            var j = va.Element(S + "MonitoredVehicleJourney"); if (j is null) continue;
            if (DateTimeOffset.TryParse(va.Element(S + "RecordedAtTime")?.Value, out var rec) && rec < notBefore) continue; // parked / stale
            var loc = j.Element(S + "VehicleLocation");
            if (!double.TryParse(loc?.Element(S + "Latitude")?.Value, System.Globalization.CultureInfo.InvariantCulture, out var lat) ||
                !double.TryParse(loc?.Element(S + "Longitude")?.Value, System.Globalization.CultureInfo.InvariantCulture, out var lon)) continue;
            double? bearing = double.TryParse(j.Element(S + "Bearing")?.Value, System.Globalization.CultureInfo.InvariantCulture, out var br) ? br : null;
            var op = j.Element(S + "OperatorRef")?.Value ?? "";
            list.Add(new Bus($"{op}:{j.Element(S + "VehicleRef")?.Value}", lat, lon, bearing,
                j.Element(S + "PublishedLineName")?.Value ?? j.Element(S + "LineRef")?.Value ?? "?", op,
                j.Element(S + "DestinationName")?.Value ?? ""));
        }
        return list;
    }

    async Task Demo(CancellationToken ct)
    {
        var rnd = new Random(11);
        string[] lines = ["Q3", "10", "12", "21", "22", "39", "40", "56", "58", "62", "63", "X9", "X21", "306", "1", "38"];
        string[] dests = ["Newcastle", "Gateshead", "Wallsend", "Metrocentre", "Gosforth", "Sunderland", "Whitley Bay", "Durham"];
        var sims = Enumerable.Range(0, 320).Select(i =>
        {
            // cluster around the centre with a tail out to the suburbs
            double r = Math.Pow(rnd.NextDouble(), 1.6) * 0.16, a = rnd.NextDouble() * Math.PI * 2;
            return (id: $"DEMO:{i}", lat: 54.972 + Math.Sin(a) * r * 0.6, lon: -1.60 + Math.Cos(a) * r,
                    hdg: rnd.NextDouble() * 360, line: lines[rnd.Next(lines.Length)], dest: dests[rnd.Next(dests.Length)]);
        }).ToArray();
        while (!ct.IsCancellationRequested)
        {
            for (int i = 0; i < sims.Length; i++)
            {
                var s = sims[i];
                s.hdg += (rnd.NextDouble() - 0.5) * 40;
                double step = 0.0006 * rnd.NextDouble();
                s.lat += Math.Cos(s.hdg * Math.PI / 180) * step; s.lon += Math.Sin(s.hdg * Math.PI / 180) * step * 1.7;
                if (!_o.InBox(s.lat, s.lon)) s.hdg += 180;
                sims[i] = s;
            }
            state.Buses = sims.Select(s => new Bus(s.id, s.lat, s.lon, (s.hdg % 360 + 360) % 360, s.line, "DEMO", s.dest)).ToList();
            state.Status("bus", "demo", "Simulated buses - add a BODS API key");
            await Task.Delay(4000, ct);
        }
    }
}
