using Xunit;

namespace Passage.Routing.Tests;

// Prevent accidental network use during offline startup.
public class IndexTests
{
    [Fact]
    public async Task MissingOfflineCacheFailsBeforeRouting()
    {
        var cache = Directory.CreateTempSubdirectory();
        await Assert.ThrowsAsync<FileNotFoundException>(() => MaritimeRouteService.CreateIndexedDefaultAsync(cache.FullName, false));
    }
}
