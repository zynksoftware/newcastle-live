using Microsoft.Extensions.Options;
using NewcastleLive;
using NewcastleLive.Sources;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<LiveOptions>(builder.Configuration.GetSection("NewcastleLive"));
builder.Services.AddSingleton<LiveState>();
builder.Services.AddSingleton<Speech>();
builder.Services.AddHttpClient();
builder.Services.AddSingleton<UtmcSource>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UtmcSource>());
builder.Services.AddHostedService<MetroSource>();
builder.Services.AddHostedService<BusSource>();
builder.Services.AddHostedService<WeatherSource>();
builder.Services.AddCors();

var app = builder.Build();
var o = app.Services.GetRequiredService<IOptions<LiveOptions>>().Value;
if (o.CorsOrigins.Length > 0) app.UseCors(p => p.WithOrigins(o.CorsOrigins).AllowAnyHeader().AllowAnyMethod());

var api = app.MapGroup("/api");

// Static settings + reference data the front end needs once at start-up.
api.MapGet("/config", (IHostEnvironment env, Speech speech) => Results.Text($$"""
    {"title":{{System.Text.Json.JsonSerializer.Serialize(o.Title)}},"footer":{{System.Text.Json.JsonSerializer.Serialize(o.Footer)}},
     "centre":[{{o.CentreLat.ToString(System.Globalization.CultureInfo.InvariantCulture)}},{{o.CentreLon.ToString(System.Globalization.CultureInfo.InvariantCulture)}}],"zoom":{{o.Zoom.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
     "speech":"{{speech.Engine}}","metro":{{File.ReadAllText(Path.Combine(env.ContentRootPath, "Data", "metro-stations.json"))}}}
    """, "application/json"));

// One-off snapshot (handy for testing and for other consumers).
api.MapGet("/state", (LiveState s) => Results.Text(s.SnapshotJson(), "application/json"));

// Live push: a full snapshot every few seconds over Server-Sent Events.
api.MapGet("/stream", async (HttpContext ctx, LiveState s) =>
{
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-cache";
    ctx.Response.Headers["X-Accel-Buffering"] = "no";
    try
    {
        while (!ctx.RequestAborted.IsCancellationRequested)
        {
            await ctx.Response.WriteAsync($"data: {s.SnapshotJson()}\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, o.PushSeconds)), ctx.RequestAborted);
        }
    }
    catch (OperationCanceledException) { }
});

// Traffic camera still, proxied so credentials stay on the server.
api.MapGet("/cameras/{id}/image", async (string id, UtmcSource utmc, HttpContext ctx) =>
{
    var img = await utmc.CameraImage(id, ctx.RequestAborted);
    if (img is null) return Results.NotFound();
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.Bytes(img.Value.bytes, img.Value.type);
});

// Narration audio (only when Speech:Engine = "piper").
api.MapPost("/speech", async (SpeechRequest req, Speech speech, HttpContext ctx) =>
    await speech.Render(req.Text ?? "", ctx.RequestAborted) is { } wav ? Results.Bytes(wav, "audio/wav") : Results.NoContent());

api.MapGet("/health", (LiveState s) => Results.Json(s.Sources));

app.Run();

record SpeechRequest(string? Text);
