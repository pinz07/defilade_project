namespace DefiladeReconAssistant.Models;

/// <summary>
/// Physical screen coordinates (pixels).
/// </summary>
public readonly record struct ScreenPoint(double X, double Y);

/// <summary>
/// Physical screen rectangle (pixels).
/// </summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    public bool Contains(double x, double y) =>
        x >= Left && x < Right && y >= Top && y < Bottom;
}

public enum PlacementStatus
{
    Pending,
    Active,
    Completed,
    Skipped,
    Cancelled
}

public sealed class PlacementPoint
{
    public int Index { get; init; }
    public double X { get; set; }
    public double Y { get; set; }
    public PlacementStatus Status { get; set; } = PlacementStatus.Pending;
}

public sealed class CoveragePlan
{
    public ScreenPoint TargetCenter { get; init; }
    public double TargetRx { get; init; }
    public double TargetRy { get; init; }
    public double BaseRx { get; init; }
    public double BaseRy { get; init; }
    public TargetAreaShape Shape { get; init; }
    public IReadOnlyList<PlacementPoint> Points { get; init; } = Array.Empty<PlacementPoint>();
    public double EstimatedDurationSeconds { get; init; }
}
