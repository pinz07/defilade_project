using DefiladeReconAssistant.Models;

namespace DefiladeReconAssistant.Services;

public static class CoverageOptimizer
{
    private readonly record struct NormPoint(double X, double Y);

    private sealed class CandidateNode
    {
        public double X { get; init; }
        public double Y { get; init; }
        public double DistSqFromCenter { get; init; }
        public bool InsideTarget { get; init; }
        public int[] CoveredControlPoints { get; init; } = Array.Empty<int>();
        public bool Alive { get; set; } = true;
    }

    public static CoveragePlan BuildPlan(
        ScreenPoint targetCenter,
        double targetRx,
        double targetRy,
        AppConfig config,
        ScreenRect? activeBounds = null,
        ScreenMapSnapshot? mapSnapshot = null)
    {
        double baseRx = Math.Max(10.0, config.BaseRx);
        double baseRy = Math.Max(10.0, config.BaseRy);
        double yToNorm = baseRx / baseRy;
        double yToScreen = baseRy / baseRx;

        double r = baseRx;
        double overlap = Math.Clamp(config.OverlapPercent, -25.0, 45.0);
        double rEff = Math.Max(4.0, r * (1.0 - overlap / 100.0));
        double rCheck = Math.Max(3.0, rEff - 2.0);
        double rCheckSq = rCheck * rCheck;

        double targetRxNorm = Math.Max(1.0, targetRx);
        double targetRyNorm = Math.Max(1.0, targetRy * yToNorm);
        TargetAreaShape shape = config.TargetAreaShape;

        var (safeBounds, exclusionRects) = BuildPlacementConstraints(config, activeBounds);

        bool IsAllowedNormPoint(double nx, double ny)
        {
            double sx = Math.Round(targetCenter.X + nx);
            double sy = Math.Round(targetCenter.Y + ny * yToScreen);
            return IsAllowedScreenPoint(sx, sy, config, safeBounds, exclusionRects);
        }

        bool IsCandidateScreenValid(double sx, double sy)
        {
            if (!IsAllowedScreenPoint(sx, sy, config, safeBounds, exclusionRects))
                return false;

            if (mapSnapshot is not null && config.SmartPlacementCheck && !mapSnapshot.IsBuildable(sx, sy))
                return false;

            return true;
        }

        bool TryResolveCandidateNorm(double nx, double ny, out double resolvedNx, out double resolvedNy)
        {
            double sx = Math.Round(targetCenter.X + nx);
            double sy = Math.Round(targetCenter.Y + ny * yToScreen);
            if (IsCandidateScreenValid(sx, sy))
            {
                resolvedNx = nx;
                resolvedNy = ny;
                return true;
            }

            if (mapSnapshot is not null && config.SmartPlacementCheck)
            {
                ReadOnlySpan<(double Dx, double Dy)> offsets =
                [
                    (0, -24), (24, 0), (0, 24), (-24, 0),
                    (28, -28), (28, 28), (-28, 28), (-28, -28),
                    (0, -40), (40, 0), (0, 40), (-40, 0),
                    (0, -56), (56, 0), (0, 56), (-56, 0)
                ];

                for (int i = 0; i < offsets.Length; i++)
                {
                    double cx = sx + offsets[i].Dx;
                    double cy = sy + offsets[i].Dy;
                    if (IsCandidateScreenValid(cx, cy))
                    {
                        resolvedNx = cx - targetCenter.X;
                        resolvedNy = (cy - targetCenter.Y) * yToNorm;
                        return true;
                    }
                }
            }

            resolvedNx = 0;
            resolvedNy = 0;
            return false;
        }

        bool isSingleBaseCover = shape == TargetAreaShape.Rectangle
            ? Math.Sqrt(targetRxNorm * targetRxNorm + targetRyNorm * targetRyNorm) <= rEff
            : Math.Max(targetRxNorm, targetRyNorm) <= rEff;

        List<NormPoint> bestNormCenters;
        if (isSingleBaseCover && TryResolveCandidateNorm(0.0, 0.0, out double singleX, out double singleY))
        {
            bestNormCenters = [new NormPoint(singleX, singleY)];
        }
        else
        {
            var controlPoints = GenerateControlPoints(targetRxNorm, targetRyNorm, shape, rEff, IsAllowedNormPoint);
            bestNormCenters = controlPoints.Count == 0
                ? []
                : FindOptimalHexCovering(controlPoints, targetRxNorm, targetRyNorm, shape, rEff, rCheckSq, TryResolveCandidateNorm);
        }

        var rawScreenPoints = new List<ScreenPoint>(bestNormCenters.Count);
        foreach (var nc in bestNormCenters)
        {
            double sx = Math.Round(targetCenter.X + nc.X);
            double sy = Math.Round(targetCenter.Y + nc.Y * yToScreen);
            if (!IsAllowedScreenPoint(sx, sy, config, safeBounds, exclusionRects))
                continue;

            rawScreenPoints.Add(new ScreenPoint(sx, sy));
        }

        ScreenPoint anchor = config.IsMenuCalibrated
            ? new ScreenPoint(config.MenuX, config.MenuY)
            : targetCenter;

        var ordered = OrderNearestNeighbor(rawScreenPoints, anchor);
        OptimizeRouteTwoOpt(ordered, anchor);

        var placementPoints = new List<PlacementPoint>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            placementPoints.Add(new PlacementPoint
            {
                Index = i + 1,
                X = ordered[i].X,
                Y = ordered[i].Y,
                Status = PlacementStatus.Pending
            });
        }

