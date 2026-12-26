using Xunit;

namespace Passage.Routing.Tests;

// Exercise provisioning without changing the shared real-data router.
public class IndexTests : IDisposable
{
    private readonly DirectoryInfo cache = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task MissingOfflineCacheFailsBeforeRouting()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => MaritimeRouteService.CreateIndexedDefaultAsync(cache.FullName, false));
    }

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

    [Fact]
    public async Task CancelledProvisioningDoesNotStartTransfer()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GlobalLandIndex.PrepareAsync(cache.FullName, cancellationToken: new CancellationToken(true)));
    }

    public void Dispose() => cache.Delete(true);
}
