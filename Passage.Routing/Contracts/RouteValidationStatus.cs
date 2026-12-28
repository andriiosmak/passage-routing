namespace Passage.Routing.Contracts;

/// <summary>Extent and outcome of validation for the returned water geometry.</summary>
public enum RouteValidationStatus
{
    Unknown = 0,
    RegionalOnly = 1,
    IndexedClear = 2,
    ShorelineUnavailable = 3,
    IncompleteCoverage = 4,
    LandConflict = 5,
    Warning = 6
}