        double estimatedSeconds = EstimateDurationSeconds(placementPoints.Count, config);

        return new CoveragePlan
        {
            TargetCenter = targetCenter,
            TargetRx = targetRx,
            TargetRy = targetRy,
            BaseRx = baseRx,
            BaseRy = baseRy,
            Shape = shape,
            Points = placementPoints,
            EstimatedDurationSeconds = estimatedSeconds
        };
    }

    public static bool IsInsideTarget(double nx, double ny, double rx, double ry, TargetAreaShape shape)
    {
        if (shape == TargetAreaShape.Rectangle)
        {
            return Math.Abs(nx) <= rx + 1e-6 && Math.Abs(ny) <= ry + 1e-6;
        }

        double ex = nx / rx;
        double ey = ny / ry;
        return ex * ex + ey * ey <= 1.0001;
    }

    public static (ScreenRect? SafeBounds, List<ScreenRect> ExclusionRects) BuildPlacementConstraints(
        AppConfig config,
        ScreenRect? activeBounds)
    {
        var exclusions = new List<ScreenRect>();
        double s = activeBounds is { Height: > 0 } b ? b.Height / 1080.0 : 1.0;

        ScreenRect? safeBounds = null;
        if (activeBounds is { Width: > 0, Height: > 0 } bounds)
        {
            int edgeMargin = config.ExcludeGameHud ? (int)Math.Round(20 * s) : 0;
            safeBounds = new ScreenRect(
                bounds.Left + edgeMargin,
                bounds.Top + edgeMargin,
                bounds.Right - edgeMargin,
                bounds.Bottom - edgeMargin);
        }

        if (config.IsMenuCalibrated)
        {
            int rightEdge = activeBounds is { Width: > 0 } ab
                ? ab.Right
                : config.MenuX + (int)Math.Round(400 * s);

            exclusions.Add(new ScreenRect(
                (int)Math.Floor(config.MenuX - 80 * s),
                (int)Math.Floor(config.MenuY - 120 * s),
                rightEdge,
                (int)Math.Ceiling(config.MenuY + 255 * s)));
        }

        if (config.ExcludeGameHud && activeBounds is { Width: > 0, Height: > 0 } hudBounds)
        {
            // Top-right minimap and resource counters
            exclusions.Add(new ScreenRect(
                hudBounds.Right - (int)Math.Ceiling(315 * s),
                hudBounds.Top,
                hudBounds.Right,
                hudBounds.Top + (int)Math.Ceiling(345 * s)));

            // Bottom-left selected unit card
            exclusions.Add(new ScreenRect(
                hudBounds.Left,
                hudBounds.Bottom - (int)Math.Ceiling(260 * s),
                hudBounds.Left + (int)Math.Ceiling(390 * s),
                hudBounds.Bottom));

            // Top-left menu and unit group icons
            exclusions.Add(new ScreenRect(
                hudBounds.Left,
                hudBounds.Top,
                hudBounds.Left + (int)Math.Ceiling(370 * s),
                hudBounds.Top + (int)Math.Ceiling(145 * s)));

            // Top-center reinforcement / timer bar
            int midX = hudBounds.Left + hudBounds.Width / 2;
            exclusions.Add(new ScreenRect(
                midX - (int)Math.Ceiling(230 * s),
                hudBounds.Top,
                midX + (int)Math.Ceiling(230 * s),
                hudBounds.Top + (int)Math.Ceiling(95 * s)));
        }

        return (safeBounds, exclusions);
    }

    public static bool IsAllowedPlacementScreenPoint(
        double sx,
        double sy,
        AppConfig config,
        ScreenRect? activeBounds)
    {
        var (safeBounds, exclusions) = BuildPlacementConstraints(config, activeBounds);
        return IsAllowedScreenPoint(sx, sy, config, safeBounds, exclusions);
    }

    private static bool IsAllowedScreenPoint(
        double sx,
        double sy,
        AppConfig config,
        ScreenRect? safeBounds,
        List<ScreenRect> exclusionRects)
    {
        if (safeBounds is { Width: > 0, Height: > 0 } bounds && !bounds.Contains(sx, sy))
        {
            return false;
        }

        for (int i = 0; i < exclusionRects.Count; i++)
        {
            if (exclusionRects[i].Contains(sx, sy))
                return false;
        }

        if (config.IsMenuCalibrated)
        {
            double mdx = sx - config.MenuX;
            double mdy = sy - config.MenuY;
            if (mdx * mdx + mdy * mdy < 36.0 * 36.0)
                return false;
        }

        return true;
    }

    public static double EstimateDurationSeconds(int count, AppConfig config)
    {
        if (count <= 0) return 0.0;
        double clickMs = 18.0 + config.KeyPressHoldMs;
        double perBaseMs =
            clickMs +
            config.ActionDelayMs +
            clickMs +
            config.HoldBeforeDeleteMs +
            clickMs +
            config.ActionDelayMs +
            config.KeyPressHoldMs +
            config.AfterDeleteDelayMs;
        return count * perBaseMs / 1000.0;
    }

    private static List<NormPoint> GenerateControlPoints(
        double rx,
        double ry,
        TargetAreaShape shape,
        double rEff,
        Func<double, double, bool> isAllowedNormPoint)
    {
        double maxExtent = Math.Max(rx, ry);
        double step = Math.Max(2.0, Math.Max(rEff / 6.0, maxExtent / 26.0));

        var points = new List<NormPoint>();

        for (double y = -ry; y <= ry + 1e-6; y += step)
        {
            for (double x = -rx; x <= rx + 1e-6; x += step)
            {
                if (IsInsideTarget(x, y, rx, ry, shape) && isAllowedNormPoint(x, y))
                {
                    points.Add(new NormPoint(x, y));
                }
            }
        }

        if (shape == TargetAreaShape.Rectangle)
        {
            double edgeStep = Math.Max(4.0, step * 0.5);
            for (double x = -rx; x <= rx + 1e-6; x += edgeStep)
            {
                double cx = Math.Min(x, rx);
                if (isAllowedNormPoint(cx, -ry)) points.Add(new NormPoint(cx, -ry));
                if (isAllowedNormPoint(cx, ry)) points.Add(new NormPoint(cx, ry));
            }
            for (double y = -ry; y <= ry + 1e-6; y += edgeStep)
            {
                double cy = Math.Min(y, ry);
                if (isAllowedNormPoint(-rx, cy)) points.Add(new NormPoint(-rx, cy));
                if (isAllowedNormPoint(rx, cy)) points.Add(new NormPoint(rx, cy));
            }
        }
        else
        {
            int perimeterSamples = Math.Clamp((int)Math.Ceiling(2.0 * Math.PI * maxExtent / Math.Max(4.0, step * 0.5)), 96, 240);
            for (int i = 0; i < perimeterSamples; i++)
            {
                double angle = 2.0 * Math.PI * i / perimeterSamples;
                double px = rx * Math.Cos(angle);
                double py = ry * Math.Sin(angle);
                if (isAllowedNormPoint(px, py))
                {
                    points.Add(new NormPoint(px, py));
                }
            }
        }

        if (isAllowedNormPoint(0.0, 0.0))
        {
            points.Add(new NormPoint(0.0, 0.0));
        }

        return points;
    }

    private delegate bool CandidateResolver(double nx, double ny, out double resolvedNx, out double resolvedNy);

    private static List<NormPoint> FindOptimalHexCovering(
        List<NormPoint> controlPoints,
        double targetRxNorm,
        double targetRyNorm,
        TargetAreaShape shape,
        double rEff,
        double rCheckSq,
        CandidateResolver resolveCandidate)
    {
        int bestCovered = -1;
        int bestCount = int.MaxValue;
        int bestOutsideCenters = int.MaxValue;
        double bestAvgMargin = double.NegativeInfinity;
        double bestSumDist = double.PositiveInfinity;
        List<NormPoint>? bestResult = null;

        const int gridDivisions = 7;
        int m = controlPoints.Count;
        var coverageCount = new int[m];

        // Test both horizontal (pointy-top) and vertical (flat-top) hex lattice orientations
        for (int orientation = 0; orientation < 2; orientation++)
        {
            bool horizontal = orientation == 0;
            double dx = horizontal ? Math.Sqrt(3.0) * rEff : 1.5 * rEff;
            double dy = horizontal ? 1.5 * rEff : Math.Sqrt(3.0) * rEff;

            for (int iy = 0; iy < gridDivisions; iy++)
            {
                double offsetY = iy * dy / gridDivisions;
                int rowMin = (int)Math.Floor((-targetRyNorm - rEff - offsetY - dy) / dy) - 1;
                int rowMax = (int)Math.Ceiling((targetRyNorm + rEff - offsetY + dy) / dy) + 1;

                for (int ix = 0; ix < gridDivisions; ix++)
                {
                    double offsetX = ix * dx / gridDivisions;
                    int colMin = (int)Math.Floor((-targetRxNorm - rEff - offsetX - dx) / dx) - 1;
                    int colMax = (int)Math.Ceiling((targetRxNorm + rEff - offsetX + dx) / dx) + 1;

                    Array.Clear(coverageCount, 0, m);
                    var candidates = new List<CandidateNode>();
                    var coveredScratch = new List<int>(64);

                    for (int row = rowMin; row <= rowMax; row++)
                    {
                        double rowShiftX = horizontal && (row & 1) != 0 ? dx * 0.5 : 0.0;
                        double baseCy = offsetY + row * dy;
                        if (Math.Abs(baseCy) > targetRyNorm + rEff + dy) continue;

                        for (int col = colMin; col <= colMax; col++)
                        {
                            double colShiftY = !horizontal && (col & 1) != 0 ? dy * 0.5 : 0.0;
                            double cx = offsetX + col * dx + rowShiftX;
                            double cy = baseCy + colShiftY;

                            if (Math.Abs(cx) > targetRxNorm + rEff || Math.Abs(cy) > targetRyNorm + rEff)
                                continue;

                            if (!resolveCandidate(cx, cy, out double rx, out double ry)) continue;

                            coveredScratch.Clear();
                            for (int p = 0; p < m; p++)
                            {
                                double ddx = controlPoints[p].X - rx;
                                double ddy = controlPoints[p].Y - ry;
                                if (ddx * ddx + ddy * ddy <= rCheckSq)
                                {
                                    coveredScratch.Add(p);
                                }
                            }

                            if (coveredScratch.Count == 0) continue;

                            foreach (int pIdx in coveredScratch)
                            {
                                coverageCount[pIdx]++;
                            }

                            candidates.Add(new CandidateNode
                            {
                                X = rx,
                                Y = ry,
                                DistSqFromCenter = rx * rx + ry * ry,
                                InsideTarget = IsInsideTarget(rx, ry, targetRxNorm, targetRyNorm, shape),
                                CoveredControlPoints = coveredScratch.ToArray(),
                                Alive = true
                            });
                        }
                    }

                    if (candidates.Count == 0) continue;

                    // Prune outer/outside/redundant nodes first while keeping all covered control points
                    candidates.Sort((a, b) =>
                    {
                        int insideCmp = a.InsideTarget.CompareTo(b.InsideTarget); // false (outside) pruned first
                        if (insideCmp != 0) return insideCmp;
                        int distCmp = b.DistSqFromCenter.CompareTo(a.DistSqFromCenter);
                        return distCmp != 0 ? distCmp : a.CoveredControlPoints.Length.CompareTo(b.CoveredControlPoints.Length);
                    });

                    bool prunedAny;
                    do
                    {
                        prunedAny = false;
                        for (int i = 0; i < candidates.Count; i++)
                        {
                            var node = candidates[i];
                            if (!node.Alive) continue;

                            bool canRemove = true;
                            int[] covered = node.CoveredControlPoints;
                            for (int j = 0; j < covered.Length; j++)
                            {
                                if (coverageCount[covered[j]] < 2)
                                {
                                    canRemove = false;
                                    break;
                                }
                            }

                            if (canRemove)
                            {
                                node.Alive = false;
                                for (int j = 0; j < covered.Length; j++)
                                {
                                    coverageCount[covered[j]]--;
                                }
                                prunedAny = true;
                            }
                        }
                    } while (prunedAny);

                    int totalCovered = 0;
                    for (int p = 0; p < m; p++)
                    {
                        if (coverageCount[p] > 0) totalCovered++;
                    }

                    int aliveCount = 0;
                    int outsideCount = 0;
                    double sumDist = 0;
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (!candidates[i].Alive) continue;
                        aliveCount++;
                        if (!candidates[i].InsideTarget) outsideCount++;
                        sumDist += Math.Sqrt(candidates[i].DistSqFromCenter);
                    }

                    if (aliveCount == 0) continue;

                    bool strictlyBetter = totalCovered > bestCovered
                        || (totalCovered == bestCovered && aliveCount < bestCount)
                        || (totalCovered == bestCovered && aliveCount == bestCount && outsideCount < bestOutsideCenters);

                    if (strictlyBetter)
                    {
                        bestCovered = totalCovered;
                        bestCount = aliveCount;
                        bestOutsideCenters = outsideCount;
                        bestSumDist = sumDist;
                        bestAvgMargin = ComputeAverageCoverageMargin(candidates, controlPoints, rEff);
                        bestResult = ExtractAliveCenters(candidates, aliveCount);
                    }
                    else if (totalCovered == bestCovered && aliveCount == bestCount && outsideCount == bestOutsideCenters)
                    {
                        double avgMargin = ComputeAverageCoverageMargin(candidates, controlPoints, rEff);
                        if (avgMargin > bestAvgMargin + 1e-4 ||
                            (Math.Abs(avgMargin - bestAvgMargin) <= 1e-4 && sumDist < bestSumDist))
                        {
                            bestAvgMargin = avgMargin;
                            bestSumDist = sumDist;
                            bestResult = ExtractAliveCenters(candidates, aliveCount);
                        }
                    }
                }
            }
        }

        return bestResult ?? [];
    }

    private static double ComputeAverageCoverageMargin(
        List<CandidateNode> candidates,
        List<NormPoint> controlPoints,
        double rEff)
    {
        double totalMargin = 0;
        int m = controlPoints.Count;
        for (int p = 0; p < m; p++)
        {
            double px = controlPoints[p].X;
            double py = controlPoints[p].Y;
            double minDistSq = double.PositiveInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                if (!candidates[i].Alive) continue;
                double ddx = px - candidates[i].X;
                double ddy = py - candidates[i].Y;
                double dSq = ddx * ddx + ddy * ddy;
                if (dSq < minDistSq) minDistSq = dSq;
            }

            if (!double.IsInfinity(minDistSq))
            {
                totalMargin += rEff - Math.Sqrt(minDistSq);
            }
        }
        return totalMargin / Math.Max(1, m);
    }

    private static List<NormPoint> ExtractAliveCenters(List<CandidateNode> candidates, int count)
    {
        var list = new List<NormPoint>(count);
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].Alive)
            {
                list.Add(new NormPoint(candidates[i].X, candidates[i].Y));
            }
        }
        return list;
    }

    private static List<ScreenPoint> OrderNearestNeighbor(List<ScreenPoint> points, ScreenPoint startAnchor)
    {
        if (points.Count <= 1) return new List<ScreenPoint>(points);

        var remaining = new bool[points.Count];
        Array.Fill(remaining, true);
        var ordered = new List<ScreenPoint>(points.Count);

        ScreenPoint current = startAnchor;
        for (int step = 0; step < points.Count; step++)
        {
            int bestIdx = -1;
            double bestDistSq = double.PositiveInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                if (!remaining[i]) continue;
                double dx = points[i].X - current.X;
                double dy = points[i].Y - current.Y;
                double dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0) break;
            remaining[bestIdx] = false;
            current = points[bestIdx];
            ordered.Add(current);
        }

        return ordered;
    }

    /// <summary>
    /// Eliminates crossing route segments and long jump-backs via open-path 2-Opt while preserving point 1 near anchor.
    /// </summary>
    private static void OptimizeRouteTwoOpt(List<ScreenPoint> points, ScreenPoint anchor)
    {
        int n = points.Count;
        if (n < 3) return;

        static double Dist(ScreenPoint a, ScreenPoint b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        bool improved = true;
        int guard = 0;
        while (improved && guard++ < 50)
        {
            improved = false;
            for (int i = 0; i < n - 1; i++)
            {
                ScreenPoint prev = i == 0 ? anchor : points[i - 1];
                for (int j = i + 1; j < n; j++)
                {
                    double before = Dist(prev, points[i]);
                    double after = Dist(prev, points[j]);

                    if (j + 1 < n)
                    {
                        before += Dist(points[j], points[j + 1]);
                        after += Dist(points[i], points[j + 1]);
                    }

                    if (after + 1e-3 < before)
                    {
                        points.Reverse(i, j - i + 1);
                        improved = true;
                    }
                }
            }
        }
    }
}
