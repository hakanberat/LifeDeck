using System.Net;
using LifeDeck.Models;
using LifeDeck.Services.Api;

namespace LifeDeck.Tests;

public sealed class ApiServiceTests
{
    [Fact]
    public async Task Currency_ParsesAndValidatesResponse()
    {
        var service = new CurrencyService(Client(_ => HttpTestHandler.Json(
            """{"date":"2026-12-05","base":"USD","quote":"TRY","rate":44.25}""")));

        var result = await service.GetRateAsync(" usd ", "try");

        Assert.Equal(44.25m, result.Rate);
        Assert.Equal(new DateOnly(2026, 12, 5), result.Date);
    }

    [Fact]
    public async Task Currency_RejectsMismatchedOrMalformedResponse()
    {
        var mismatched = new CurrencyService(Client(_ => HttpTestHandler.Json(
            """{"date":"2026-12-05","base":"EUR","quote":"TRY","rate":44.25}""")));
        var malformed = new CurrencyService(Client(_ => HttpTestHandler.Json("{")));

        await Assert.ThrowsAsync<ExternalServiceException>(
            () => mismatched.GetRateAsync("USD", "TRY"));
        await Assert.ThrowsAsync<ExternalServiceException>(
            () => malformed.GetRateAsync("USD", "TRY"));
    }

    [Fact]
    public async Task Services_ReportRateLimits()
    {
        var currency = new CurrencyService(Client(_ =>
            HttpTestHandler.Json("{}", HttpStatusCode.TooManyRequests)));
        var weather = new WeatherService(Client(_ =>
            HttpTestHandler.Json("{}", HttpStatusCode.TooManyRequests)));

        await Assert.ThrowsAsync<ExternalServiceException>(
            () => currency.GetRateAsync("USD", "TRY"));
        await Assert.ThrowsAsync<ExternalServiceException>(
            () => weather.SearchCitiesAsync("Istanbul"));
    }

    [Fact]
    public async Task Weather_ParsesLocationAndCurrentConditions()
    {
        var client = Client(request =>
            request.RequestUri!.Host.StartsWith("geocoding", StringComparison.Ordinal)
                ? HttpTestHandler.Json("""{"results":[{"name":"Istanbul","country":"Türkiye","admin1":"Istanbul","latitude":41.01,"longitude":28.97}]}""")
                : HttpTestHandler.Json("""{"current":{"temperature_2m":12.3,"apparent_temperature":11.1,"relative_humidity_2m":75,"wind_speed_10m":8.2,"wind_direction_10m":180,"wind_gusts_10m":12.4,"precipitation":0.1,"pressure_msl":1015.2,"weather_code":2,"time":"2026-12-06T10:00"}}"""));
        var service = new WeatherService(client);

        var locations = await service.SearchCitiesAsync("Istanbul");
        var weather = await service.GetCurrentWeatherAsync(locations.Single());

        Assert.Equal("Istanbul", locations[0].Name);
        Assert.Equal(12.3, weather.TemperatureC);
        Assert.Equal(75, weather.Humidity);
    }

    [Fact]
    public async Task Weather_RejectsMissingFieldsAndInvalidCoordinates()
    {
        var service = new WeatherService(Client(_ =>
            HttpTestHandler.Json("""{"current":{"temperature_2m":12}}""")));

        await Assert.ThrowsAsync<ExternalServiceException>(() =>
            service.GetCurrentWeatherAsync(
                new WeatherLocation("A", "B", null, 1, 1)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetCurrentWeatherAsync(
                new WeatherLocation("A", "B", null, 100, 1)));
    }

    [Fact]
    public async Task ApiCalls_HonorCancellation()
    {
        var handler = new CancellationHandler();
        var service = new CurrencyService(new HttpClient(handler));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetRateAsync("USD", "TRY", cancellation.Token));
    }

    private static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> handler) =>
        new(new HttpTestHandler((request, _) => handler(request)))
        {
            Timeout = TimeSpan.FromSeconds(2)
        };

    private sealed class CancellationHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Unreachable");
        }
    }
}
