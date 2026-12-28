namespace Passage.Routing.Contracts;

// A requested maritime stop with an explicit endpoint policy.
public sealed record RouteStop(GeoPoint Position, [property: System.Text.Json.Serialization.JsonRequired] RouteStopKind Kind)
{
    // An explicit curated terminal identifier overrides coordinate alias matching when supplied.
    public string? PortIdentifier { get; init; }

    public static RouteStop Port(string portCode) => new(PortDirectory.Resolve(portCode), RouteStopKind.Port);

    public static RouteStop Port(double latitude, double longitude, string? portIdentifier = null) =>
        new(new(latitude, longitude), RouteStopKind.Port) { PortIdentifier = portIdentifier };

    public static RouteStop Coordinate(double latitude, double longitude) => new(new(latitude, longitude), RouteStopKind.Coordinate);
}
