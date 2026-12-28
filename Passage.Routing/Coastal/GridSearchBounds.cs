namespace Passage.Routing.Coastal;

// Grid coordinates are offsets from the start. The weighted heuristic trades optimality
// for reach on fine harbour and coarse ocean grids. Every edge still needs a water check.
internal readonly record struct GridSearchBounds(double West, double East, double South, double North, double HeuristicWeight)
{
    internal static GridSearchBounds Create(double targetX, double targetY, double spacingDegrees,
        double separationKilometers, bool weighted, double? marginKilometers)
    {
        var margin = marginKilometers ?? (weighted ? Math.Clamp(separationKilometers, 120, 180) :
            Math.Clamp(separationKilometers * 0.5, 10, 100));
        var cells = margin / (spacingDegrees * 111);
        return new(Math.Min(0, targetX) - cells, Math.Max(0, targetX) + cells,
            Math.Min(0, targetY) - cells, Math.Max(0, targetY) + cells,
            spacingDegrees <= 0.0001 || spacingDegrees >= 0.5 ? 1.5 : 1);
    }

    internal bool Contains((int X, int Y) node) =>
        node.X >= West && node.X <= East && node.Y >= South && node.Y <= North;
}
