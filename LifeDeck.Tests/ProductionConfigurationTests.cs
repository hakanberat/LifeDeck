using System.Text.Json;

namespace LifeDeck.Tests;

public sealed class ProductionConfigurationTests
{
    [Fact]
    public void Manifest_HasInstallableApplicationMetadataAndIcons()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(TestProjectPaths.ProjectRoot, "wwwroot", "manifest.webmanifest")));
        var root = manifest.RootElement;

        Assert.Equal("standalone", root.GetProperty("display").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("name").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("start_url").GetString()));
        Assert.Contains(root.GetProperty("icons").EnumerateArray(), icon =>
            icon.GetProperty("sizes").GetString() == "512x512");
    }

    [Fact]
    public void PublishedServiceWorker_PreservesDataAndUsesVersionedAtomicInstall()
    {
        var source = File.ReadAllText(Path.Combine(
            TestProjectPaths.ProjectRoot,
            "wwwroot",
            "service-worker.published.js"));

        Assert.Contains("assetsManifest.version", source);
        Assert.Contains("cache.addAll", source);
        Assert.Contains("SKIP_WAITING", source);
        Assert.Contains("/healthz", source);
        Assert.DoesNotContain("localStorage", source, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Index_UsesLocalAssetsAndNoInlineExecutableScript()
    {
        var html = File.ReadAllText(Path.Combine(
            TestProjectPaths.ProjectRoot,
            "wwwroot",
            "index.html"));

        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http://", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("js/storage.js", html);
        Assert.Contains("js/pwa.js", html);
    }

    [Fact]
    public void ProductionServer_UsesDeferredSecurityHeadersAndFingerprintOnlyImmutableCaching()
    {
        var caddy = File.ReadAllText(Path.Combine(
            TestProjectPaths.ProjectRoot,
            "Caddyfile"));

        Assert.Contains("defer", caddy);
        Assert.Contains("-Server", caddy);
        Assert.Contains("handle_errors", caddy);
        Assert.Contains("Cache-Control \"no-store\"", caddy);
        Assert.Contains("[a-z0-9]{10}", caddy);
        Assert.DoesNotContain("@immutable path /_framework/*", caddy);
    }

    [Fact]
    public void ContainerMetadata_DoesNotClaimAnUnapprovedLicense()
    {
        var dockerfile = File.ReadAllText(Path.Combine(
            TestProjectPaths.ProjectRoot,
            "Dockerfile"));

        Assert.DoesNotContain("org.opencontainers.image.licenses", dockerfile);
        Assert.Contains("10.0.404-noble", dockerfile);
    }

    [Fact]
    public void ContinuousIntegration_PublishesTheTransferredVerifiedImageOnly()
    {
        var workflow = File.ReadAllText(Path.Combine(
            TestProjectPaths.ProjectRoot,
            ".github",
            "workflows",
            "ci.yml"));

        Assert.Equal(1, CountOccurrences(workflow, "docker/build-push-action@"));
        Assert.Contains("verified-image-${{ github.run_id }}", workflow);
        Assert.Contains("actions/download-artifact@", workflow);
        Assert.Contains("sha256sum --check", workflow);
        Assert.Contains("gh attestation verify", workflow);
        Assert.Contains("persist-credentials: false", workflow);
        Assert.DoesNotContain("ignore-unfixed: true", workflow);
    }

    [Fact]
    public void Deployment_UsesCompleteSecurityGateAndVerifiedRollback()
    {
        var updateScript = File.ReadAllText(Path.Combine(
            TestProjectPaths.ProjectRoot,
            "deploy",
            "lifedeck-update.sh"));

        Assert.Contains("--source-ref refs/heads/main", updateScript);
        Assert.Contains("--source-digest", updateScript);
        Assert.Contains("--status success", updateScript);
        Assert.Contains("--ignore-unfixed=false", updateScript);
        Assert.Contains("ROLLBACK FAILED", updateScript);
        Assert.Contains("mktemp", updateScript);
        Assert.DoesNotContain("docker system prune", updateScript);
        Assert.DoesNotContain("docker image prune", updateScript);
    }

    [Fact]
    public void Project_ExcludesGeneratedEvidenceFromProductionPublish()
    {
        var project = File.ReadAllText(Path.Combine(
            TestProjectPaths.ProjectRoot,
            "LifeDeck.csproj"));

        Assert.Contains("TestResults\\**\\*", project);
        Assert.Contains("Coverage\\**\\*", project);
        Assert.Contains("artifacts\\**\\*", project);
    }

    private static int CountOccurrences(string source, string value) =>
        source.Split(value, StringSplitOptions.None).Length - 1;
}
