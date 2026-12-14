using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace NewcastleLive.Sources;

/// <summary>
/// Tyne and Wear UTMC Open Data Service (netraveldata.co.uk, API v2, HTTP Basic auth):
/// CCTV, incidents, accidents, roadworks, events, car parks and ANPR journey times.
/// </summary>
public class UtmcSource(LiveState state, IOptions<LiveOptions> opt, IHttpClientFactory http, ILogger<UtmcSource> log) : BackgroundService
{
    readonly LiveOptions _o = opt.Value;
    readonly ConcurrentDictionary<string, string> _camImage = new();                       // camera id -> image URL
    readonly ConcurrentDictionary<string, (long at, byte[] bytes, string type)> _camCache = new();
    readonly Dictionary<string, int> _best = new();                                        // quietest journey time seen per link
    JsonElement[] _cctvStatic = [], _parkStatic = [], _jtStatic = [];
    public bool IsDemo { get; private set; }

    HttpClient Client()
    {
        var c = http.CreateClient(); c.Timeout = TimeSpan.FromSeconds(30);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_o.Utmc.Username}:{_o.Utmc.Password}")));
        return c;
    }
    async Task<JsonElement[]> Get(HttpClient c, string path, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await c.GetStringAsync(_o.Utmc.BaseUrl.TrimEnd('/') + "/" + path, ct));
        return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray() : [];
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_o.Utmc.Username))
        {
            if (_o.AllowDemoData) { IsDemo = true; await Demo(ct); } else state.Status("utmc", "off", "No UTMC credentials");
            return;
        }
        var c = Client();
        DateTime nextStatic = DateTime.MinValue, nextTraffic = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (DateTime.UtcNow >= nextStatic)
                {
                    _cctvStatic = await Get(c, "cctv/static", ct);
                    _parkStatic = await Get(c, "carpark/static", ct);
                    _jtStatic = await Get(c, "journeytime/static", ct);
                    nextStatic = DateTime.UtcNow.AddHours(1);
                }
                await Dynamic(c, ct);
                if (DateTime.UtcNow >= nextTraffic)
                {
                    await TrafficFeeds(c, ct);
                    nextTraffic = DateTime.UtcNow.AddSeconds(Math.Max(60, _o.Utmc.TrafficSeconds));
                }
                state.Status("utmc", "live", $"{state.Cameras.Count} cameras, {state.Traffic.Count} traffic items");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning("UTMC: {Msg}", ex.Message); state.Status("utmc", "error", ex.Message); }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(30, _o.Utmc.DynamicSeconds)), ct);
        }
    }

    static string Id(JsonElement e) => J.Str(e, "systemCodeNumber");
    static string Name(JsonElement e) { var s = J.Str(e, "shortDescription"); return s != "" ? s : J.Str(e, "longDescription"); }

    async Task Dynamic(HttpClient c, CancellationToken ct)
    {
        // cameras
        var dyn = (await Get(c, "cctv/dynamic", ct)).GroupBy(Id).ToDictionary(g => g.Key, g => g.Last());
        var cams = new List<Camera>();
        foreach (var s in _cctvStatic)
        {
            var id = Id(s);
            if (!dyn.TryGetValue(id, out var d) || J.Num(s, "latitude") is not { } lat || J.Num(s, "longitude") is not { } lon || !_o.InBox(lat, lon)) continue;
            var img = J.Str(d, "image"); if (img == "") continue;
            _camImage[id] = img;
            cams.Add(new Camera(id, Name(s), lat, lon, J.Time(d, "lastUpdated") ?? 0));
        }
        long fresh = LiveState.Now - 30 * 60_000;      // hide cameras that have stopped updating
        state.Cameras = cams.Where(k => k.Updated == 0 || k.Updated > fresh).OrderBy(k => k.Name).ToList();

        // car parks
        dyn = (await Get(c, "carpark/dynamic", ct)).GroupBy(Id).ToDictionary(g => g.Key, g => g.Last());
        state.CarParks = _parkStatic.Where(s => dyn.ContainsKey(Id(s)) && J.Num(s, "latitude") is { } la && J.Num(s, "longitude") is { } lo && _o.InBox(la, lo))
            .Select(s =>
            {
                var d = dyn[Id(s)];
                return new CarPark(Id(s), Name(s), J.Num(s, "latitude")!.Value, J.Num(s, "longitude")!.Value,
                    (int?)J.Num(s, "capacity", "carParkCapacity"), (int?)J.Num(d, "occupancy"), J.Str(d, "stateDescription"));
            }).OrderBy(p => p.Name).ToList();

        // journey times
        dyn = (await Get(c, "journeytime/dynamic", ct)).GroupBy(Id).ToDictionary(g => g.Key, g => g.Last());
        var jts = new List<JourneyTime>();
        foreach (var s in _jtStatic)
        {
            var id = Id(s);
            if (!dyn.TryGetValue(id, out var d) || J.Num(d, "linkTravelTime") is not { } secs || secs <= 0) continue;
            if (J.Num(s, "latitude") is { } la && J.Num(s, "longitude") is { } lo && !_o.InBox(la, lo)) continue;
            int t = (int)secs;
            _best[id] = _best.TryGetValue(id, out var b) ? Math.Min(b, t) : t;
            jts.Add(new JourneyTime(id, Name(s), t, _best[id]));
        }
        state.JourneyTimes = jts;
    }

    async Task TrafficFeeds(HttpClient c, CancellationToken ct)
    {
        var items = new List<TrafficItem>();
        long now = LiveState.Now;
        foreach (var (path, kind) in new[] { ("traffic/incident", "incident"), ("traffic/accident", "accident"), ("traffic/roadwork", "roadwork"), ("traffic/event", "event") })
        {
            JsonElement[] rows;
            try { rows = await Get(c, path, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { log.LogWarning("UTMC {Path}: {Msg}", path, ex.Message); continue; }
            foreach (var e in rows)
            {
                if (J.Num(e, "latitude") is not { } lat || J.Num(e, "longitude") is not { } lon || !_o.InBox(lat, lon)) continue;
                long? start = J.Time(e, "incidentTime", "accidentTime") ?? J.Time(e, "startTime") ?? J.Time(e, "creationDate");
                long? end = J.Time(e, "endTime");
                if (end is { } en && en < now) continue;                               // finished
                if (kind is "roadwork" or "event" && start is { } st && st > now + 6 * 3600_000) continue; // not started yet
                items.Add(new TrafficItem(Id(e), kind,
                    J.Str(e, "incidentTypeDescription", "accidentTypeDescription", "roadworksTypeDescription", "eventTypeDescription", "type"),
                    J.Str(e, "shortDescription"), J.Str(e, "longDescription"), J.Str(e, "locationDescription"),
                    lat, lon, J.Str(e, "severityTypeRefDescription"), start, end));
            }
        }
        static int Sev(string s) => s.ToLowerInvariant() switch { "high" => 0, "medium" => 1, _ => 2 };
        static int Kind(string k) => k switch { "accident" => 0, "incident" => 1, "event" => 2, _ => 3 };
        state.Traffic = items.OrderBy(i => Kind(i.Kind)).ThenBy(i => Sev(i.Severity)).ThenByDescending(i => i.Start ?? 0).Take(400).ToList();
    }

    /// <summary>Camera stills are fetched server-side so the UTMC login never reaches the browser.</summary>
    public async Task<(byte[] bytes, string type)?> CameraImage(string id, CancellationToken ct)
    {
        if (IsDemo) return state.Cameras.FirstOrDefault(c => c.Id == id) is { } cam ? (Encoding.UTF8.GetBytes(DemoSvg(cam.Name)), "image/svg+xml") : null;
        if (!_camImage.TryGetValue(id, out var url)) return null;
        if (_camCache.TryGetValue(id, out var hit) && hit.at > LiveState.Now - 45_000) return (hit.bytes, hit.type);
        if (!Uri.TryCreate(new Uri(_o.Utmc.BaseUrl), url, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        // only ever send the UTMC login to the UTMC host
        var c = uri.Host.Equals(new Uri(_o.Utmc.BaseUrl).Host, StringComparison.OrdinalIgnoreCase) ? Client() : http.CreateClient();
        c.Timeout = TimeSpan.FromSeconds(15);
        using var resp = await c.GetAsync(uri, ct);
        if (!resp.IsSuccessStatusCode) return hit.bytes is null ? null : (hit.bytes, hit.type);
        var type = resp.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
        if (!type.StartsWith("image/")) return null;
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        _camCache[id] = (LiveState.Now, bytes, type);
        return (bytes, type);
    }

    // ---------------- demo ----------------
    static string DemoSvg(string name) => $"""
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 360"><defs><linearGradient id="g" x1="0" y1="0" x2="0" y2="1">
        <stop offset="0" stop-color="#1b2236"/><stop offset="1" stop-color="#0b0f1a"/></linearGradient></defs>
        <rect width="640" height="360" fill="url(#g)"/><path d="M250 360 L310 150 L330 150 L390 360Z" fill="#232b40"/>
        <path d="M319 170v30M319 225v40M319 295v50" stroke="#55607a" stroke-width="4"/>
        <text x="320" y="70" fill="#8ea0c4" font-family="sans-serif" font-size="22" text-anchor="middle">DEMO CAMERA</text>
        <text x="320" y="104" fill="#e8edf7" font-family="sans-serif" font-size="26" text-anchor="middle">{System.Net.WebUtility.HtmlEncode(name)}</text></svg>
        """;

    async Task Demo(CancellationToken ct)
    {
        (string n, double la, double lo)[] cams =
        [
            ("A167 Tyne Bridge", 54.9680, -1.6063), ("A189 Redheugh Bridge", 54.9620, -1.6180), ("A167(M) Central Motorway", 54.9768, -1.6075),
            ("A1 Western Bypass - Metrocentre", 54.9585, -1.6670), ("A1058 Coast Road - Heaton", 54.9885, -1.5790), ("B1318 Great North Road - Gosforth", 55.0080, -1.6200),
            ("A184 Felling Bypass", 54.9540, -1.5750), ("A695 Scotswood Road", 54.9655, -1.6480), ("A167 Cowgate Roundabout", 54.9905, -1.6490),
            ("A19 Tyne Tunnel approach", 54.9930, -1.4860), ("A186 Barrack Road", 54.9765, -1.6235), ("A1018 Wearmouth Bridge", 54.9100, -1.3825)
        ];
        (string n, double la, double lo, int cap)[] parks =
        [
            ("Eldon Square", 54.9752, -1.6170, 497), ("Eldon Garden", 54.9757, -1.6190, 449), ("Grainger Town", 54.9700, -1.6200, 409),
            ("Manors", 54.9735, -1.6055, 484), ("Dean Street", 54.9697, -1.6095, 257), ("Quayside", 54.9705, -1.5990, 499), ("Claremont Road", 54.9815, -1.6165, 250)
        ];
        string[] links = ["A167 Tyne Bridge northbound", "A1 Western Bypass southbound", "A1058 Coast Road westbound", "A184 Felling Bypass westbound",
            "A189 Redheugh Bridge northbound", "B1318 Great North Road southbound", "A19 Tyne Tunnel southbound", "A695 Scotswood Road eastbound"];
        var rnd = new Random(3);
        long now0 = LiveState.Now;
        state.Traffic =
        [
            new("D1", "incident", "Congestion", "DEMO: Queueing traffic on A167 Tyne Bridge northbound", "Example incident - not real.", "Tyne Bridge", 54.9680, -1.6063, "Medium", now0 - 25 * 60_000, null),
            new("D2", "accident", "Collision", "DEMO: Collision on A1 Western Bypass at Metrocentre, one lane closed", "Example incident - not real.", "A1 J71", 54.9585, -1.6670, "High", now0 - 12 * 60_000, null),
            new("D3", "roadwork", "Roadworks", "DEMO: Lane closure on A1058 Coast Road for resurfacing", "Example roadworks - not real.", "Coast Road", 54.9885, -1.5790, "Low", now0 - 86400_000, now0 + 5 * 86400_000),
            new("D4", "roadwork", "Roadworks", "DEMO: Temporary signals on Scotswood Road", "Example roadworks - not real.", "Scotswood Road", 54.9655, -1.6480, "Low", now0 - 3 * 86400_000, now0 + 86400_000),
            new("D5", "event", "Event", "DEMO: Event traffic near St James' Park this evening", "Example event - not real.", "St James' Park", 54.9756, -1.6217, "Medium", now0, now0 + 4 * 3600_000),
        ];
        var baseSecs = links.Select(_ => rnd.Next(180, 520)).ToArray();
        var occ = parks.Select(p => rnd.Next(p.cap / 4, p.cap)).ToArray();
        while (!ct.IsCancellationRequested)
        {
            state.Cameras = cams.Select((k, i) => new Camera($"DEMO{i}", k.n, k.la, k.lo, LiveState.Now)).ToList();
            for (int i = 0; i < occ.Length; i++) occ[i] = Math.Clamp(occ[i] + rnd.Next(-6, 7), 5, parks[i].cap);
            state.CarParks = parks.Select((p, i) => new CarPark($"DEMO{i}", p.n, p.la, p.lo, p.cap, occ[i], occ[i] > p.cap * 0.95 ? "FULL" : "SPACES")).ToList();
            state.JourneyTimes = links.Select((l, i) => new JourneyTime($"DEMO{i}", l, (int)(baseSecs[i] * (1 + rnd.NextDouble() * (i % 3 == 0 ? 0.9 : 0.25))), baseSecs[i])).ToList();
            state.Status("utmc", "demo", "Example cameras, incidents, car parks and journey times - add UTMC credentials");
            await Task.Delay(15_000, ct);
        }
    }
}
