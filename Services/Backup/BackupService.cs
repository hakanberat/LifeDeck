using System.Globalization;
using System.Text;
using System.Text.Json;
using LifeDeck.Models;
using LifeDeck.Services.Storage;
using Microsoft.JSInterop;

namespace LifeDeck.Services.Backup;

public sealed class BackupService : IAsyncDisposable
{
    public const long MaxBackupFileSize = 8 * 1024 * 1024;
    public const int MaxRecordsPerModule = 25_000;
    public const int MaxTotalRecords = 50_000;

    private static readonly (string BackupKey, string StorageKey)[] RestoreKeys =
    {
        ("dives", StorageKeys.Dives),
        ("todos", StorageKeys.Todos),
        ("notes", StorageKeys.Notes),
        ("appointments", StorageKeys.Appointments),
        ("transactions", StorageKeys.Transactions),
        ("blogPosts", StorageKeys.BlogPosts)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        MaxDepth = 64
    };

    private readonly BrowserStorageService _storage;
    private readonly IJSRuntime _js;
    private IJSObjectReference? _module;

    public BackupService(BrowserStorageService storage, IJSRuntime js)
    {
        _storage = storage;
        _js = js;
    }

    public Task<string> SaveJsonAsync() => SaveJsonAsync("Backup");

    public Task<string> SaveSafetyBackupAsync() =>
        SaveJsonAsync("Safety-Backup-Before-Restore");

    public async Task<string> SaveTxtAsync()
    {
        var backup = await CreateBackupAsync();
        var text = BuildTextBackup(backup);

        return await SaveFileAsync(
            Encoding.UTF8.GetBytes(text),
            "txt",
            "text/plain;charset=utf-8");
    }

    internal static string BuildTextBackup(LifeDeckBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        var builder = new StringBuilder();

        builder.AppendLine("LIFEDECK DATA EXPORT");
        builder.AppendLine("====================");
        builder.AppendLine(
            $"Created: {backup.CreatedAtUtc:yyyy-MM-dd HH:mm:ss} UTC");
        builder.AppendLine();

        var modules = new (string Name, string Key)[]
        {
            ("LOGBOOK", "dives"),
            ("TODO", "todos"),
            ("NOTEBOOK", "notes"),
            ("CALENDAR", "appointments"),
            ("PERSONAL ACCOUNT", "transactions"),
            ("BLOG", "blogPosts")
        };

        foreach (var (name, key) in modules)
        {
            var records = backup.Data[key];

            builder.AppendLine($"========== {name} ==========");
            builder.AppendLine($"Records: {records.Count}");
            builder.AppendLine();

            for (var index = 0; index < records.Count; index++)
            {
                builder.AppendLine($"--- Record {index + 1} ---");

                foreach (var property in records[index].EnumerateObject())
                {
                    var value = property.Value.ValueKind switch
                    {
                        JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                        JsonValueKind.Null => string.Empty,
                        JsonValueKind.Array => string.Join(
                            ", ",
                            property.Value.EnumerateArray().Select(item => item.ToString())),
                        _ => property.Value.ToString()
                    };

                    builder.AppendLine($"{property.Name}: {value}");
                }

                builder.AppendLine();
            }
        }

        return builder.ToString();
    }

    public async Task<string> SaveExcelAsync()
    {
        var backup = await CreateBackupAsync();

        return await SaveFileAsync(
            ExcelBackupWriter.Create(backup),
            "xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    public LifeDeckBackup ValidateBackup(string json)
    {
        if (string.IsNullOrWhiteSpace(json) ||
            Encoding.UTF8.GetByteCount(json) > MaxBackupFileSize)
        {
            throw new InvalidDataException(
                "Backup is empty or exceeds the 8 MB limit.");
        }

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(
                json,
                new JsonDocumentOptions
                {
                    MaxDepth = 64,
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow
                });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Backup JSON is malformed.", ex);
        }

        using (document)
        {
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                HasDuplicateProperties(root) ||
                !root.TryGetProperty("Format", out var format) ||
                format.ValueKind != JsonValueKind.String ||
                format.GetString() != "LifeDeck" ||
                !root.TryGetProperty("Version", out var version) ||
                version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var versionNumber) ||
                versionNumber != 1 ||
                !root.TryGetProperty("CreatedAtUtc", out var created) ||
                created.ValueKind != JsonValueKind.String ||
                !created.TryGetDateTimeOffset(out _) ||
                !root.TryGetProperty("Data", out var data) ||
                data.ValueKind != JsonValueKind.Object ||
                HasDuplicateProperties(data))
            {
                throw new InvalidDataException(
                    "Invalid or unsupported LifeDeck backup.");
            }
        }

