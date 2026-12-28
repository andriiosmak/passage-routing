namespace Passage.Routing.Contracts;


// Represents a geographic stop or route point; output longitude may be unwrapped beyond ±180.
public sealed record GeoPoint(double Latitude, double Longitude)
{
    // A schematic terminal reference link meets an approximate directory point; it is not navigable water geometry.
    public bool IsPortReference { get; init; }
    // Persist requests as RouteStop with explicit Kind. Legacy JSON omits this flag.
    // Input policy only; selected coordinates may never use port anchoring.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCoordinateEndpoint { get; init; }
}
