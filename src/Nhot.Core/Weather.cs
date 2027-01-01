using System.Globalization;
using System.Text.Json;

namespace Nhot.Core;

/// <summary>Open-Meteo: is rain coming within the hour?</summary>
public class Weather(HttpClient http)
{
    public async Task<(string Name, double Lat, double Lon)?> Locate(string city, CancellationToken ct = default)
    {
        using var d = JsonDocument.Parse(await http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&language=vi&name=" + Uri.EscapeDataString(city), ct));
        if (!d.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0) return null;
        return (r[0].GetProperty("name").GetString()!, r[0].GetProperty("latitude").GetDouble(), r[0].GetProperty("longitude").GetDouble());
    }

    public async Task<(string Now, bool Rain)> Look(double lat, double lon, CancellationToken ct = default)
    {
        var json = await http.GetStringAsync(string.Create(CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&minutely_15=precipitation&forecast_minutely_15=5&current=temperature_2m,weather_code&timezone=auto"), ct);
        return (Now(json), RainSoon(json));
    }

    public static string Now(string json)
    {
        using var d = JsonDocument.Parse(json);
        if (!d.RootElement.TryGetProperty("current", out var c) || !c.TryGetProperty("temperature_2m", out var t) || t.ValueKind != JsonValueKind.Number) return "";
        var sky = c.TryGetProperty("weather_code", out var w) && w.TryGetInt32(out var code) ? code switch
        {
            0 => "Trời quang", 1 => "Ít mây", 2 => "Có mây", 3 => "Nhiều mây", 45 or 48 => "Sương mù", >= 51 and <= 57 => "Mưa phùn", >= 61 and <= 67 or >= 80 and <= 82 => "Mưa",
            >= 71 and <= 77 or 85 or 86 => "Tuyết", >= 95 => "Dông", _ => "",
        } : "";
        return $"{Math.Round(t.GetDouble()):0}°" + (sky.Length > 0 ? " · " + sky : "");
    }

    /// <summary>Dry now, wet in one of the next quarters.</summary>
    public static bool RainSoon(string json)
    {
        using var d = JsonDocument.Parse(json);
        var mm = d.RootElement.GetProperty("minutely_15").GetProperty("precipitation").EnumerateArray()
            .Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0).ToList();
        return mm.Count > 1 && mm[0] < 0.1 && mm.Skip(1).Any(x => x >= 0.2);
    }
}
