using System.Text.Json;
using Passage.Routing.Contracts;

namespace Passage.Routing.Approaches;

// Reads and validates the embedded country approach definitions using a common schema.
internal static class CountryApproachLoader
{
    private const string ResourcePrefix = "Passage.Routing.Approaches.Data.";

    internal static IEnumerable<PortApproachDefinition> Load()
    {
        return Validate(RoutingData.ResourceNames(ResourcePrefix).SelectMany(ReadResource).ToArray());
    }

    internal static PortApproachDefinition[] Validate(PortApproachDefinition[] definitions)
    {
        if (definitions.Length == 0)
        {
            throw new InvalidDataException("The bundled port approach catalogue is empty.");
        }
        // The geographic composition order is part of the bundled dataset.
        var corridorOrders = definitions.Where(definition => definition.RiverCorridorOrder > 0)
            .Select(definition => definition.RiverCorridorOrder).ToArray();
        if (corridorOrders.Distinct().Count() != corridorOrders.Length)
        {
            throw new InvalidDataException("Duplicate river corridor order in the port approach catalogue.");
        }
        return definitions;
    }

    private static IEnumerable<PortApproachDefinition> ReadResource(string resource)
    {
        using var stream = RoutingData.Open(resource);
        using var document = JsonDocument.Parse(stream);
        return ReadCountry(document.RootElement).ToArray();
    }

    internal static IEnumerable<PortApproachDefinition> ReadCountry(JsonElement country)
    {
        var waterways = new Dictionary<string, ApproachWaterway>(StringComparer.Ordinal);
        if (country.TryGetProperty("waterways", out var shared))
        {
            foreach (var item in shared.EnumerateArray())
            {
                var identifier = ReadRequiredText(item, "id");
                waterways.Add(identifier, new ApproachWaterway(ReadGuide(item.GetProperty("guide"))));
            }
        }

        foreach (var port in country.GetProperty("ports").EnumerateArray())
        {
            yield return ReadPort(port, waterways);
        }
    }

    private static PortApproachDefinition ReadPort(JsonElement port, IReadOnlyDictionary<string, ApproachWaterway> waterways)
    {
        var name = ReadRequiredText(port, "name");
        var aliases = port.GetProperty("aliases").EnumerateArray().Select(coordinate => RoutingData.ReadCoordinate(coordinate)).ToArray();
        if (aliases.Length == 0)
        {
            throw new InvalidDataException($"Port approach {name} requires at least one directory alias.");
        }
        var identifier = port.TryGetProperty("identifier", out _) ? ReadRequiredText(port, "identifier") : null;
        var gateway = ReadOptionalPoint(port, "gateway");
        var additionalWaypoint = ReadOptionalPoint(port, "additionalWaypoint");
        var corridorOrder = port.TryGetProperty("riverCorridorOrder", out var order) ? order.GetInt32() : 0;
        var waterwayStart = port.TryGetProperty("waterwayStart", out var offset) ? offset.GetInt32() : 0;
        int? waterwayEnd = port.TryGetProperty("waterwayEnd", out var end) ? end.GetInt32() : null;
        var verifiedFairwaySource = ReadOptionalText(port, "verifiedFairwaySource");
        IReadOnlyList<GeoPoint>? guide = port.TryGetProperty("guide", out var coordinates) ? ReadGuide(coordinates) : null;
        ApproachWaterway? waterway = null;
        if (port.TryGetProperty("waterway", out _))
        {
            if (guide is not null || !waterways.TryGetValue(ReadRequiredText(port, "waterway"), out waterway) ||
                waterwayStart < 0 || waterwayStart >= waterway.Guide.Count - 1 ||
                waterwayEnd <= waterwayStart || waterwayEnd >= waterway.Guide.Count)
            {
                throw new InvalidDataException($"Port approach {name} has an invalid shared waterway or anchor index.");
            }
            // Inland approaches can hand off to the network before the last mapped estuary point.
            var last = waterwayEnd ?? waterway.Guide.Count - 1;
            var sharedGuide = waterway.Guide.Skip(waterwayStart).Take(last - waterwayStart + 1);
            if (port.TryGetProperty("branch", out var branchCoordinates))
            {
                var branch = ReadGuide(branchCoordinates);
                if (branch[^1] != waterway.Guide[waterwayStart])
                {
                    throw new InvalidDataException($"Port approach {name} branch must join its declared waterway anchor.");
                }
                sharedGuide = branch.Take(branch.Count - 1).Concat(sharedGuide);
            }
            guide = Array.AsReadOnly(sharedGuide.ToArray());
        }
        else if (waterwayStart != 0 || waterwayEnd is not null || port.TryGetProperty("branch", out _))
        {
            throw new InvalidDataException($"Port approach {name} has an anchor index or branch without a shared waterway.");
        }
        if ((guide is null && additionalWaypoint is null) || corridorOrder < 0 || (corridorOrder > 0 && guide is null) ||
            (verifiedFairwaySource is not null && guide is null))
        {
            throw new InvalidDataException($"Port approach {name} has no guide or waypoint, or invalid corridor metadata.");
        }
        var outerGuide = port.TryGetProperty("outerGuide", out var outer) ? ReadGuide(outer) : null;
        if (outerGuide is not null && (guide is null || outerGuide.Count == 0))
        {
            throw new InvalidDataException($"Port approach {name} needs an inner guide before a gateway extension.");
        }
        return new(
            Array.AsReadOnly(aliases),
            guide,
            identifier,
            gateway,
            corridorOrder,
            additionalWaypoint,
            waterway,
            waterwayStart,
            verifiedFairwaySource,
            waterwayEnd,
            outerGuide
        );
    }

    private static IReadOnlyList<GeoPoint> ReadGuide(JsonElement coordinates) =>
        Array.AsReadOnly(RoutingData.ReadLineCoordinates(coordinates));

    private static GeoPoint? ReadOptionalPoint(JsonElement item, string property) =>
        item.TryGetProperty(property, out var coordinate) ? RoutingData.ReadCoordinate(coordinate) : null;

    private static string? ReadOptionalText(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value)) return null;
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text) || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidDataException($"Port approach {property} must be an absolute HTTP(S) URL.");
        }
        return text;
    }

    private static string ReadRequiredText(JsonElement item, string property)
    {
        var value = item.GetProperty(property).GetString();
        return string.IsNullOrWhiteSpace(value) ? throw new InvalidDataException($"Approach data requires a non-empty {property}.") : value;
    }
}
