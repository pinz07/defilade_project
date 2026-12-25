using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DefiladeReconAssistant.Models;
using DefiladeReconAssistant.Services;

namespace DefiladeReconAssistant.Views;

public partial class OverlayWindow : Window
{
    private static readonly Brush InteractiveHitBrush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

    static OverlayWindow()
    {
        InteractiveHitBrush.Freeze();
    }

    private AppConfig _config = new();
    private ScreenRect _activeMonitorBounds;
    private ScreenMapSnapshot? _mapSnapshot;
    private ScreenPoint _dragCenterPhysical;
    private bool _isDragging;
    private IntPtr _previousForegroundHwnd;
    private bool _allowClose;

    public event Action<ScreenPoint>? MenuCalibrated;
    public event Action<double, double>? RadiusCalibrated;
    public event Action<CoveragePlan>? AreaReadyToStart;
    public event Action<CoveragePlan>? AreaAwaitingConfirmation;
    public event Action? Cancelled;

    public AppMode CurrentMode => CanvasOverlay.Mode;
    public CoveragePlan? CurrentPlan => CanvasOverlay.CurrentPlan;

    public OverlayWindow()
    {
        InitializeComponent();
        CanvasOverlay.OwnerOverlay = this;

        MouseLeftButtonDown += OnOverlayMouseLeftButtonDown;
        MouseMove += OnOverlayMouseMove;
        MouseLeftButtonUp += OnOverlayMouseLeftButtonUp;
        MouseRightButtonDown += OnOverlayMouseRightButtonDown;
        KeyDown += OnOverlayKeyDown;
        Closing += OnOverlayClosing;
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    private void OnOverlayClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        HideAndClear();
        Cancelled?.Invoke();
    }

    public void BeginMenuCalibration(ScreenRect monitorBounds, AppConfig config)
    {
        _config = config;
        ResetInteractionState();
        CanvasOverlay.Mode = AppMode.CalibratingMenu;
        CanvasOverlay.StopHotkeyName = KeyNameHelper.FormatVk(config.StopHotkeyVk);
        ShowOnMonitor(monitorBounds, interactive: true);
        Cursor = Cursors.Cross;
        CanvasOverlay.InvalidateVisual();
    }

    public void BeginRadiusCalibration(ScreenRect monitorBounds, AppConfig config)
    {
        _config = config;
        ResetInteractionState();
        CanvasOverlay.Mode = AppMode.CalibratingRadius;
        CanvasOverlay.StopHotkeyName = KeyNameHelper.FormatVk(config.StopHotkeyVk);
        ShowOnMonitor(monitorBounds, interactive: true);
        Cursor = Cursors.Cross;
        CanvasOverlay.InvalidateVisual();
    }

    public void BeginAreaSelection(ScreenRect monitorBounds, AppConfig config)
    {
        _config = config;
        ResetInteractionState();
        CanvasOverlay.Mode = AppMode.SelectingArea;
        CanvasOverlay.SelectedShape = config.TargetAreaShape;
        CanvasOverlay.CalibratedMenuPoint = config.IsMenuCalibrated
            ? new ScreenPoint(config.MenuX, config.MenuY)
            : null;
        CanvasOverlay.StopHotkeyName = KeyNameHelper.FormatVk(config.StopHotkeyVk);
        ShowOnMonitor(monitorBounds, interactive: true);
        Cursor = Cursors.Cross;
        CanvasOverlay.InvalidateVisual();
    }

    public void SwitchToRunningMode(CoveragePlan plan, AppConfig config)
    {
        _config = config;
        _isDragging = false;
        ReleaseMouseCapture();

        CanvasOverlay.Mode = AppMode.Running;
        CanvasOverlay.IsDraggingArea = false;
        CanvasOverlay.HasCursor = false;
        CanvasOverlay.CurrentPlan = plan;
        CanvasOverlay.RunCurrentIndex = 0;
        CanvasOverlay.RunTotalCount = plan.Points.Count;
        CanvasOverlay.StopHotkeyName = KeyNameHelper.FormatVk(config.StopHotkeyVk);

        Cursor = Cursors.Arrow;
        SetInteractiveState(interactive: false);
        RestoreGameForegroundWindow();
        CanvasOverlay.InvalidateVisual();
    }

    public void RestoreGameForegroundWindow()
    {
        if (_previousForegroundHwnd != IntPtr.Zero && WinApi.IsWindowVisible(_previousForegroundHwnd))
        {
            WinApi.SetForegroundWindow(_previousForegroundHwnd);
        }
    }

    public void UpdateExecutionProgress(int currentIndex, int totalCount)
    {
        CanvasOverlay.RunCurrentIndex = currentIndex;
        CanvasOverlay.RunTotalCount = totalCount;
        CanvasOverlay.InvalidateVisual();
    }

    public void HideAndClear()
    {
        _mapSnapshot = null;
        ResetInteractionState();
        CanvasOverlay.Mode = AppMode.Ready;
        SetInteractiveState(interactive: false);
        if (IsVisible)
        {
            Hide();
        }
    }

