using DefiladeReconAssistant.Models;

namespace DefiladeReconAssistant.Services;

public sealed class ReconRunnerService
{
    private static readonly (double Dx, double Dy)[] SpiralOffsets =
    [
        (0, -24),
        (24, 0),
        (0, 24),
        (-24, 0),
        (26, -26),
        (26, 26),
        (-26, 26),
        (-26, -26),
        (0, -56),
        (56, 0),
        (0, 56),
        (-56, 0)
    ];

    private readonly InputService _inputService;
    private readonly ScreenProbeService _screenProbe;

    public ReconRunnerService(InputService inputService, ScreenProbeService? screenProbe = null)
    {
        _inputService = inputService;
        _screenProbe = screenProbe ?? new ScreenProbeService();
    }

    /// <summary>
    /// Executes the full recon cycle across all planned points sequentially.
    /// </summary>
    public async Task RunPlanAsync(
        CoveragePlan plan,
        AppConfig config,
        Action<int, PlacementStatus> onPointStatusChanged,
        Action<int, int> onProgress,
        CancellationToken ct)
    {
        ScreenRect activeBounds = MonitorHelper.GetMonitorBoundsAtPoint(plan.TargetCenter);
        var (safeBounds, exclusions) = CoverageOptimizer.BuildPlacementConstraints(config, activeBounds);

        int total = plan.Points.Count;
        for (int i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();

            var pt = plan.Points[i];
            pt.Status = PlacementStatus.Active;
            onPointStatusChanged(i, PlacementStatus.Active);
            onProgress(i + 1, total);

            bool placed = await ExecuteSmartCycleAsync(pt, config, activeBounds, safeBounds, exclusions, () =>
            {
                onPointStatusChanged(i, PlacementStatus.Active);
            }, ct).ConfigureAwait(false);

            pt.Status = placed ? PlacementStatus.Completed : PlacementStatus.Skipped;
            onPointStatusChanged(i, pt.Status);
        }
    }

