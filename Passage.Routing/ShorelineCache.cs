using System.Security.Cryptography;
using System.Text.Json;

namespace Passage.Routing;

// Provisions the pinned shoreline before indexed routing begins.
internal static class ShorelineCache
{
    public const string Version = "2026-12-22";
    internal static string DefaultDirectory =>
        Environment.GetEnvironmentVariable("PASSAGE_ROUTING_CACHE") is { Length: > 0 } cache
            ? Path.GetFullPath(cache)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".passage", "routing");

    internal static bool DownloadsEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("PASSAGE_ROUTING_ALLOW_DOWNLOAD"), "false", StringComparison.OrdinalIgnoreCase);

    internal static string PublishedPath => Path.Combine(AppContext.BaseDirectory, "data", "open-sea", Version, "land-index.sqlite");

    // Keep only simultaneous checks. A later independent open still rehashes the complete file.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<bool>>> Verifications =
        new(StringComparer.Ordinal);
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(30) };

    public static async Task<(string Path, string Hash)> PrepareAsync(
        string cacheDirectory,
        bool allowDownload = true,
        Func<Stream, CancellationToken, Task>? download = null,
        CancellationToken cancellationToken = default,
        bool preferPublished = false,
        string? deploymentOverride = null
    ) {
        cancellationToken.ThrowIfCancellationRequested();
        using var resource = typeof(ShorelineCache).Assembly.GetManifestResourceStream("Passage.Routing.Shoreline")!;
        using var manifest = JsonDocument.Parse(resource);
        RequirePinnedVersion(manifest.RootElement.GetProperty("dataset_version").GetString());
        var hash = manifest.RootElement.GetProperty("index_sha256").GetString()!;
        var size = manifest.RootElement.GetProperty("index_bytes").GetInt64();
        var configured = deploymentOverride ?? Environment.GetEnvironmentVariable("PASSAGE_GLOBAL_LAND_INDEX_PATH");
        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = preferPublished && File.Exists(PublishedPath) ? PublishedPath : null;
        }
        var directory = Path.GetFullPath(Path.Combine(cacheDirectory, Version, hash));
        var path = configured is null ? Path.Combine(directory, "land-index.sqlite") : Path.GetFullPath(configured);
        if (configured is null)
        {
            Directory.CreateDirectory(directory);
            // Immutable published files need no writer lease, and cache hits avoid lock contention.
            if (await VerifyExistingAsync(path, size, hash, cancellationToken))
                return (path, hash);
        }
        await using var lease = configured is null ? await LockAsync(directory, cancellationToken) : null;
        if (!await VerifyExistingAsync(path, size, hash, cancellationToken))
        {
            if (configured != null || !allowDownload || !DownloadsEnabled) throw new FileNotFoundException($"Missing or invalid shoreline at {path}.", path);
            var temporary = path + "." + Guid.NewGuid() + ".partial";
            try
            {
                await using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (download != null) await download(output, cancellationToken);
                    else await FetchAsync(output, size, cancellationToken);
                }
                if (!await ValidAsync(temporary, size, hash, cancellationToken))
                {
                    throw new InvalidDataException("Invalid shoreline download.");
                }
                File.Move(temporary, path, true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        return (path, hash);
    }

    private static async Task<bool> VerifyExistingAsync(string path, long size, string hash, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(path)) return false;
        // The hash belongs to the file. Each waiter owns only its wait and can leave independently.
        var pending = Verifications.GetOrAdd(path, key =>
            new Lazy<Task<bool>>(() => ValidAsync(key, size, hash, default), LazyThreadSafetyMode.ExecutionAndPublication));
        var verification = pending.Value;
        _ = verification.ContinueWith(completed =>
        {
            // Observe errors even if all callers cancelled their waits.
            _ = completed.Exception;
            Verifications.TryRemove(new KeyValuePair<string, Lazy<Task<bool>>>(path, pending));
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await verification.WaitAsync(token);
    }

    internal static void RequirePinnedVersion(string? datasetVersion)
    {
        if (datasetVersion is not { Length: >= 10 } timestamp ||
            timestamp[..10] != Version)
            throw new InvalidDataException("Embedded shoreline version differs from the preparation assembly.");
    }

    internal static async Task<FileStream> LockAsync(string directory, CancellationToken token)
    {
        var path = Path.Combine(directory, "index.lock");
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 1800)
            {
                await Task.Delay(1000, token);
            }
        }
    }

    private static async Task<bool> ValidAsync(string path, long size, string hash, CancellationToken token)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != size) return false;
        await using var input = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token)) == hash;
    }

    private static async Task FetchAsync(Stream output, long remaining, CancellationToken token)
    {
        var url = $"https://github.com/andriiosmak/passage-routing/releases/download/data-{Version.Replace('-', '.')}/land-index.sqlite";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        token = timeout.Token;
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await CopyBoundedAsync(input, output, remaining, token);
    }

    // Count bytes on the actual response stream. A declared Content-Length is insufficient.
    internal static async Task CopyBoundedAsync(Stream input, Stream output, long remaining, CancellationToken token)
    {
        var buffer = new byte[131072];
        while (await input.ReadAsync(buffer, token) is var count && count > 0)
        {
            remaining -= count;
            if (remaining < 0) throw new InvalidDataException("Oversized shoreline.");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
        }
    }
}
