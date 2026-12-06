using System.Globalization;
using System.Net;
using System.Text.Json;
using LifeDeck.Models;

namespace LifeDeck.Services.Api;

public sealed class WeatherService
{
    private const long MaxResponseBytes = 1024 * 1024;

    private readonly HttpClient _http;

    public WeatherService(HttpClient http)
    {
        _http = http;
    }

    public async Task<List<WeatherLocation>> SearchCitiesAsync(
        string city,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(city);
        city = city.Trim();

        if (city.Length < 2 || city.Length > 100)
            throw new ArgumentException(
                "City names must contain between 2 and 100 characters.",
                nameof(city));

        var url =
            "https://geocoding-api.open-meteo.com/v1/search" +
            $"?name={Uri.EscapeDataString(city)}" +
            "&count=5&language=en&format=json";

        using var document = await GetJsonAsync(url, cancellationToken);

        if (!document.RootElement.TryGetProperty("results", out var results))
            return new();

        if (results.ValueKind != JsonValueKind.Array)
            throw new ExternalServiceException(
                "The location response was malformed.");

        var locations = new List<WeatherLocation>(5);

        foreach (var item in results.EnumerateArray())
        {
            if (!TryReadString(item, "name", out var name) ||
                !TryReadString(item, "country", out var country) ||
                !TryReadDouble(item, "latitude", out var latitude) ||
                !TryReadDouble(item, "longitude", out var longitude) ||
                latitude is < -90 or > 90 ||
                longitude is < -180 or > 180)
            {
                continue;
            }

            string? region = null;
            if (item.TryGetProperty("admin1", out var admin) &&
                admin.ValueKind == JsonValueKind.String)
            {
                region = admin.GetString();
            }

            locations.Add(new WeatherLocation(
                name,
                country,
                region,
                latitude,
                longitude));
        }

        return locations;
    }

    public async Task<WeatherNow> GetCurrentWeatherAsync(
        WeatherLocation location,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);

        if (!double.IsFinite(location.Latitude) ||
            !double.IsFinite(location.Longitude) ||
            location.Latitude is < -90 or > 90 ||
            location.Longitude is < -180 or > 180)
        {
            throw new ArgumentException(
                "The weather location coordinates are invalid.",
                nameof(location));
        }

        var latitude = location.Latitude.ToString(CultureInfo.InvariantCulture);
        var longitude = location.Longitude.ToString(CultureInfo.InvariantCulture);

        var url =
            "https://api.open-meteo.com/v1/forecast" +
            $"?latitude={latitude}&longitude={longitude}" +
            "&current=temperature_2m,relative_humidity_2m," +
            "apparent_temperature,precipitation,weather_code," +
            "wind_speed_10m,wind_direction_10m," +
            "wind_gusts_10m,pressure_msl" +
            "&wind_speed_unit=kmh&timezone=auto";

        using var document = await GetJsonAsync(url, cancellationToken);

        if (!document.RootElement.TryGetProperty("current", out var current) ||
            current.ValueKind != JsonValueKind.Object ||
            !TryReadDouble(current, "temperature_2m", out var temperature) ||
            !TryReadDouble(current, "apparent_temperature", out var feelsLike) ||
            !TryReadInt(current, "relative_humidity_2m", out var humidity) ||
            !TryReadDouble(current, "wind_speed_10m", out var windSpeed) ||
            !TryReadInt(current, "wind_direction_10m", out var windDirection) ||
            !TryReadDouble(current, "wind_gusts_10m", out var windGust) ||
            !TryReadDouble(current, "precipitation", out var precipitation) ||
            !TryReadDouble(current, "pressure_msl", out var pressure) ||
            !TryReadInt(current, "weather_code", out var weatherCode) ||
            !TryReadString(current, "time", out var localTime) ||
            humidity is < 0 or > 100 ||
            windDirection is < 0 or > 360 ||
            windSpeed < 0 || windGust < 0 || precipitation < 0 || pressure <= 0)
        {
            throw new ExternalServiceException(
                "The weather response was incomplete or invalid.");
        }

        return new WeatherNow(
            temperature,
            feelsLike,
            humidity,
            windSpeed,
            windDirection,
            windGust,
            precipitation,
            pressure,
            weatherCode,
            localTime);
    }

    private async Task<JsonDocument> GetJsonAsync(
        string url,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new ExternalServiceException(
                "The weather service is temporarily rate limited.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new ExternalServiceException(
                $"The weather service returned HTTP {(int)response.StatusCode}.");
        }

        if (response.Content.Headers.ContentLength > MaxResponseBytes)
        {
            throw new ExternalServiceException(
                "The weather response exceeded the allowed size.");
        }

        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(
                cancellationToken);

            return await JsonDocument.ParseAsync(
                stream,
                new JsonDocumentOptions
                {
                    MaxDepth = 32,
                    CommentHandling = JsonCommentHandling.Disallow,
                    AllowTrailingCommas = false
                },
                cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new ExternalServiceException(
                "The weather response was malformed.", ex);
        }
    }

    private static bool TryReadString(
        JsonElement element,
        string propertyName,
        out string value)
    {
        value = string.Empty;

        if (!element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString()?.Trim() ?? string.Empty;
        return value.Length > 0;
    }

    private static bool TryReadDouble(
        JsonElement element,
        string propertyName,
        out double value)
    {
        value = default;
        return element.TryGetProperty(propertyName, out var property) &&
               property.TryGetDouble(out value) &&
               double.IsFinite(value);
    }

    private static bool TryReadInt(
        JsonElement element,
        string propertyName,
        out int value)
    {
        value = default;
        return element.TryGetProperty(propertyName, out var property) &&
               property.TryGetInt32(out value);
    }
}
