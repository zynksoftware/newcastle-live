namespace NewcastleLive;

public class LiveOptions
{
    public string Title { get; set; } = "Newcastle Live";
    public string Footer { get; set; } = "";
    /// <summary>minLon, minLat, maxLon, maxLat</summary>
    public double[] BoundingBox { get; set; } = [-1.85, 54.86, -1.33, 55.08];
    public double CentreLat { get; set; } = 54.972;
    public double CentreLon { get; set; } = -1.56;
    public double Zoom { get; set; } = 11.6;
    public int PushSeconds { get; set; } = 3;
    /// <summary>When true, a source with no credentials (or that cannot be reached) shows clearly-labelled demo data.</summary>
    public bool AllowDemoData { get; set; } = true;
    /// <summary>Origins allowed to call the API when the front end is hosted on a different host/port.</summary>
    public string[] CorsOrigins { get; set; } = [];
    public SpeechOptions Speech { get; set; } = new();
    public UtmcOptions Utmc { get; set; } = new();
    public BusOptions Bus { get; set; } = new();
    public MetroOptions Metro { get; set; } = new();
    public WeatherOptions Weather { get; set; } = new();

    public bool InBox(double lat, double lon) =>
        lon >= BoundingBox[0] && lat >= BoundingBox[1] && lon <= BoundingBox[2] && lat <= BoundingBox[3];
}
public class SpeechOptions
{
    /// <summary>"browser" = the front end speaks with the browser's own voices. "piper" = the API renders audio with a local Piper voice (needed for the YouTube stream). "off" = silent.</summary>
    public string Engine { get; set; } = "browser";
    public string PiperPath { get; set; } = "piper";
    public string PiperModel { get; set; } = "";
}
public class UtmcOptions
{
    public string BaseUrl { get; set; } = "https://www.netraveldata.co.uk/api/v2/";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public int DynamicSeconds { get; set; } = 60;
    public int TrafficSeconds { get; set; } = 120;
}
public class BusOptions
{
    public string Url { get; set; } = "https://data.bus-data.dft.gov.uk/api/v1/datafeed/";
    public string ApiKey { get; set; } = "";
    public string BulkUrl { get; set; } = "https://data.bus-data.dft.gov.uk/avl/download/bulk_archive";   // used when there is no ApiKey
    public int PollSeconds { get; set; } = 20;
}
public class MetroOptions
{
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "https://metro-rti.nexus.org.uk/api/";
    public string UserAgent { get; set; } = "NewcastleLive/1.0";
    public int RequestGapMs { get; set; } = 1500;
    public string[] Stations { get; set; } = [];
}
public class WeatherOptions
{
    public string Url { get; set; } = "";
    public int PollSeconds { get; set; } = 600;
}

// ---- What the browser receives -------------------------------------------------
public record Train(string Trn, string Line, string Destination, string LastEvent, string Location,
    double Lat, double Lon, double? NextLat, double? NextLon, long EventTime);
public record Departure(string Trn, string Destination, int DueIn);
public record PlatformBoard(int Number, string Towards, List<Departure> Departures);
public record StationBoard(string Code, string Name, List<PlatformBoard> Platforms, long Updated);
/// <summary>Compact: buses are sent as arrays to keep the push small.</summary>
public record Bus(string Id, double Lat, double Lon, double? Bearing, string Line, string Operator, string Destination);
public record Camera(string Id, string Name, double Lat, double Lon, long Updated);
public record TrafficItem(string Id, string Kind, string Type, string Title, string Detail, string Location,
    double Lat, double Lon, string Severity, long? Start, long? End);
public record CarPark(string Id, string Name, double Lat, double Lon, int? Capacity, int? Occupancy, string State);
public record JourneyTime(string Id, string Name, int Seconds, int BestSeconds);
public record Weather(double TempC, double FeelsC, double WindMph, int WindDir, double PrecipMm, int Code, string Summary);
public record SourceStatus(string Mode, string Message, long Updated);