        LifeDeckBackup backup;

        try
        {
            backup = JsonSerializer.Deserialize<LifeDeckBackup>(json, JsonOptions)
                ?? throw new InvalidDataException("Backup is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Backup records are malformed.", ex);
        }

        if (backup.Data is null || backup.Data.Count != RestoreKeys.Length)
        {
            throw new InvalidDataException(
                "Backup modules are missing or invalid.");
        }

        var totalRecords = 0;

        foreach (var (backupKey, _) in RestoreKeys)
        {
            if (!backup.Data.TryGetValue(backupKey, out var rows) || rows is null)
            {
                throw new InvalidDataException($"Missing module: {backupKey}.");
            }

            if (rows.Count > MaxRecordsPerModule)
            {
                throw new InvalidDataException(
                    $"Module {backupKey} exceeds the record limit.");
            }

            totalRecords = checked(totalRecords + rows.Count);

            switch (backupKey)
            {
                case "dives":
                    ValidateRecords<DiveEntry>(rows, backupKey, IsValidDive,
                        "Id", "Date", "Location", "DiveSite", "MaxDepthMeters");
                    break;

                case "todos":
                    ValidateRecords<TodoItem>(rows, backupKey, IsValidTodo,
                        "Id", "Text", "IsCompleted");
                    break;

                case "notes":
                    ValidateRecords<NoteEntry>(rows, backupKey, IsValidNote,
                        "Id", "Title", "Content");
                    break;

                case "appointments":
                    ValidateRecords<AppointmentEntry>(rows, backupKey, IsValidAppointment,
                        "Id", "Title", "Date", "Time", "DurationMinutes");
                    break;

                case "transactions":
                    ValidateRecords<TransactionEntry>(rows, backupKey, IsValidTransaction,
                        "Id", "Date", "Type", "Amount", "Currency");
                    break;

                case "blogPosts":
                    ValidateRecords<BlogPost>(rows, backupKey, IsValidBlogPost,
                        "Id", "Title", "Content", "Tags");
                    break;
            }
        }

        if (totalRecords > MaxTotalRecords)
        {
            throw new InvalidDataException(
                "Backup exceeds the total record limit.");
        }

