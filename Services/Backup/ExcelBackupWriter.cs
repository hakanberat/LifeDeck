
using System.IO.Compression;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using LifeDeck.Models;

namespace LifeDeck.Services.Backup;

public static class ExcelBackupWriter
{
    private static readonly XNamespace Main =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly XNamespace OfficeRel =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly XNamespace PackageRel =
        "http://schemas.openxmlformats.org/package/2006/relationships";

    private static readonly XNamespace ContentTypes =
        "http://schemas.openxmlformats.org/package/2006/content-types";

    private sealed record SheetDefinition(
        string Name,
        string Key,
        string[] Columns);

    private static readonly SheetDefinition[] Sheets =
    {
        new("Logbook", "dives", new[]
        {
            "Id", "Date", "Location", "DiveSite",
            "MaxDepthMeters", "BottomTimeMinutes",
            "DiveType", "Tank", "SuitType", "SuitLength",
            "SuitThicknessMm", "WeightKg", "Buddy",
            "Notes", "CreatedAt"
        }),

        new("Todo", "todos", new[]
        {
            "Id", "Text", "IsCompleted", "CreatedAt"
        }),

        new("Notebook", "notes", new[]
        {
            "Id", "Title", "Content", "CreatedAt",
            "UpdatedAt"
        }),

        new("Calendar", "appointments", new[]
        {
            "Id", "Title", "Date", "Time",
            "DurationMinutes", "Type", "Location",
            "Description", "CreatedAt"
        }),

        new("Transactions", "transactions", new[]
        {
            "Id", "Date", "Type", "Amount",
            "Currency", "Category", "PaymentMethod",
            "Description", "CreatedAt"
        }),

        new("Blog", "blogPosts", new[]
        {
            "Id", "Title", "Content", "Tags",
            "CreatedAt", "UpdatedAt"
        })
    };

    public static byte[] Create(LifeDeckBackup backup)
    {
        using var memory = new MemoryStream();

        using (var zip = new ZipArchive(
            memory,
            ZipArchiveMode.Create,
            leaveOpen: true))
        {
            CreateContentTypes(zip);
            CreatePackageRelationships(zip);
            CreateWorkbook(zip);
            CreateWorkbookRelationships(zip);
            CreateStyles(zip);

            for (int i = 0; i < Sheets.Length; i++)
            {
                CreateWorksheet(zip, backup, Sheets[i], i + 1);
            }
        }

        return memory.ToArray();
    }

