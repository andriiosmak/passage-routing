using Passage.Routing;

try
{
    var (path, _) = await ShorelineCache.PrepareAsync(ShorelineCache.DefaultDirectory);
    Console.WriteLine(Path.GetFullPath(path));
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Passage.Routing could not prepare the shoreline. {error.Message} " +
        "Set PASSAGE_GLOBAL_LAND_INDEX_PATH to a verified file or set PassageRoutingPrepare=false to defer until startup.");
    return 1;
}
