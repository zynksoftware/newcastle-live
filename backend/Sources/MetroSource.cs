using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace NewcastleLive.Sources;

/// <summary>
/// Tyne and Wear Metro. Uses the per-platform arrivals feed behind the Nexus Pop app
/// (GET {base}times/{station}/{platform}). That feed is NOT a published open API: keep polling gentle and
/// get Nexus's agreement before relying on it. Train positions are inferred from each train's last
/// reported station event, which is why trains hop station to station rather than glide on GPS.
/// </summary>
public partial class MetroSource(LiveState state, IOptions<LiveOptions> opt, IHttpClientFactory http,
    IHostEnvironment env, ILogger<MetroSource> log) : BackgroundService
{
    record Platform(int Number, string Towards);
    record Station(string Code, string Name, double Lat, double Lon, List<Platform> Platforms);
    record StationFile(List<Station> Stations, Dictionary<string, List<string>> Lines);

    readonly LiveOptions _o = opt.Value;
    Dictionary<string, Station> _st = new();
    Dictionary<string, List<string>> _lines = new();
    readonly Dictionary<string, Train> _trains = new();
    readonly Dictionary<string, long> _seen = new();
    readonly Dictionary<string, StationBoard> _boards = new();
    static readonly TimeZoneInfo Uk = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    [GeneratedRegex(@"^(.*?)\s+Platform\s+(\d+)\s*$", RegexOptions.IgnoreCase)] private static partial Regex LocRx();
    static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var file = JsonSerializer.Deserialize<StationFile>(
            await File.ReadAllTextAsync(Path.Combine(env.ContentRootPath, "Data", "metro-stations.json"), ct), LiveState.Json)!;
        _st = file.Stations.ToDictionary(s => s.Code);
        _lines = file.Lines;
        if (!_o.Metro.Enabled) { state.Status("metro", "off"); return; }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (await LiveCycle(ct)) continue;
                if (!_o.AllowDemoData) { state.Status("metro", "error", "Metro feed unreachable"); await Task.Delay(60_000, ct); continue; }
                log.LogWarning("Metro feed unreachable - showing DEMO trains for 10 minutes, then retrying");
                await DemoFor(TimeSpan.FromMinutes(10), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { log.LogError(ex, "Metro loop"); await Task.Delay(15_000, ct); }
        }
    }

    // ---------------- live ----------------
    async Task<bool> LiveCycle(CancellationToken ct)
    {
        var client = http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(_o.Metro.UserAgent);
        int ok = 0, fail = 0;
        var codes = _o.Metro.Stations.Length > 0 ? _o.Metro.Stations : _st.Keys.ToArray();
        foreach (var code in codes)
        {
            if (!_st.TryGetValue(code, out var s)) continue;
            var plats = new List<PlatformBoard>();
            foreach (var p in s.Platforms)
            {
                try
                {
                    var json = await client.GetStringAsync($"{_o.Metro.BaseUrl}times/{code}/{p.Number}", ct);
                    using var doc = JsonDocument.Parse(json);
                    var deps = new List<Departure>();
                    foreach (var t in doc.RootElement.EnumerateArray())
                    {
                        var trn = J.Str(t, "trn"); if (trn == "") continue;
                        var dest = J.Str(t, "destination");
                        deps.Add(new Departure(trn, dest, (int)(J.Num(t, "dueIn") ?? 0)));
                        Observe(trn, dest, J.Str(t, "lastEvent"), J.Str(t, "lastEventLocation"), J.Str(t, "lastEventTime"));
                    }
                    plats.Add(new PlatformBoard(p.Number, p.Towards, deps.OrderBy(d => d.DueIn).Take(4).ToList()));
                    ok++;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { fail++; log.LogDebug("Metro {Code}/{P}: {Msg}", code, p.Number, ex.Message); }
                if (ok == 0 && fail >= 4) return false;          // nothing works: give up this cycle quickly
                await Task.Delay(_o.Metro.RequestGapMs, ct);
            }
            if (plats.Count > 0) _boards[code] = new StationBoard(code, s.Name, plats, LiveState.Now);
            Publish("live", $"{ok} platform reads OK, {fail} failed");
        }
        return ok > 0;
    }

    void Observe(string trn, string dest, string ev, string loc, string time)
    {
        long when = DateTime.TryParse(time, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var local)
            ? new DateTimeOffset(local, Uk.GetUtcOffset(local)).ToUnixTimeMilliseconds() : LiveState.Now;
        _seen[trn] = LiveState.Now;
        if (_trains.TryGetValue(trn, out var old) && old.EventTime > when) return;
        var here = Locate(loc); if (here is null) return;
        var (line, next) = Route(here, dest);
        _trains[trn] = new Train(trn, line, dest, ev.ToUpperInvariant(), here.Name, here.Lat, here.Lon, next?.Lat, next?.Lon, when);
    }

    Station? Locate(string loc)
    {
        var m = LocRx().Match(loc);
        var name = Norm(m.Success ? m.Groups[1].Value : loc);
        int plat = m.Success ? int.Parse(m.Groups[2].Value) : 0;
        if (name == "monument") return _st[plat >= 3 ? "MTW" : "MTS"];
        return _st.Values.FirstOrDefault(s => Norm(s.Name) == name);
    }

    /// <summary>Which line the train is on and the next station towards its destination.</summary>
    (string line, Station? next) Route(Station here, string dest)
    {
        var d = Norm(dest.Split(" via ")[0]);
        string fallback = d is "airport" or "southhylton" ? "green" : "yellow";
        foreach (var (line, path) in _lines.OrderByDescending(l => l.Key == fallback))
        {
            int i = path.IndexOf(here.Code);
            int j = path.FindIndex(c => Norm(_st[c].Name) == d);
            if (i < 0 || j < 0 || i == j) continue;
            return (line, _st[path[i + Math.Sign(j - i)]]);
        }
        return (fallback, null);
    }

    void Publish(string mode, string msg)
    {
        long cutoff = LiveState.Now - 8 * 60_000;
        foreach (var k in _seen.Where(k => k.Value < cutoff).Select(k => k.Key).ToList()) { _seen.Remove(k); _trains.Remove(k); }
        state.Trains = _trains.Values.OrderBy(t => t.Trn).ToList();
        state.Boards = _boards.Values.ToList();
        state.Status("metro", mode, msg);
    }

    // ---------------- demo ----------------
    async Task DemoFor(TimeSpan span, CancellationToken ct)
    {
        _trains.Clear(); _seen.Clear(); _boards.Clear();
        var rnd = new Random(7);
        var sims = new List<(string trn, string line, int idx, int dir, long evt, bool moving)>();
        int n = 101;
        foreach (var (line, path) in _lines)
            for (int k = 0; k < 14; k++)
                sims.Add(((n++).ToString(), line, rnd.Next(path.Count), rnd.Next(2) * 2 - 1, LiveState.Now - rnd.Next(100_000), rnd.Next(2) == 0));
        var until = DateTime.UtcNow + span;
        while (DateTime.UtcNow < until)
        {
            long now = LiveState.Now;
            for (int i = 0; i < sims.Count; i++)
            {
                var s = sims[i]; var path = _lines[s.line];
                if (s.moving && now - s.evt > 100_000) { s.idx += s.dir; s.moving = false; s.evt = now; }
                else if (!s.moving && now - s.evt > 25_000) { s.moving = true; s.evt = now; }
                if (s.idx <= 0) { s.idx = 0; s.dir = 1; } else if (s.idx >= path.Count - 1) { s.idx = path.Count - 1; s.dir = -1; }
                sims[i] = s;
                var here = _st[path[s.idx]]; var next = _st[path[s.idx + s.dir]];
                var dest = _st[s.dir > 0 ? path[^1] : path[0]].Name;
                _trains[s.trn] = new Train(s.trn, s.line, dest, s.moving ? "DEPARTED" : "ARRIVED", here.Name, here.Lat, here.Lon, next.Lat, next.Lon, s.evt);
                _seen[s.trn] = now;
            }
            foreach (var code in _o.Metro.Stations.Where(_st.ContainsKey))
            {
                var st = _st[code];
                _boards[code] = new StationBoard(code, st.Name, st.Platforms.Select((p, pi) => new PlatformBoard(p.Number, p.Towards,
                    sims.Where(s => _lines[s.line].Contains(code) && (s.dir > 0) == (pi == 0)
                                    && (_lines[s.line].IndexOf(code) - s.idx) * s.dir > 0)
                        .Select(s => new Departure(s.trn, _st[s.dir > 0 ? _lines[s.line][^1] : _lines[s.line][0]].Name,
                            Math.Abs(_lines[s.line].IndexOf(code) - s.idx) * 2))
                        .OrderBy(d => d.DueIn).Take(4).ToList())).ToList(), now);
            }
            Publish("demo", "Simulated trains - Metro feed not reachable");
            await Task.Delay(5000, ct);
        }
        _trains.Clear(); _seen.Clear(); _boards.Clear();
    }
}
