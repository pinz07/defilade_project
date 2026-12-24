using DefiladeReconAssistant.Models;

namespace DefiladeReconAssistant.Services;

public sealed class ReconRunnerService
{
    private readonly InputService _inputService;

    public ReconRunnerService(InputService inputService)
    {
        _inputService = inputService;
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
        int total = plan.Points.Count;
        for (int i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();

            var pt = plan.Points[i];
            pt.Status = PlacementStatus.Active;
            onPointStatusChanged(i, PlacementStatus.Active);
            onProgress(i + 1, total);

            await ExecuteSingleCycleAsync(pt.X, pt.Y, config, ct).ConfigureAwait(false);

            pt.Status = PlacementStatus.Completed;
            onPointStatusChanged(i, PlacementStatus.Completed);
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

    /// <summary>
    /// Exact 8-step sequence for a single base placement and deletion.
    /// </summary>
    public async Task ExecuteSingleCycleAsync(
        double targetX,
        double targetY,
        AppConfig config,
        CancellationToken ct)
    {
        // 1. Move cursor to calibrated "Передовая база" icon in right menu -> LMB click
        await _inputService.MoveAndLeftClickAsync(config.MenuX, config.MenuY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);

        // 2. Wait ActionDelayMs
        await Task.Delay(config.ActionDelayMs, ct).ConfigureAwait(false);

        // 3. Move cursor to target (X, Y) in fog of war -> LMB click (places base)
        await _inputService.MoveAndLeftClickAsync(targetX, targetY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);

        // 4. Wait HoldBeforeDeleteMs (base illuminates map)
        await Task.Delay(config.HoldBeforeDeleteMs, ct).ConfigureAwait(false);

        // 5. Ensure cursor is at (X, Y) -> LMB click (selects placed base)
        await _inputService.MoveAndLeftClickAsync(targetX, targetY, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);

        // 6. Wait ActionDelayMs
        await Task.Delay(config.ActionDelayMs, ct).ConfigureAwait(false);

        // 7. Press Delete key (removes base)
        await _inputService.PressDeleteAsync(config.DeleteKeyMode, config.KeyPressHoldMs, ct)
            .ConfigureAwait(false);

        // 8. Wait AfterDeleteDelayMs before proceeding to next point
        await Task.Delay(config.AfterDeleteDelayMs, ct).ConfigureAwait(false);
    }

    public void EmergencyRelease()
    {
        _inputService.ReleaseAllInputs();
    }
}
