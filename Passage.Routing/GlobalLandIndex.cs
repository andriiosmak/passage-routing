using System.Security.Cryptography;
using System.Text.Json;
using Passage.Routing.Coastal;

namespace Passage.Routing;

// Provisions the pinned shoreline before indexed routing begins.
public static class GlobalLandIndex
{
    public const string Version = "2026-12-22";
    private static readonly SemaphoreSlim Gate = new(1);
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(30) };

    public static async Task<string> PrepareAsync(
        string cacheDirectory,
        bool allowDownload = true,
        Func<Stream, CancellationToken, Task>? download = null,
        CancellationToken cancellationToken = default
    ) {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            using var resource = typeof(GlobalLandIndex).Assembly.GetManifestResourceStream("Passage.Routing.Shoreline")!;
            using var manifest = JsonDocument.Parse(resource);
            var hash = manifest.RootElement.GetProperty("index_sha256").GetString()!;
            var size = manifest.RootElement.GetProperty("index_bytes").GetInt64();
            var configured = Environment.GetEnvironmentVariable("PASSAGE_GLOBAL_LAND_INDEX_PATH");
            var directory = Path.GetFullPath(Path.Combine(cacheDirectory, Version, hash));
            var path = configured ?? Path.Combine(directory, "land-index.sqlite");
            if (configured is null)
            {
                Directory.CreateDirectory(directory);
            }
            await using var lease = configured is null ? await LockAsync(directory, cancellationToken) : null;
            if (!await ValidAsync(path, size, hash, cancellationToken))
            {
                if (configured != null || !allowDownload) throw new FileNotFoundException("Verified shoreline required", path);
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
            GlobalLandReference.Register(path, hash);
            return path;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<FileStream> LockAsync(string directory, CancellationToken token)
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
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[131072];
        while (await input.ReadAsync(buffer, token) is var count && count > 0)
        {
            remaining -= count;
            if (remaining < 0) throw new InvalidDataException("Oversized shoreline.");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
        }
    }
}
