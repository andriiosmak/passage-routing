using Xunit;

namespace Passage.Routing.Tests;

// Exercise provisioning without changing the shared real-data router.
[Xunit.Trait("Category", "Infrastructure")]
public class IndexTests : IDisposable
{
    private readonly DirectoryInfo cache = Directory.CreateTempSubdirectory();

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task MissingOfflineCacheFailsBeforeRouting()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => MaritimeRouteService.CreateIndexedDefaultAsync(cache.FullName, false));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task TruncatedDownloadCanBeRetried()
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => GlobalLandIndex.PrepareAsync(cache.FullName, true,
                (output, token) => output.WriteAsync(new byte[10], token).AsTask()));
        }
        Assert.Empty(cache.GetFiles("*.partial", SearchOption.AllDirectories));
        Assert.Empty(cache.GetFiles("*.sqlite", SearchOption.AllDirectories));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task CancelledProvisioningDoesNotStartTransfer()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GlobalLandIndex.PrepareAsync(cache.FullName, cancellationToken: new CancellationToken(true)));
    }

    [Trait("Suite", "Infrastructure")]
    [Fact]
    public void Published_index_uses_the_pinned_manifest_version()
    {
        using var resource = typeof(ShorelineCache).Assembly.GetManifestResourceStream("Passage.Routing.Shoreline")!;
        using var manifest = System.Text.Json.JsonDocument.Parse(resource);
        Assert.Equal(64, manifest.RootElement.GetProperty("index_sha256").GetString()!.Length);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "data", "open-sea", ShorelineCache.Version, "land-index.sqlite"),
            ShorelineCache.PublishedPath);
    }

    public void Dispose() => cache.Delete(true);
}