    private void ResetInteractionState()
    {
        _isDragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        CanvasOverlay.IsDraggingRadius = false;
        CanvasOverlay.IsDraggingArea = false;
        CanvasOverlay.CurrentPlan = null;
        CanvasOverlay.HasCursor = false;
        CanvasOverlay.RunCurrentIndex = 0;
        CanvasOverlay.RunTotalCount = 0;
    }

    private void ShowOnMonitor(ScreenRect monitorBounds, bool interactive)
    {
        _activeMonitorBounds = monitorBounds;

        if (interactive)
        {
            IntPtr fg = WinApi.GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                WinApi.GetWindowThreadProcessId(fg, out uint pid);
                if (pid != (uint)Environment.ProcessId)
                {
                    _previousForegroundHwnd = fg;
                }
            }
        }

        // Rough initial placement before Show() so WPF creates the window near target monitor
        if (!IsVisible)
        {
            Left = monitorBounds.Left;
            Top = monitorBounds.Top;
            Width = Math.Max(200, monitorBounds.Width);
            Height = Math.Max(200, monitorBounds.Height);
            Show();
        }

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetInteractiveState(interactive);

            uint flags = WinApi.SWP_SHOWWINDOW | (interactive ? 0 : WinApi.SWP_NOACTIVATE);
            WinApi.SetWindowPos(
                hwnd,
                WinApi.HWND_TOPMOST,
                monitorBounds.Left,
                monitorBounds.Top,
                monitorBounds.Width,
                monitorBounds.Height,
                flags);

