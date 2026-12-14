using System.Text.Json;
using Microsoft.Extensions.Options;

namespace NewcastleLive.Sources;

public class WeatherSource(LiveState state, IOptions<LiveOptions> opt, IHttpClientFactory http, ILogger<WeatherSource> log) : BackgroundService
{
    readonly LiveOptions _o = opt.Value;
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_o.Weather.Url)) { state.Status("weather", "off"); return; }
        var client = http.CreateClient(); client.Timeout = TimeSpan.FromSeconds(15);
        bool demo = false;
        while (!ct.IsCancellationRequested)
        {
            int wait = _o.Weather.PollSeconds;
            try
            {
                using var doc = JsonDocument.Parse(await client.GetStringAsync(_o.Weather.Url, ct));
                var c = doc.RootElement.GetProperty("current");
                int code = (int)(J.Num(c, "weather_code") ?? 0);
                state.Weather = new Weather(J.Num(c, "temperature_2m") ?? 0, J.Num(c, "apparent_temperature") ?? 0,
                    J.Num(c, "wind_speed_10m") ?? 0, (int)(J.Num(c, "wind_direction_10m") ?? 0), J.Num(c, "precipitation") ?? 0, code, Describe(code));
                demo = false; state.Status("weather", "live");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogWarning("Weather: {Msg}", ex.Message); wait = 120;
                if (_o.AllowDemoData && (state.Weather is null || demo)) { demo = true; state.Weather = new Weather(6, 3, 14, 250, 0, 3, "Overcast"); state.Status("weather", "demo", "Weather service not reachable"); }
                else state.Status("weather", "error", ex.Message);
            }
            await Task.Delay(TimeSpan.FromSeconds(wait), ct);
        }
    }
    /// <summary>WMO weather interpretation codes.</summary>
    public static string Describe(int c) => c switch
    {
        0 => "Clear", 1 => "Mainly clear", 2 => "Partly cloudy", 3 => "Overcast", 45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle", 56 or 57 => "Freezing drizzle", 61 => "Light rain", 63 => "Rain", 65 => "Heavy rain",
        66 or 67 => "Freezing rain", 71 => "Light snow", 73 => "Snow", 75 => "Heavy snow", 77 => "Snow grains",
        80 or 81 => "Showers", 82 => "Heavy showers", 85 or 86 => "Snow showers", 95 => "Thunderstorm", 96 or 99 => "Thunderstorm with hail",
        _ => "—"
    };
}
