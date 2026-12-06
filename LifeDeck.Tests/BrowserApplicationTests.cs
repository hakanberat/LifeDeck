using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace LifeDeck.Tests;

[Trait("Category", "Browser")]
public sealed class BrowserApplicationTests : IAsyncLifetime
{
    private PublishedSiteServer? _server;
    private string _baseUrl = null!;
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private IBrowserContext _context = null!;
    private IPage _page = null!;

    public async Task InitializeAsync()
    {
        var configuredBaseUrl = Environment.GetEnvironmentVariable("LIFEDECK_BASE_URL");
        if (string.IsNullOrWhiteSpace(configuredBaseUrl))
        {
            _server = new PublishedSiteServer();
            _server.Start();
            _baseUrl = _server.BaseUrl;
        }
        else
        {
            if (!Uri.TryCreate(configuredBaseUrl, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttp ||
                !uri.IsLoopback)
            {
                throw new InvalidOperationException(
                    "LIFEDECK_BASE_URL must be an absolute loopback HTTP URL.");
            }

            _baseUrl = configuredBaseUrl.TrimEnd('/') + "/";
        }
        _playwright = await Playwright.CreateAsync();
        Assertions.SetDefaultExpectTimeout(30_000);

        var browserName = (Environment.GetEnvironmentVariable("LIFEDECK_BROWSER") ?? "chromium")
            .ToLowerInvariant();
        var browserType = browserName switch
        {
            "firefox" => _playwright.Firefox,
            "webkit" => _playwright.Webkit,
            "chromium" => _playwright.Chromium,
            _ => throw new InvalidOperationException(
                "LIFEDECK_BROWSER must be chromium, firefox or webkit.")
        };

        var executablePath = Environment.GetEnvironmentVariable(
            "LIFEDECK_BROWSER_EXECUTABLE");

        _browser = await browserType.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            ExecutablePath = string.IsNullOrWhiteSpace(executablePath)
                ? null
                : executablePath
        });
        _context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 }
        });
        _page = await _context.NewPageAsync();
    }

    public async Task DisposeAsync()
    {
        await _page.CloseAsync();
        await _context.DisposeAsync();
        await _browser.DisposeAsync();
        _playwright.Dispose();
        if (_server is not null)
            await _server.DisposeAsync();
    }

    [Fact]
    public async Task PublishedApplication_LoadsEveryRouteWithoutCspErrors()
    {
        var pageErrors = new List<string>();
        _page.PageError += (_, error) =>
        {
            pageErrors.Add(error);
            Console.WriteLine($"PAGE ERROR: {error}");
        };
        _page.Console += (_, message) =>
            Console.WriteLine($"BROWSER {message.Type}: {message.Text}");
        _page.RequestFailed += (_, request) =>
            Console.WriteLine($"REQUEST FAILED: {request.Url} {request.Failure}");

        var routes = new Dictionary<string, string>
        {
            [""] = "A space for everything.",
            ["logbook"] = "Diving Logbook",
            ["todo"] = "Todo List",
            ["notebook"] = "Notebook",
            ["calendar"] = "Calendar",
            ["account"] = "Personal Account",
            ["blog"] = "Blog",
            ["weather"] = "Weather",
            ["currency"] = "Currency Converter",
            ["calculator"] = "Calculator",
            ["backup"] = "Data Backup"
        };

        foreach (var route in routes)
        {
            var response = await _page.GotoAsync(_baseUrl + route.Key);
            Assert.NotNull(response);
            Assert.True(response!.Ok, $"Route {route.Key} returned {response.Status}.");
            await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = route.Value, Exact = true }))
                .ToBeVisibleAsync();
        }

        Assert.Empty(pageErrors);
    }

    [Fact]
    public async Task SixStoredModules_LoadSyntheticRecordsAfterReload()
    {
        await _page.GotoAsync(_baseUrl);
        await _page.EvaluateAsync(
            """
            () => {
              const now = new Date().toISOString();
              localStorage.setItem('lifedeck:dives:v1', JSON.stringify([{ Id: crypto.randomUUID(), Date: '2026-01-02T00:00:00', Location: 'Kaş', DiveSite: 'Canyon', MaxDepthMeters: 18.5, BottomTimeMinutes: 42, DiveType: 'Recreational', Tank: '', SuitType: 'None', SuitLength: '', Buddy: '', Notes: '', CreatedAt: now }]));
              localStorage.setItem('lifedeck:todos:v1', JSON.stringify([{ Id: crypto.randomUUID(), Text: 'Synthetic task', IsCompleted: false, CreatedAt: now }]));
              localStorage.setItem('lifedeck:notes:v1', JSON.stringify([{ Id: crypto.randomUUID(), Title: 'Synthetic note', Content: 'Stored content', CreatedAt: now, UpdatedAt: now }]));
              localStorage.setItem('lifedeck:appointments:v1', JSON.stringify([{ Id: crypto.randomUUID(), Title: 'Synthetic appointment', Date: '2026-01-03T00:00:00', Time: '09:30', DurationMinutes: 30, Type: 'Personal', Location: '', Description: '', CreatedAt: now }]));
              localStorage.setItem('lifedeck:transactions:v1', JSON.stringify([{ Id: crypto.randomUUID(), Date: '2026-01-04T00:00:00', Type: 'Income', Amount: 12.34, Currency: 'TRY', Category: 'Synthetic transaction', PaymentMethod: 'Cash', Description: '', CreatedAt: now }]));
              localStorage.setItem('lifedeck:blogposts:v1', JSON.stringify([{ Id: crypto.randomUUID(), Title: 'Synthetic post', Content: 'Stored post', Tags: ['test'], CreatedAt: now, UpdatedAt: now }]));
            }
            """);

        var checks = new Dictionary<string, string>
        {
            ["logbook"] = "Canyon",
            ["todo"] = "Synthetic task",
            ["notebook"] = "Synthetic note",
            ["calendar"] = "Synthetic appointment",
            ["account"] = "Synthetic transaction",
            ["blog"] = "Synthetic post"
        };

        foreach (var check in checks)
        {
            await _page.GotoAsync(_baseUrl + check.Key);
            await Expect(_page.GetByText(check.Value, new() { Exact = true }).First)
                .ToBeVisibleAsync();
            await _page.ReloadAsync();
            await Expect(_page.GetByText(check.Value, new() { Exact = true }).First)
                .ToBeVisibleAsync();
        }
    }

    [Fact]
    public async Task Todo_CreateEditDeleteAndStorageFailures_AreRecoverable()
    {
        await _page.GotoAsync(_baseUrl + "todo");
        var input = _page.GetByLabel("New task");
        await input.FillAsync("Browser task");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Add Task" }).ClickAsync();
        await Expect(_page.GetByText("Browser task", new() { Exact = true })).ToBeVisibleAsync();

        await _page.GetByRole(AriaRole.Button, new() { Name = "Edit" }).ClickAsync();
        await _page.GetByLabel("Edit task").FillAsync("Edited browser task");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(_page.GetByText("Edited browser task", new() { Exact = true })).ToBeVisibleAsync();

        _page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
        await Expect(_page.GetByText("No tasks yet", new() { Exact = true })).ToBeVisibleAsync();

        await _page.EvaluateAsync(
            """
            () => {
              const original = Storage.prototype.setItem;
              Storage.prototype.setItem = function(key, value) {
                if (key === 'lifedeck:todos:v1') {
                  throw new DOMException('full', 'QuotaExceededError');
                }
                return original.call(this, key, value);
              };
            }
            """);
        await input.FillAsync("Cannot save");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Add Task" }).ClickAsync();
        await Expect(_page.GetByText(
            "Browser storage is full. Export a backup and free browser storage before retrying.",
            new() { Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task MultipleTabs_DoNotSilentlyOverwriteRecords()
    {
        var secondPage = await _context.NewPageAsync();
        await _page.GotoAsync(_baseUrl + "todo");
        var applicationReady = new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 };
        await Expect(_page.GetByText("No tasks yet", new() { Exact = true }))
            .ToBeVisibleAsync(applicationReady);

        await secondPage.GotoAsync(_baseUrl + "todo");
        await Expect(secondPage.GetByText("No tasks yet", new() { Exact = true }))
            .ToBeVisibleAsync(applicationReady);

        await _page.GetByLabel("New task").FillAsync("First tab");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Add Task" }).ClickAsync();

        await secondPage.GetByLabel("New task").FillAsync("Second tab");
        await secondPage.GetByRole(AriaRole.Button, new() { Name = "Add Task" }).ClickAsync();

        await Expect(secondPage.GetByText(
            "This data changed in another tab. Reload the page before saving again.",
            new() { Exact = true })).ToBeVisibleAsync();

        var json = await _page.EvaluateAsync<string>(
            "localStorage.getItem('lifedeck:todos:v1')");
        Assert.Contains("First tab", json);
        Assert.DoesNotContain("Second tab", json);
        await secondPage.CloseAsync();
    }

    [Fact]
    public async Task RestoreCancellationAndWriteFailure_PreserveExistingRecords()
    {
        await _page.GotoAsync(_baseUrl + "backup");
        await _page.EvaluateAsync(
            "localStorage.setItem('lifedeck:todos:v1', JSON.stringify([{Id: crypto.randomUUID(), Text: 'Original', IsCompleted: false, CreatedAt: new Date().toISOString()}]))");
        var json = JsonSerializer.Serialize(BackupServiceTests.CompleteBackup());
        await _page.Locator("input[type=file]").SetInputFilesAsync(new FilePayload
        {
            Name = "LifeDeck-v1.json",
            MimeType = "application/json",
            Buffer = Encoding.UTF8.GetBytes(json)
        });
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "Backup Preview" }))
            .ToBeVisibleAsync();

        _page.Dialog += async (_, dialog) => await dialog.DismissAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Restore Backup (Replace Existing Data)" })
            .ClickAsync();
        var unchanged = await _page.EvaluateAsync<string>(
            "localStorage.getItem('lifedeck:todos:v1')");
        Assert.Contains("Original", unchanged);

        var rollbackResult = await _page.EvaluateAsync<string>(
            """
            async () => {
              const keys = ['lifedeck:dives:v1','lifedeck:todos:v1'];
              localStorage.setItem(keys[0], 'OLD-DIVES');
              localStorage.setItem(keys[1], 'OLD-TODOS');
              const original = Storage.prototype.setItem;
              let newWrites = 0;
              Storage.prototype.setItem = function(key, value) {
                if (String(value).startsWith('NEW-') && ++newWrites === 2) {
                  throw new DOMException('full', 'QuotaExceededError');
                }
                return original.call(this, key, value);
              };
              const module = await import('/js/backup.js');
              const result = module.restoreData({
                [keys[0]]: 'NEW-DIVES',
                [keys[1]]: 'NEW-TODOS'
              });
              Storage.prototype.setItem = original;
              return result + '|' + localStorage.getItem(keys[0]) + '|' + localStorage.getItem(keys[1]);
            }
            """);

        Assert.Equal("failed|OLD-DIVES|OLD-TODOS", rollbackResult);
    }

    [Fact]
    public async Task Pwa_CachesPublishedApplicationAndPreservesDataAcrossUpdateCheck()
    {
        await _page.GotoAsync(_baseUrl);
        var controlled = false;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            controlled = await _page.EvaluateAsync<bool>(
                "() => navigator.serviceWorker.controller !== null");
            if (controlled)
                break;
            await Task.Delay(100);
        }
        Assert.True(controlled, "The published service worker did not control the page.");
        await _page.EvaluateAsync("localStorage.setItem('lifedeck:e2e-marker', 'preserved')");

        await _context.SetOfflineAsync(true);
        try
        {
            await _page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "A space for everything." }))
                .ToBeVisibleAsync();
        }
        finally
        {
            await _context.SetOfflineAsync(false);
        }

        await _page.EvaluateAsync("navigator.serviceWorker.ready.then(registration => registration.update())");
        var marker = await _page.EvaluateAsync<string>(
            "localStorage.getItem('lifedeck:e2e-marker')");
        Assert.Equal("preserved", marker);
    }

    [Fact]
    public async Task ProductionHeadersDeepLinksMissingAssetsAndResponsiveNavigation_Work()
    {
        var response = await _page.GotoAsync(_baseUrl + "notebook");
        Assert.NotNull(response);
        var responseHeaders = await response!.AllHeadersAsync();
        var contentSecurityPolicy = responseHeaders["content-security-policy"];
        if (_server is not null)
            Assert.Equal(_server.ContentSecurityPolicy, contentSecurityPolicy);
        Assert.Contains("default-src 'self'", contentSecurityPolicy);
        Assert.Contains("script-src 'self' 'wasm-unsafe-eval'", contentSecurityPolicy);
        Assert.Equal("nosniff", responseHeaders["x-content-type-options"]);
        Assert.Equal("DENY", responseHeaders["x-frame-options"]);

        var missing = await _context.APIRequest.GetAsync(_baseUrl + "missing.js");
        Assert.Equal(404, missing.Status);
        var missingHeaders = missing.Headers;
        Assert.Equal(contentSecurityPolicy, missingHeaders["content-security-policy"]);
        Assert.Equal("nosniff", missingHeaders["x-content-type-options"]);
        Assert.Equal("DENY", missingHeaders["x-frame-options"]);
        var health = await _context.APIRequest.GetAsync(_baseUrl + "healthz");
        Assert.True(health.Ok);
        Assert.Equal("ok", (await health.TextAsync()).Replace("\\n", "\n").Trim());

        if (_server is null)
        {
            Assert.False(responseHeaders.ContainsKey("server"));
            Assert.False(missingHeaders.ContainsKey("server"));
            Assert.Contains("no-cache", responseHeaders["cache-control"]);
            Assert.Contains("no-store", missingHeaders["cache-control"]);
            Assert.Contains("no-store", health.Headers["cache-control"]);
        }

        await _page.SetViewportSizeAsync(390, 844);
        var menuButton = _page.GetByRole(AriaRole.Button, new() { Name = "Toggle navigation" });
        await Expect(menuButton).ToBeVisibleAsync();
        await menuButton.ClickAsync();
        await Expect(_page.Locator(".ld-shell.nav-open")).ToHaveCountAsync(1);
        await menuButton.FocusAsync();
        await menuButton.FocusAsync();
        await _page.Keyboard.PressAsync("Escape");
        await Expect(_page.Locator(".ld-shell.nav-open")).ToHaveCountAsync(0);
    }

    private static ILocatorAssertions Expect(ILocator locator) =>
        Assertions.Expect(locator);
}
