using System.Text.Json;
using LifeDeck.Models;
using LifeDeck.Services.Storage;

namespace LifeDeck.Tests;

public sealed class BrowserStorageServiceTests
{
    [Fact]
    public async Task MissingData_ReturnsNull_AndRecordsRoundTrip()
    {
        var js = new FakeJsRuntime();
        var storage = new BrowserStorageService(js);

        Assert.Null(await storage.GetAsync<List<TodoItem>>(StorageKeys.Todos));

        var items = new List<TodoItem> { new() { Text = "Test" } };
        await storage.SetAsync(StorageKeys.Todos, items);

        var reloaded = await storage.GetAsync<List<TodoItem>>(StorageKeys.Todos);
        Assert.Equal("Test", Assert.Single(reloaded!).Text);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    public async Task CorruptedData_IsPreservedAndReported(string json)
    {
        var js = new FakeJsRuntime();
        js.Storage[StorageKeys.Todos] = json;
        var storage = new BrowserStorageService(js);

        await Assert.ThrowsAsync<BrowserStorageCorruptedException>(() =>
            storage.GetAsync<List<TodoItem>>(StorageKeys.Todos));

        Assert.Equal(json, js.Storage[StorageKeys.Todos]);
    }

    [Fact]
    public async Task QuotaFailure_DoesNotChangeStoredData()
    {
        var original = JsonSerializer.Serialize(
            new List<TodoItem> { new() { Text = "Original" } });
        var js = new FakeJsRuntime { QuotaExceeded = true };
        js.Storage[StorageKeys.Todos] = original;
        var storage = new BrowserStorageService(js);
        var current = await storage.GetAsync<List<TodoItem>>(StorageKeys.Todos);

        await Assert.ThrowsAsync<BrowserStorageWriteException>(() =>
            storage.SetAsync(StorageKeys.Todos,
                new List<TodoItem>(current!) { new() { Text = "New" } }));

        Assert.Equal(original, js.Storage[StorageKeys.Todos]);
    }

    [Fact]
    public async Task MultipleTabChange_IsDetectedInsteadOfOverwritten()
    {
        var js = new FakeJsRuntime();
        js.Storage[StorageKeys.Todos] = "[]";
        var storage = new BrowserStorageService(js);
        await storage.GetAsync<List<TodoItem>>(StorageKeys.Todos);

        js.Storage[StorageKeys.Todos] =
            JsonSerializer.Serialize(new List<TodoItem> { new() { Text = "Other tab" } });

        await Assert.ThrowsAsync<BrowserStorageConflictException>(() =>
            storage.SetAsync(StorageKeys.Todos,
                new List<TodoItem> { new() { Text = "This tab" } }));

        Assert.Contains("Other tab", js.Storage[StorageKeys.Todos]);
    }

    [Fact]
    public async Task UnknownKey_IsRejected()
    {
        var storage = new BrowserStorageService(new FakeJsRuntime());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.GetAsync<object>("unknown"));
    }
}