        return backup;
    }

    public async Task<string> RestoreAsync(LifeDeckBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        ValidateBackup(JsonSerializer.Serialize(backup, JsonOptions));

        var dataToRestore = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (backupKey, storageKey) in RestoreKeys)
        {
            dataToRestore[storageKey] =
                JsonSerializer.Serialize(backup.Data[backupKey], JsonOptions);
        }

        var module = await GetModuleAsync();

        return await module.InvokeAsync<string>(
            "restoreData",
            dataToRestore);
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
            await _module.DisposeAsync();
    }

    private async Task<string> SaveJsonAsync(string label)
    {
        var backup = await CreateBackupAsync();
        var json = JsonSerializer.Serialize(
            backup,
            new JsonSerializerOptions(JsonOptions) { WriteIndented = true });
        var fileName = $"LifeDeck-{label}-{DateTime.Now:yyyy-MM-dd-HHmmss}.json";
        var module = await GetModuleAsync();

        return await module.InvokeAsync<string>("saveJson", json, fileName);
    }

    private async Task<LifeDeckBackup> CreateBackupAsync()
    {
        var data = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal)
        {
            ["dives"] = await ReadAsync(StorageKeys.Dives),
            ["todos"] = await ReadAsync(StorageKeys.Todos),
            ["notes"] = await ReadAsync(StorageKeys.Notes),
            ["appointments"] = await ReadAsync(StorageKeys.Appointments),
            ["transactions"] = await ReadAsync(StorageKeys.Transactions),
            ["blogPosts"] = await ReadAsync(StorageKeys.BlogPosts)
        };

        return new LifeDeckBackup { Data = data };
    }

    private async Task<List<JsonElement>> ReadAsync(string key) =>
        await _storage.GetAsync<List<JsonElement>>(key) ?? new();

    private async Task<string> SaveFileAsync(
        byte[] content,
        string extension,
        string mimeType)
    {
        var fileName =
            $"LifeDeck-Export-{DateTime.Now:yyyy-MM-dd-HHmmss}.{extension}";
        var module = await GetModuleAsync();

        return await module.InvokeAsync<string>(
            "saveFile",
            content,
            fileName,
            mimeType,
            extension);
    }

    private async Task<IJSObjectReference> GetModuleAsync()
    {
        _module ??= await _js.InvokeAsync<IJSObjectReference>(
            "import",
            "./js/backup.js");

        return _module;
    }

    private static void ValidateRecords<T>(
        IReadOnlyCollection<JsonElement> rows,
        string moduleName,
        Func<T, bool> validator,
        params string[] requiredProperties)
    {
        var ids = new HashSet<Guid>();

        foreach (var row in rows)
        {
            if (row.ValueKind != JsonValueKind.Object ||
                row.GetRawText().Length > 100_000 ||
                row.EnumerateObject().Count() > 64 ||
                HasDuplicateProperties(row) ||
                !row.TryGetProperty("Id", out var idValue) ||
                idValue.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(idValue.GetString(), out var id) ||
                id == Guid.Empty ||
                !ids.Add(id))
            {
                throw new InvalidDataException(
                    $"Invalid or duplicate record ID in {moduleName}.");
            }

            foreach (var property in requiredProperties)
            {
                if (!row.TryGetProperty(property, out _))
                {
                    throw new InvalidDataException(
                        $"Missing {property} in {moduleName}.");
                }
            }

            try
            {
                var value = row.Deserialize<T>(JsonOptions);
                if (value is null || !validator(value))
                {
                    throw new InvalidDataException(
                        $"Invalid record in {moduleName}.");
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(
                    $"Invalid record format in {moduleName}.", ex);
            }
        }
    }

    private static bool HasDuplicateProperties(JsonElement element)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().Any(property => !names.Add(property.Name));
    }

    private static bool IsValidDive(DiveEntry item) =>
        item.Id != Guid.Empty &&
        item.Date != default &&
        !string.IsNullOrWhiteSpace(item.Location) && item.Location.Length <= 150 &&
        !string.IsNullOrWhiteSpace(item.DiveSite) && item.DiveSite.Length <= 150 &&
        item.MaxDepthMeters > 0 &&
        (!item.BottomTimeMinutes.HasValue || item.BottomTimeMinutes > 0) &&
        (item.Notes?.Length ?? 0) <= 3_000;

    private static bool IsValidTodo(TodoItem item) =>
        item.Id != Guid.Empty &&
        !string.IsNullOrWhiteSpace(item.Text) &&
        item.Text.Length <= 200;

    private static bool IsValidNote(NoteEntry item) =>
        item.Id != Guid.Empty &&
        !string.IsNullOrWhiteSpace(item.Title) &&
        item.Title.Length <= 120 &&
        (item.Content?.Length ?? 0) <= 20_000;

    private static bool IsValidAppointment(AppointmentEntry item) =>
        item.Id != Guid.Empty &&
        !string.IsNullOrWhiteSpace(item.Title) &&
        item.Title.Length <= 150 &&
        item.Date != default &&
        TimeOnly.TryParseExact(
            item.Time,
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _) &&
        item.DurationMinutes is >= 1 and <= 1_440 &&
        (item.Location?.Length ?? 0) <= 150 &&
        (item.Description?.Length ?? 0) <= 2_000;

    private static bool IsValidTransaction(TransactionEntry item) =>
        item.Id != Guid.Empty &&
        item.Date != default &&
        item.Type is "Income" or "Expense" &&
        item.Amount > 0 && item.Amount <= 999_999_999_999m &&
        item.Currency is not null &&
        item.Currency.Length == 3 && item.Currency.All(char.IsAsciiLetterUpper) &&
        !string.IsNullOrWhiteSpace(item.Category) && item.Category.Length <= 100 &&
        (item.Description?.Length ?? 0) <= 1_000;

    private static bool IsValidBlogPost(BlogPost item) =>
        item.Id != Guid.Empty &&
        !string.IsNullOrWhiteSpace(item.Title) && item.Title.Length <= 150 &&
        !string.IsNullOrWhiteSpace(item.Content) && item.Content.Length <= 20_000 &&
        item.Tags is not null && item.Tags.Count <= 10 &&
        item.Tags.All(tag => !string.IsNullOrWhiteSpace(tag) && tag.Length <= 30);
}
