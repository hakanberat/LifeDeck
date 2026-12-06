using System.Net;
using System.Net.Http.Json;
using LifeDeck.Models;

namespace LifeDeck.Services.Api;

public sealed class CurrencyService
{
    private readonly HttpClient _http;

    public CurrencyService(HttpClient http)
    {
        _http = http;
    }

    public async Task<CurrencyRate> GetRateAsync(
        string fromCurrency,
        string toCurrency,
        CancellationToken cancellationToken = default)
    {
        fromCurrency = NormalizeCode(fromCurrency);
        toCurrency = NormalizeCode(toCurrency);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://api.frankfurter.dev/v2/rate/{fromCurrency}/{toCurrency}");

        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new ExternalServiceException(
                "The exchange-rate service is temporarily rate limited.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new ExternalServiceException(
                $"The exchange-rate service returned HTTP {(int)response.StatusCode}.");
        }

        CurrencyRate? result;

        try
        {
            result = await response.Content.ReadFromJsonAsync<CurrencyRate>(
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
        {
            throw new ExternalServiceException(
                "The exchange-rate response was malformed.", ex);
        }

        if (result is null ||
            result.Date == default ||
            result.Rate <= 0 ||
            !string.Equals(result.Base, fromCurrency, StringComparison.Ordinal) ||
            !string.Equals(result.Quote, toCurrency, StringComparison.Ordinal))
        {
            throw new ExternalServiceException(
                "The exchange-rate response was incomplete or inconsistent.");
        }

        return result;
    }

    private static string NormalizeCode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var code = value.Trim().ToUpperInvariant();

        if (code.Length != 3 ||
            code.Any(character => character is < 'A' or > 'Z'))
        {
            throw new ArgumentException(
                "Currency codes must contain exactly three ASCII letters.",
                nameof(value));
        }

        return code;
    }
}
