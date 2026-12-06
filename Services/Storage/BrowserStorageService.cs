using System.Text.Json;
using Microsoft.JSInterop;

namespace LifeDeck.Services.Storage;

public sealed class BrowserStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        MaxDepth = 64
    };

    private readonly IJSRuntime _js;
    private readonly Dictionary<string, string?> _snapshots =
        new(StringComparer.Ordinal);

    public BrowserStorageService(IJSRuntime js)
    {
        _js = js;
    }

    public async Task<T?> GetAsync<T>(
        string key,
        CancellationToken cancellationToken = default)
    {
        ValidateKey(key);

        string? json;

        try
        {
            json = await _js.InvokeAsync<string?>(
                "LifeDeckStorage.getItem",
                cancellationToken,
                key);
        }
        catch (JSException ex)
        {
            throw new BrowserStorageReadException(
                "Browser storage is unavailable or blocked.", ex);
        }

        _snapshots[key] = json;

        if (json is null)
            return default;

        try
        {
            var value = JsonSerializer.Deserialize<T>(json, JsonOptions);

            if (value is null)
            {
                throw new BrowserStorageCorruptedException(
                    key,
                    "Saved data is empty or invalid. It was preserved and was not overwritten.",
                    new JsonException("Stored JSON resolved to null."));
            }

            return value;
        }
        catch (JsonException ex)
        {
            throw new BrowserStorageCorruptedException(
                key,
                "Saved data is unreadable. It was preserved and was not overwritten.",
                ex);
        }
        catch (NotSupportedException ex)
        {
            throw new BrowserStorageCorruptedException(
                key,
                "Saved data uses an unsupported format. It was preserved.",
                ex);
        }
    }

    public async Task SetAsync<T>(
        string key,
        T value,
        CancellationToken cancellationToken = default)
    {
        ValidateKey(key);

        string json;

        try
        {
            json = JsonSerializer.Serialize(value, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new BrowserStorageWriteException(
                "The data could not be serialized and was not saved.", ex);
        }

        if (!_snapshots.TryGetValue(key, out var expected))
        {
            try
            {
                expected = await _js.InvokeAsync<string?>(
                    "LifeDeckStorage.getItem",
                    cancellationToken,
                    key);
            }
            catch (JSException ex)
            {
                throw new BrowserStorageReadException(
                    "Browser storage is unavailable or blocked.", ex);
            }

            _snapshots[key] = expected;
        }

        string result;

        try
        {
            result = await _js.InvokeAsync<string>(
                "LifeDeckStorage.compareAndSet",
                cancellationToken,
                key,
                expected,
                json);
        }
        catch (JSException ex)
        {
            throw new BrowserStorageWriteException(
                "Browser storage rejected the save operation.", ex);
        }

        switch (result)
        {
            case "saved":
                _snapshots[key] = json;
                return;

            case "conflict":
                throw new BrowserStorageConflictException(
                    "This data changed in another tab. Reload the page before saving again.");

            case "quota":
                throw new BrowserStorageWriteException(
                    "Browser storage is full. Export a backup and free browser storage before retrying.");

            case "unavailable":
                throw new BrowserStorageWriteException(
                    "Browser storage is unavailable or blocked.");

            default:
                throw new BrowserStorageWriteException(
                    "The browser returned an unknown storage result.");
        }
    }

    public async Task<int> CountAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        var records = await GetAsync<List<JsonElement>>(
            key,
            cancellationToken);

        return records?.Count ?? 0;
    }

    private static void ValidateKey(string key)
    {
        if (!StorageKeys.All.Contains(key, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                "The storage key is not recognized.",
                nameof(key));
        }
    }
}

public class BrowserStorageException : Exception
{
    public BrowserStorageException(string message)
        : base(message)
    {
    }

    public BrowserStorageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class BrowserStorageReadException : BrowserStorageException
{
    public BrowserStorageReadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class BrowserStorageWriteException : BrowserStorageException
{
    public BrowserStorageWriteException(string message)
        : base(message)
    {
    }

    public BrowserStorageWriteException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class BrowserStorageConflictException : BrowserStorageException
{
    public BrowserStorageConflictException(string message)
        : base(message)
    {
    }
}

public sealed class BrowserStorageCorruptedException : BrowserStorageException
{
    public BrowserStorageCorruptedException(
        string key,
        string message,
        Exception innerException)
        : base(message, innerException)
    {
        Key = key;
    }

    public string Key { get; }
}

public static class StorageKeys
{
    public const string Dives = "lifedeck:dives:v1";
    public const string Todos = "lifedeck:todos:v1";
    public const string Notes = "lifedeck:notes:v1";
    public const string Appointments = "lifedeck:appointments:v1";
    public const string Transactions = "lifedeck:transactions:v1";
    public const string BlogPosts = "lifedeck:blogposts:v1";

    public static readonly string[] All =
    {
        Dives,
        Todos,
        Notes,
        Appointments,
        Transactions,
        BlogPosts
    };
}