    /// <summary>
    /// Runs a single diagnostic cycle at the current cursor position after a 3-second countdown.
    /// </summary>
    public async Task RunSingleTestCycleAsync(
        AppConfig config,
        Action<int> onCountdownSecond,
        Action<ScreenPoint> onExecutingAtPoint,
        CancellationToken ct)
    {
        for (int sec = 3; sec >= 1; sec--)
        {
            ct.ThrowIfCancellationRequested();
            onCountdownSecond(sec);
            await Task.Delay(1000, ct).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        ScreenPoint cursor = MonitorHelper.GetCursorPhysicalPosition();
        onExecutingAtPoint(cursor);

        await ExecuteSingleCycleAsync(cursor.X, cursor.Y, config, ct).ConfigureAwait(false);
    }

    private async Task<bool> ExecuteSmartCycleAsync(
        PlacementPoint pt,
        AppConfig config,
        ScreenRect activeBounds,
        ScreenRect? safeBounds,
        List<ScreenRect> exclusions,
        Action onPointMoved,
        CancellationToken ct)
    {
        // 1. Move cursor to calibrated "Передовая база" icon in right menu -> LMB click
        await _inputService.MoveAndLeftClickAsync(config.MenuX, config.MenuY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);

        // 2. Wait ActionDelayMs
        await Task.Delay(config.ActionDelayMs, ct).ConfigureAwait(false);

        double placeX = pt.X;
        double placeY = pt.Y;

        if (config.SmartPlacementCheck)
        {
            _inputService.MoveMouseAbsolute(placeX, placeY);
            await Task.Delay(32, ct).ConfigureAwait(false);

            GhostProbeResult probe = _screenProbe.ProbePlacementGhost(placeX, placeY);
            if (probe == GhostProbeResult.Blocked)
            {
                bool foundValid = false;
                double? unknownFallbackX = null;
                double? unknownFallbackY = null;

                foreach (var (ox, oy) in SpiralOffsets)
                {
                    ct.ThrowIfCancellationRequested();
                    double candX = Math.Round(pt.X + ox);
                    double candY = Math.Round(pt.Y + oy);

                    if (safeBounds is { Width: > 0, Height: > 0 } sb && !sb.Contains(candX, candY))
                        continue;

                    bool inExclusion = false;
                    for (int e = 0; e < exclusions.Count; e++)
                    {
                        if (exclusions[e].Contains(candX, candY))
                        {
                            inExclusion = true;
                            break;
                        }
                    }
                    if (inExclusion) continue;

                    if (config.IsMenuCalibrated)
                    {
                        double mdx = candX - config.MenuX;
                        double mdy = candY - config.MenuY;
                        if (mdx * mdx + mdy * mdy < 36.0 * 36.0) continue;
                    }

                    _inputService.MoveMouseAbsolute(candX, candY);
                    await Task.Delay(28, ct).ConfigureAwait(false);

                    GhostProbeResult candProbe = _screenProbe.ProbePlacementGhost(candX, candY);
                    if (candProbe == GhostProbeResult.Valid)
                    {
                        placeX = candX;
                        placeY = candY;
                        pt.X = candX;
                        pt.Y = candY;
                        onPointMoved();
                        foundValid = true;
                        break;
                    }
                    else if (candProbe == GhostProbeResult.Unknown && unknownFallbackX is null)
                    {
                        unknownFallbackX = candX;
                        unknownFallbackY = candY;
                    }
                }

                if (!foundValid)
                {
                    if (unknownFallbackX is { } fbX && unknownFallbackY is { } fbY)
                    {
                        placeX = fbX;
                        placeY = fbY;
                        pt.X = fbX;
                        pt.Y = fbY;
                        onPointMoved();
                    }
                    else
                    {
                        // All spiral points explicitly blocked: cancel placement mode cleanly and mark red (Skipped)
                        await _inputService.RightClickCurrentPositionAsync(config.KeyPressHoldMs, ct)
                            .ConfigureAwait(false);
                        await Task.Delay(config.AfterDeleteDelayMs, ct).ConfigureAwait(false);
                        return false;
                    }
                }
            }
        }

        byte[]? beforeClickPatch = config.SmartPlacementCheck
            ? _screenProbe.CapturePatch(placeX, placeY)
            : null;

        // 3. Click target (X, Y) -> places base (on ground or inside garrisonable building)
        await _inputService.MoveAndLeftClickAsync(placeX, placeY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);

        // 4. Wait HoldBeforeDeleteMs (base illuminates map), verifying placement actually succeeded
        if (config.SmartPlacementCheck && beforeClickPatch is not null)
        {
            int verifyWait = Math.Min(config.HoldBeforeDeleteMs, 80);
            int remainingHold = Math.Max(0, config.HoldBeforeDeleteMs - verifyWait);
            if (verifyWait > 0)
            {
                await Task.Delay(verifyWait, ct).ConfigureAwait(false);
            }

            byte[]? afterClickPatch = _screenProbe.CapturePatch(placeX, placeY);
            if (afterClickPatch is not null && !ScreenProbeService.DidPlacementOccur(beforeClickPatch, afterClickPatch))
            {
                // Base failed to place (e.g. cliff edge): cancel placement mode cleanly and mark red (Skipped)
                await _inputService.RightClickCurrentPositionAsync(config.KeyPressHoldMs, ct)
                    .ConfigureAwait(false);
                await Task.Delay(config.AfterDeleteDelayMs, ct).ConfigureAwait(false);
                return false;
            }

            if (remainingHold > 0)
            {
                await Task.Delay(remainingHold, ct).ConfigureAwait(false);
            }
        }
        else
        {
            await Task.Delay(config.HoldBeforeDeleteMs, ct).ConfigureAwait(false);
        }

        // 5. Ensure cursor is at (placeX, placeY) -> LMB click (selects placed base)
        await _inputService.MoveAndLeftClickAsync(placeX, placeY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);

        // 6. Wait ActionDelayMs
        await Task.Delay(config.ActionDelayMs, ct).ConfigureAwait(false);

        // 7. Press Delete key (removes base)
        await _inputService.PressDeleteAsync(config.DeleteKeyMode, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);

        // 8. Wait AfterDeleteDelayMs before proceeding to next point
        await Task.Delay(config.AfterDeleteDelayMs, ct).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// Exact 8-step sequence for a single base placement and deletion (used for 1-cycle test).
    /// </summary>
    public async Task ExecuteSingleCycleAsync(
        double targetX,
        double targetY,
        AppConfig config,
        CancellationToken ct)
    {
        await _inputService.MoveAndLeftClickAsync(config.MenuX, config.MenuY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);
        await Task.Delay(config.ActionDelayMs, ct).ConfigureAwait(false);
        await _inputService.MoveAndLeftClickAsync(targetX, targetY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);
        await Task.Delay(config.HoldBeforeDeleteMs, ct).ConfigureAwait(false);
        await _inputService.MoveAndLeftClickAsync(targetX, targetY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);
        await Task.Delay(config.ActionDelayMs, ct).ConfigureAwait(false);
        await _inputService.PressDeleteAsync(config.DeleteKeyMode, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);
        await Task.Delay(config.AfterDeleteDelayMs, ct).ConfigureAwait(false);
    }

    public void EmergencyRelease()
    {
        _inputService.ReleaseAllInputs();
    }
}
