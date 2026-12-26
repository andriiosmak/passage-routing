using Passage.Routing.Coastal;

namespace Passage.Routing;

// Verifies and opens the global shoreline for indexed routing.
public static class GlobalLandIndex
{
    public const string Version = ShorelineCache.Version;

    public static async Task<string> PrepareAsync(
        string cacheDirectory,
        bool allowDownload = true,
        Func<Stream, CancellationToken, Task>? download = null,
        CancellationToken cancellationToken = default
    ) {
        var (path, hash) = await ShorelineCache.PrepareAsync(cacheDirectory, allowDownload, download, cancellationToken);
        GlobalLandReference.Register(path, hash);
        return path;
    }
}
