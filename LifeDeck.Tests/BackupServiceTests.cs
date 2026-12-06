using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using LifeDeck.Models;
using LifeDeck.Services.Backup;
using LifeDeck.Services.Storage;

namespace LifeDeck.Tests;

public sealed class BackupServiceTests
{
    [Fact]
    public void VersionOneBackup_ValidatesAndRoundTripsAllModules()
    {
        var backup = CompleteBackup();
        var json = JsonSerializer.Serialize(backup);
        var service = Service();

        var validated = service.ValidateBackup(json);
        var roundTrip = service.ValidateBackup(JsonSerializer.Serialize(validated));

        Assert.Equal(6, roundTrip.Data.Count);
        Assert.All(roundTrip.Data, module => Assert.Single(module.Value));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("{\"Format\":\"LifeDeck\",\"Version\":2}")]
    public void MalformedOrUnsupportedBackup_IsRejected(string json)
    {
        Assert.Throws<InvalidDataException>(() => Service().ValidateBackup(json));
    }

    [Fact]
    public void MissingModule_IsRejected()
    {
        var backup = CompleteBackup();
        backup.Data.Remove("notes");

        Assert.Throws<InvalidDataException>(() =>
            Service().ValidateBackup(JsonSerializer.Serialize(backup)));
    }

    [Fact]
    public void DuplicateRecordIdentifier_IsRejected()
    {
        var backup = CompleteBackup();
        backup.Data["todos"].Add(backup.Data["todos"][0]);

        Assert.Throws<InvalidDataException>(() =>
            Service().ValidateBackup(JsonSerializer.Serialize(backup)));
    }

    [Fact]
    public void InvalidRequiredFields_AreRejected()
    {
        var backup = CompleteBackup();
        backup.Data["transactions"][0] = Element(new TransactionEntry
        {
            Amount = -1,
            Category = "Invalid"
        });

        Assert.Throws<InvalidDataException>(() =>
            Service().ValidateBackup(JsonSerializer.Serialize(backup)));
    }

    [Fact]
    public void TextExport_ContainsEveryModuleAndUnicode()
    {
        var text = BackupService.BuildTextBackup(CompleteBackup());

        Assert.Contains("LOGBOOK", text);
        Assert.Contains("TODO", text);
        Assert.Contains("NOTEBOOK", text);
        Assert.Contains("CALENDAR", text);
        Assert.Contains("PERSONAL ACCOUNT", text);
        Assert.Contains("BLOG", text);
        Assert.Contains("Türkçe not", text);
    }

    [Fact]
    public void ExcelExport_IsValidPackageWithSixSheetsAndSafeCellTypes()
    {
        var bytes = ExcelBackupWriter.Create(CompleteBackup());
        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("xl/workbook.xml"));
        Assert.NotNull(archive.GetEntry("xl/styles.xml"));
        Assert.Equal(6, archive.Entries.Count(entry =>
            entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)));

        var sheet = LoadXml(archive, "xl/worksheets/sheet6.xml");
        XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Empty(sheet.Descendants(main + "f"));
        Assert.Contains(sheet.Descendants(main + "t"), node =>
            node.Value == "'=FORMULA()");
        var datedSheet = LoadXml(archive, "xl/worksheets/sheet3.xml");
        Assert.Contains(datedSheet.Descendants(main + "c"), cell =>
            (string?)cell.Attribute("s") == "1" && cell.Element(main + "v") is not null);
    }

    internal static LifeDeckBackup CompleteBackup()
    {
        var id = Guid.NewGuid();

        return new LifeDeckBackup
        {
            CreatedAtUtc = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero),
            Data = new Dictionary<string, List<JsonElement>>
            {
                ["dives"] = new() { Element(new DiveEntry
                    { Id = id, Date = new DateTime(2026, 1, 2), Location = "Kaş", DiveSite = "Canyon", MaxDepthMeters = 18.5m }) },
                ["todos"] = new() { Element(new TodoItem
                    { Id = Guid.NewGuid(), Text = "Test backup" }) },
                ["notes"] = new() { Element(new NoteEntry
                    { Id = Guid.NewGuid(), Title = "Unicode", Content = "Türkçe not", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow }) },
                ["appointments"] = new() { Element(new AppointmentEntry
                    { Id = Guid.NewGuid(), Title = "Meeting", Date = new DateTime(2026, 1, 3), Time = "09:30", DurationMinutes = 30 }) },
                ["transactions"] = new() { Element(new TransactionEntry
                    { Id = Guid.NewGuid(), Date = new DateTime(2026, 1, 4), Type = "Income", Amount = 12.34m, Currency = "TRY", Category = "Test" }) },
                ["blogPosts"] = new() { Element(new BlogPost
                    { Id = Guid.NewGuid(), Title = "Post", Content = "=FORMULA()", Tags = new List<string> { "test" }, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow }) }
            }
        };
    }

    private static BackupService Service()
    {
        var js = new FakeJsRuntime();
        return new BackupService(new BrowserStorageService(js), js);
    }

    private static JsonElement Element<T>(T value) =>
        JsonSerializer.SerializeToElement(value);

    private static XDocument LoadXml(ZipArchive archive, string path)
    {
        using var reader = archive.GetEntry(path)!.Open();
        return XDocument.Load(reader);
    }
}