    private static void CreateContentTypes(ZipArchive zip)
    {
        var root = new XElement(ContentTypes + "Types",
            new XElement(ContentTypes + "Default",
                new XAttribute("Extension", "rels"),
                new XAttribute("ContentType",
                    "application/vnd.openxmlformats-package.relationships+xml")),

            new XElement(ContentTypes + "Default",
                new XAttribute("Extension", "xml"),
                new XAttribute("ContentType", "application/xml")),

            new XElement(ContentTypes + "Override",
                new XAttribute("PartName", "/xl/workbook.xml"),
                new XAttribute("ContentType",
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),

            new XElement(ContentTypes + "Override",
                new XAttribute("PartName", "/xl/styles.xml"),
                new XAttribute("ContentType",
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"))
        );

        for (int i = 1; i <= Sheets.Length; i++)
        {
            root.Add(new XElement(ContentTypes + "Override",
                new XAttribute(
                    "PartName", $"/xl/worksheets/sheet{i}.xml"),
                new XAttribute("ContentType",
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
        }

        root.Add(new XElement(PackageRel + "Relationship",
            new XAttribute("Id", $"rId{Sheets.Length + 1}"),
            new XAttribute("Type",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"),
            new XAttribute("Target", "styles.xml")));

        AddXml(zip, "[Content_Types].xml", new XDocument(root));
    }

    private static void CreatePackageRelationships(ZipArchive zip)
    {
        var root = new XElement(PackageRel + "Relationships",
            new XElement(PackageRel + "Relationship",
                new XAttribute("Id", "rId1"),
                new XAttribute("Type",
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                new XAttribute("Target", "xl/workbook.xml"))
        );

        AddXml(zip, "_rels/.rels", new XDocument(root));
    }

    private static void CreateWorkbook(ZipArchive zip)
    {
        var sheets = new XElement(Main + "sheets");

        for (int i = 0; i < Sheets.Length; i++)
        {
            sheets.Add(new XElement(Main + "sheet",
                new XAttribute("name", Sheets[i].Name),
                new XAttribute("sheetId", i + 1),
                new XAttribute(OfficeRel + "id", $"rId{i + 1}")));
        }

        var workbook = new XElement(Main + "workbook",
            new XAttribute(XNamespace.Xmlns + "r", OfficeRel),
            sheets);

        AddXml(zip, "xl/workbook.xml", new XDocument(workbook));
    }

    private static void CreateWorkbookRelationships(
        ZipArchive zip)
    {
        var root = new XElement(PackageRel + "Relationships");

        for (int i = 1; i <= Sheets.Length; i++)
        {
            root.Add(new XElement(PackageRel + "Relationship",
                new XAttribute("Id", $"rId{i}"),
                new XAttribute("Type",
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                new XAttribute("Target",
                    $"worksheets/sheet{i}.xml")));
        }

        AddXml(
            zip,
            "xl/_rels/workbook.xml.rels",
            new XDocument(root));
    }

    private static void CreateWorksheet(
        ZipArchive zip,
        LifeDeckBackup backup,
        SheetDefinition definition,
        int sheetNumber)
    {
        var rows = backup.Data[definition.Key];

        // Preserve additional properties if models evolve.
        var columns = definition.Columns
            .Concat(rows.SelectMany(row =>
                row.EnumerateObject().Select(p => p.Name)))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var sheetData = new XElement(Main + "sheetData");

        var header = new XElement(
            Main + "row",
            new XAttribute("r", 1));

        for (int i = 0; i < columns.Length; i++)
        {
            header.Add(TextCell(
                $"{ColumnName(i)}1",
                columns[i]));
        }

        sheetData.Add(header);

        for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            int excelRow = rowIndex + 2;

            var row = new XElement(
                Main + "row",
                new XAttribute("r", excelRow));

            var record = rows[rowIndex];

            for (int columnIndex = 0;
                 columnIndex < columns.Length;
                 columnIndex++)
            {
                string reference =
                    $"{ColumnName(columnIndex)}{excelRow}";

                if (!record.TryGetProperty(
                    columns[columnIndex], out var value))
                {
                    continue;
                }

                row.Add(CreateCell(reference, columns[columnIndex], value));
            }

            sheetData.Add(row);
        }

        var worksheet = new XElement(
            Main + "worksheet",
            sheetData);

        AddXml(
            zip,
            $"xl/worksheets/sheet{sheetNumber}.xml",
            new XDocument(worksheet));
    }

    private static XElement CreateCell(
        string reference,
        string columnName,
        JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            return new XElement(Main + "c",
                new XAttribute("r", reference),
                new XElement(Main + "v", value.GetRawText()));
        }

        if (value.ValueKind is JsonValueKind.True
            or JsonValueKind.False)
        {
            return new XElement(Main + "c",
                new XAttribute("r", reference),
                new XAttribute("t", "b"),
                new XElement(Main + "v",
                    value.GetBoolean() ? "1" : "0"));
        }

        if (value.ValueKind == JsonValueKind.String &&
            IsDateColumn(columnName) &&
            TryGetExcelDate(value.GetString(), out var excelDate))
        {
            return new XElement(Main + "c",
                new XAttribute("r", reference),
                new XAttribute("s", 1),
                new XElement(Main + "v",
                    excelDate.ToString("0.###############", CultureInfo.InvariantCulture)));
        }

        string text = FormatValue(value);

        return TextCell(reference, text);
    }

    private static XElement TextCell(
        string reference,
        string text)
    {
        return new XElement(Main + "c",
            new XAttribute("r", reference),
            new XAttribute("t", "inlineStr"),
            new XElement(Main + "is",
                new XElement(Main + "t",
                    new XAttribute(
                        XNamespace.Xml + "space", "preserve"),
                    text)));
    }

    private static string FormatValue(JsonElement value)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.String =>
                value.GetString() ?? string.Empty,

            JsonValueKind.Null =>
                string.Empty,

            JsonValueKind.Array =>
                string.Join(", ",
                    value.EnumerateArray().Select(
                        item => item.ToString())),

            _ => value.ToString()
        };

        return ProtectSpreadsheetText(text);
    }

    private static bool IsDateColumn(string columnName) =>
        columnName is "Date" or "CreatedAt" or "UpdatedAt";

    private static bool TryGetExcelDate(string? text, out double value)
    {
        value = default;

        if (!DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var date))
        {
            return false;
        }

        var utc = date.UtcDateTime;
        if (utc.Year < 1900 || utc.Year > 9999)
            return false;

        value = utc.ToOADate();
        return true;
    }

    private static string ProtectSpreadsheetText(string text)
    {
        if (text.Length == 0)
            return text;

        return text[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            ? "'" + text
            : text;
    }

    private static void CreateStyles(ZipArchive zip)
    {
        var styleSheet = new XElement(Main + "styleSheet",
            new XElement(Main + "numFmts",
                new XAttribute("count", 1),
                new XElement(Main + "numFmt",
                    new XAttribute("numFmtId", 164),
                    new XAttribute("formatCode", "yyyy-mm-dd hh:mm:ss"))),
            new XElement(Main + "fonts",
                new XAttribute("count", 1),
                new XElement(Main + "font",
                    new XElement(Main + "sz", new XAttribute("val", 11)),
                    new XElement(Main + "name", new XAttribute("val", "Calibri")))),
            new XElement(Main + "fills",
                new XAttribute("count", 2),
                new XElement(Main + "fill",
                    new XElement(Main + "patternFill", new XAttribute("patternType", "none"))),
                new XElement(Main + "fill",
                    new XElement(Main + "patternFill", new XAttribute("patternType", "gray125")))),
            new XElement(Main + "borders",
                new XAttribute("count", 1),
                new XElement(Main + "border",
                    new XElement(Main + "left"),
                    new XElement(Main + "right"),
                    new XElement(Main + "top"),
                    new XElement(Main + "bottom"),
                    new XElement(Main + "diagonal"))),
            new XElement(Main + "cellStyleXfs",
                new XAttribute("count", 1),
                new XElement(Main + "xf",
                    new XAttribute("numFmtId", 0),
                    new XAttribute("fontId", 0),
                    new XAttribute("fillId", 0),
                    new XAttribute("borderId", 0))),
            new XElement(Main + "cellXfs",
                new XAttribute("count", 2),
                new XElement(Main + "xf",
                    new XAttribute("numFmtId", 0),
                    new XAttribute("fontId", 0),
                    new XAttribute("fillId", 0),
                    new XAttribute("borderId", 0),
                    new XAttribute("xfId", 0)),
                new XElement(Main + "xf",
                    new XAttribute("numFmtId", 164),
                    new XAttribute("fontId", 0),
                    new XAttribute("fillId", 0),
                    new XAttribute("borderId", 0),
                    new XAttribute("xfId", 0),
                    new XAttribute("applyNumberFormat", 1))));

        AddXml(zip, "xl/styles.xml", new XDocument(styleSheet));
    }

    private static string ColumnName(int index)
    {
        var name = new StringBuilder();
        index++;

        while (index > 0)
        {
            index--;
            name.Insert(0, (char)('A' + index % 26));
            index /= 26;
        }

        return name.ToString();
    }

    private static void AddXml(
        ZipArchive zip,
        string path,
        XDocument document)
    {
        var entry = zip.CreateEntry(
            path,
            CompressionLevel.Optimal);

        using var stream = entry.Open();
        document.Save(stream);
    }
}
