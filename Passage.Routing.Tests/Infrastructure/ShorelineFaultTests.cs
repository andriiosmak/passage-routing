using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Passage.Routing.Coastal;
using Xunit;

namespace Passage.Routing.Tests;

[Trait("Category", "Infrastructure")]
[Trait("Suite", "Exceptions")]
public sealed class ShorelineFaultTests : IDisposable
{
    private readonly DirectoryInfo home = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task Contended_writer_lock_can_be_cancelled_then_reacquired_without_an_extra_transfer()
    {
        var enter = typeof(ShorelineCache).GetMethod("LockAsync", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<string, CancellationToken, Task<FileStream>>>();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var initial = await Assert.ThrowsAsync<OperationCanceledException>(() => enter(home.FullName, cancelled.Token));
        Assert.Equal(cancelled.Token, initial.CancellationToken);
        Assert.Empty(home.GetFiles());
        using (var first = await enter(home.FullName, default))
        {
            using var caller = new CancellationTokenSource();
            var waiting = enter(home.FullName, caller.Token);
            Assert.False(waiting.IsCompleted);
            caller.Cancel();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            Assert.Equal(caller.Token, error.CancellationToken);
            Assert.True(first.CanWrite);
        }
        using var next = await enter(home.FullName, default);
        Assert.True(next.CanWrite);
    }

    [Fact]
    public async Task The_transfer_rejects_the_first_surplus_byte_before_writing_it()
    {
        using var output = new MemoryStream();
        foreach (var permitted in new long[] { 0, 2 })
        {
            using var incoming = new MemoryStream([2, 4, 6]);
            await Assert.ThrowsAsync<InvalidDataException>(() => ShorelineCache.CopyBoundedAsync(incoming, output, permitted, default));
            Assert.Equal(0, output.Length);
        }
        using var exact = new MemoryStream([2, 4, 6]);
        await ShorelineCache.CopyBoundedAsync(exact, output, 3, default);
        Assert.Equal(new byte[] { 2, 4, 6 }, output.ToArray());
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        exact.Position = 0;
        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ShorelineCache.CopyBoundedAsync(exact, output, 3, stopped.Token));
        Assert.Equal(stopped.Token, cancelled.CancellationToken);
        Assert.Equal(3, output.Length);
    }

    [Fact]
    public void Invalid_sidecars_and_metadata_fail_without_polluting_shared_coverage()
    {
        Assert.Null(GlobalLandReference.CreateDefault(string.Empty, baseDirectory: home.FullName));
        var path = Path.Combine(home.FullName, "candidate.sqlite");
        Assert.Null(GlobalLandReference.CreateDefault(path, null));
        File.WriteAllBytes(path, [0, 1, 2]);
        Assert.Null(GlobalLandReference.CreateDefault(path, null));
        File.WriteAllText(path + ".manifest.json", """{"index_sha256":"mismatch"}""");
        Assert.Null(GlobalLandReference.CreateDefault(path, null));
        var digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        File.WriteAllText(path + ".manifest.json", $$"""{"index_sha256":"{{digest}}"}""");
        // MSBuild interprets "SQLite Error 26:" on stderr as a compiler diagnostic.
        // This assembly runs serially, so scope the capture to the corrupt file probe.
        using var diagnostic = new StringWriter();
        var previous = Console.Error;
        try
        {
            Console.SetError(diagnostic);
            Assert.Null(GlobalLandReference.CreateDefault(path, null));
        }
        finally
        {
            Console.SetError(previous);
        }
        Assert.Contains("SQLite Error 26:", diagnostic.ToString());
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        Assert.Null(GlobalLandReference.CreateDefault(fixture.Path, "checked-by-test"));
        Populate(fixture.Path);
        Assert.NotNull(GlobalLandReference.CreateDefault(fixture.Path, "checked-by-test"));
    }

    [Fact]
    public void Registration_rejects_corruption_then_keeps_only_the_validated_identity()
    {
        // Use a fresh copy of the library so this test cannot register a synthetic global reference for another test.
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            var production = context.LoadFromAssemblyPath(typeof(GlobalLandReference).Assembly.Location);
            var type = production.GetType(typeof(GlobalLandReference).FullName!, throwOnError: true)!;
            var register = type.GetMethod("Register", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Action<string,string>>();
            var invalid = Path.Combine(home.FullName, "absent.sqlite");
            Assert.Throws<InvalidDataException>(() => register(invalid, "missing"));
            using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
            Populate(fixture.Path);
            register(fixture.Path, "checked");
            Assert.Throws<InvalidOperationException>(() => register(invalid, "missing"));
            register(fixture.Path, "checked");
        }
        finally
        {
            context.Unload();
        }
    }

    private static void Populate(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO metadata VALUES ('feature_count','1'),('coverage_extent','-180,-90,180,83.665');
            INSERT INTO shape_bounds VALUES (1,1,2,1,2);
            """;
        command.ExecuteNonQuery();
    }

    public void Dispose() => home.Delete(true);
}
