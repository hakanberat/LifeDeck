using Microsoft.JSInterop;

namespace LifeDeck.Tests;

internal sealed class FakeJsRuntime : IJSRuntime
{
    public Dictionary<string, string?> Storage { get; } =
        new(StringComparer.Ordinal);

    public bool QuotaExceeded { get; set; }
    public bool Unavailable { get; set; }

    public ValueTask<TValue> InvokeAsync<TValue>(
        string identifier,
        object?[]? args) =>
        InvokeAsync<TValue>(identifier, CancellationToken.None, args);

    public ValueTask<TValue> InvokeAsync<TValue>(
        string identifier,
        CancellationToken cancellationToken,
        object?[]? args)
    {
        cancellationToken.ThrowIfCancellationRequested();
        args ??= Array.Empty<object?>();

        object? value = identifier switch
        {
            "LifeDeckStorage.getItem" => Get((string)args[0]!),
            "LifeDeckStorage.compareAndSet" => CompareAndSet(
                (string)args[0]!,
                (string?)args[1],
                (string)args[2]!),
            _ => throw new JSException($"Unsupported JS call: {identifier}")
        };

        return ValueTask.FromResult((TValue?)value!);
    }

    private string? Get(string key)
    {
        if (Unavailable)
            throw new JSException("Storage unavailable");

        return Storage.GetValueOrDefault(key);
    }

    private string CompareAndSet(string key, string? expected, string value)
    {
        if (Unavailable)
            return "unavailable";

        if (QuotaExceeded)
            return "quota";

        if (!string.Equals(Storage.GetValueOrDefault(key), expected, StringComparison.Ordinal))
            return "conflict";

        Storage[key] = value;
        return "saved";
    }
}