            if (interactive)
            {
                Activate();
                Focus();
            }
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Render, () => CanvasOverlay.InvalidateVisual());
    }

    private void SetInteractiveState(bool interactive)
    {
        RootGrid.Background = interactive ? InteractiveHitBrush : Brushes.Transparent;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        nint exStyle = WinApi.GetWindowLongAuto(hwnd, WinApi.GWL_EXSTYLE);
        exStyle |= WinApi.WS_EX_LAYERED;

        if (interactive)
        {
            exStyle &= ~WinApi.WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle |= WinApi.WS_EX_TRANSPARENT;
        }

        WinApi.SetWindowLongAuto(hwnd, WinApi.GWL_EXSTYLE, exStyle);
    }

    private void OnOverlayMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ScreenPoint physPt = MonitorHelper.DipToPhysicalScreen(this, e.GetPosition(this));
        CanvasOverlay.CursorPhysical = physPt;
        CanvasOverlay.HasCursor = true;

        if (CanvasOverlay.Mode == AppMode.CalibratingMenu)
        {
            e.Handled = true;
            var result = new ScreenPoint(Math.Round(physPt.X), Math.Round(physPt.Y));
            HideAndClear();
            MenuCalibrated?.Invoke(result);
            return;
        }

        if (CanvasOverlay.Mode == AppMode.CalibratingRadius)
        {
            e.Handled = true;
            _dragCenterPhysical = physPt;
            _isDragging = true;
            CanvasOverlay.IsDraggingRadius = true;
            CanvasOverlay.RadiusCenterPhysical = physPt;
            CanvasOverlay.CalibRxPhysical = 12;
            CanvasOverlay.CalibRyPhysical = 12;
            CaptureMouse();
            CanvasOverlay.InvalidateVisual();
            return;
        }

        if (CanvasOverlay.Mode is AppMode.SelectingArea or AppMode.AwaitingConfirmation)
        {
            e.Handled = true;
            // Capture buildable green-zone snapshot right when user starts dragging (game overlay is already fully rendered)
            if (_mapSnapshot is null && _config.SmartPlacementCheck)
            {
                _mapSnapshot = ScreenMapSnapshot.CaptureMonitor(_activeMonitorBounds);
            }
            CanvasOverlay.Mode = AppMode.SelectingArea;
            _dragCenterPhysical = physPt;
            _isDragging = true;
            CanvasOverlay.IsDraggingArea = true;
            CaptureMouse();
            UpdateLiveCoveragePlan(physPt);
            CanvasOverlay.InvalidateVisual();
        }
    }

    private void OnOverlayMouseMove(object sender, MouseEventArgs e)
    {
        ScreenPoint physPt = MonitorHelper.DipToPhysicalScreen(this, e.GetPosition(this));
        CanvasOverlay.CursorPhysical = physPt;
        CanvasOverlay.HasCursor = true;

        if (_isDragging && CanvasOverlay.Mode == AppMode.CalibratingRadius)
        {
            double rx = Math.Max(10, Math.Abs(physPt.X - _dragCenterPhysical.X));
            double ry = Math.Max(10, Math.Abs(physPt.Y - _dragCenterPhysical.Y));
            CanvasOverlay.CalibRxPhysical = rx;
            CanvasOverlay.CalibRyPhysical = ry;
        }
        else if (_isDragging && CanvasOverlay.Mode == AppMode.SelectingArea)
        {
            UpdateLiveCoveragePlan(physPt);
        }

        CanvasOverlay.InvalidateVisual();
    }

    private void OnOverlayMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;

        _isDragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();

        ScreenPoint physPt = MonitorHelper.DipToPhysicalScreen(this, e.GetPosition(this));
        CanvasOverlay.CursorPhysical = physPt;

        if (CanvasOverlay.Mode == AppMode.CalibratingRadius)
        {
            e.Handled = true;
            double rx = Math.Round(Math.Abs(physPt.X - _dragCenterPhysical.X));
            double ry = Math.Round(Math.Abs(physPt.Y - _dragCenterPhysical.Y));
            CanvasOverlay.IsDraggingRadius = false;

            if (rx < 10 || ry < 10)
            {
                CanvasOverlay.InvalidateVisual();
                return;
            }

            HideAndClear();
            RadiusCalibrated?.Invoke(rx, ry);
            return;
        }

        if (CanvasOverlay.Mode == AppMode.SelectingArea)
        {
            e.Handled = true;
            CanvasOverlay.IsDraggingArea = false;

            double dx = physPt.X - _dragCenterPhysical.X;
            double dy = physPt.Y - _dragCenterPhysical.Y;
            if (Math.Sqrt(dx * dx + dy * dy) < 12)
            {
                // Accidental micro-click: reset selection without firing
                CanvasOverlay.CurrentPlan = null;
                CanvasOverlay.InvalidateVisual();
                return;
            }

            UpdateLiveCoveragePlan(physPt);
            var plan = CanvasOverlay.CurrentPlan;
            if (plan is null || plan.Points.Count == 0)
            {
                HideAndClear();
                Cancelled?.Invoke();
                return;
            }

            if (_config.LaunchMode == LaunchMode.ImmediateOnRelease)
            {
                AreaReadyToStart?.Invoke(plan);
            }
            else
            {
                CanvasOverlay.Mode = AppMode.AwaitingConfirmation;
                CanvasOverlay.InvalidateVisual();
                AreaAwaitingConfirmation?.Invoke(plan);
            }
        }
    }

    private void OnOverlayMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (CanvasOverlay.Mode is AppMode.CalibratingMenu or AppMode.CalibratingRadius
            or AppMode.SelectingArea or AppMode.AwaitingConfirmation)
        {
            e.Handled = true;
            HideAndClear();
            Cancelled?.Invoke();
        }
    }

    private void OnOverlayKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && CanvasOverlay.Mode is not AppMode.Ready)
        {
            e.Handled = true;
            HideAndClear();
            Cancelled?.Invoke();
        }
        else if ((e.Key == Key.Enter || e.Key == Key.Space) &&
                 CanvasOverlay.Mode == AppMode.AwaitingConfirmation &&
                 CanvasOverlay.CurrentPlan is { } plan)
        {
            e.Handled = true;
            AreaReadyToStart?.Invoke(plan);
        }
    }

    private void UpdateLiveCoveragePlan(ScreenPoint cursorPhysical)
    {
        double baseRx = Math.Max(10.0, _config.BaseRx);
        double baseRy = Math.Max(10.0, _config.BaseRy);

        double dx = cursorPhysical.X - _dragCenterPhysical.X;
        double dy = cursorPhysical.Y - _dragCenterPhysical.Y;

        ScreenPoint center = _dragCenterPhysical;
        double targetRx;
        double targetRy;

        switch (_config.TargetAreaShape)
        {
            case TargetAreaShape.Rectangle:
                center = new ScreenPoint(
                    (_dragCenterPhysical.X + cursorPhysical.X) * 0.5,
                    (_dragCenterPhysical.Y + cursorPhysical.Y) * 0.5);
                targetRx = Math.Max(12.0, Math.Abs(dx) * 0.5);
                targetRy = Math.Max(12.0, Math.Abs(dy) * 0.5);
                break;

            case TargetAreaShape.FreeEllipse:
                targetRx = Math.Max(12.0, Math.Abs(dx));
                targetRy = Math.Max(12.0, Math.Abs(dy));
                break;

            case TargetAreaShape.ScreenCircle:
                double rScreen = Math.Max(12.0, Math.Sqrt(dx * dx + dy * dy));
                targetRx = rScreen;
                targetRy = rScreen;
                break;

            default: // PerspectiveCircle
                double dyNorm = dy * (baseRx / baseRy);
                double rNorm = Math.Max(12.0, Math.Sqrt(dx * dx + dyNorm * dyNorm));
                targetRx = rNorm;
                targetRy = rNorm * (baseRy / baseRx);
                break;
        }

        CanvasOverlay.CurrentPlan = CoverageOptimizer.BuildPlan(
            center,
            targetRx,
            targetRy,
            _config,
            _activeMonitorBounds,
            _mapSnapshot);
    }
}
