using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DefiladeReconAssistant.Models;
using DefiladeReconAssistant.Services;
using DefiladeReconAssistant.Views;

namespace DefiladeReconAssistant.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly ConfigService _configService;
    private readonly InputService _inputService;
    private readonly ReconRunnerService _runnerService;
    private readonly GlobalHookService _hookService;
    private readonly OverlayWindow _overlayWindow;
    private readonly Dispatcher _dispatcher;

    private Window? _mainWindow;
    private AppConfig _config;
    private CancellationTokenSource? _executionCts;
    private AppMode _mode = AppMode.Ready;
    private string _statusText = "Готов";
    private bool _isCapturingSelectHotkey;
    private bool _isCapturingStopHotkey;
    private bool _suppressAutoSave;
    private bool _disposed;
    private bool _isStartingSelection;
    private bool _menuPreClickedForSelection;

    public MainViewModel()
    {
        _dispatcher = Application.Current.Dispatcher;
        _configService = new ConfigService();
        _inputService = new InputService();
        _runnerService = new ReconRunnerService(_inputService);
        _hookService = new GlobalHookService();
        _overlayWindow = new OverlayWindow();

        _suppressAutoSave = true;
        _config = _configService.Load();
        _suppressAutoSave = false;

        WireOverlayEvents();
        WireGlobalHook();

        CalibrateMenuCommand = new RelayCommand(StartMenuCalibration, () => !IsBusy);
        CalibrateRadiusCommand = new RelayCommand(StartRadiusCalibration, () => !IsBusy);
        SelectAreaCommand = new RelayCommand(() => _ = StartAreaSelectionAsync(preferCursorMonitor: false), () => !IsBusy);
        TestCycleCommand = new RelayCommand(StartTestCycle, () => !IsBusy);
        StopCommand = new RelayCommand(EmergencyStop, () => IsRunningOrTesting || Mode is AppMode.CalibratingMenu or AppMode.CalibratingRadius or AppMode.SelectingArea or AppMode.AwaitingConfirmation);
        CaptureSelectHotkeyCommand = new RelayCommand(BeginCaptureSelectHotkey, () => !IsBusy);
        CaptureStopHotkeyCommand = new RelayCommand(BeginCaptureStopHotkey, () => !IsBusy);
        ApplyPresetCommand = new RelayCommand(param => ApplyTimingPreset(param?.ToString()), _ => !IsBusy);
    }

    public void AttachMainWindow(Window window)
    {
        _mainWindow = window;
    }

    // Commands
    public RelayCommand CalibrateMenuCommand { get; }
    public RelayCommand CalibrateRadiusCommand { get; }
    public RelayCommand SelectAreaCommand { get; }
    public RelayCommand TestCycleCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand CaptureSelectHotkeyCommand { get; }
    public RelayCommand CaptureStopHotkeyCommand { get; }
    public RelayCommand ApplyPresetCommand { get; }

    public bool IsFastPreset =>
        HoldBeforeDeleteMs == 120 && ActionDelayMs == 30 && AfterDeleteDelayMs == 40 && KeyPressHoldMs == 20;

    public bool IsMediumPreset =>
        HoldBeforeDeleteMs == 250 && ActionDelayMs == 60 && AfterDeleteDelayMs == 80 && KeyPressHoldMs == 30;

    public bool IsSlowPreset =>
        HoldBeforeDeleteMs == 450 && ActionDelayMs == 100 && AfterDeleteDelayMs == 120 && KeyPressHoldMs == 45;

    public bool IsCustomPreset => !IsFastPreset && !IsMediumPreset && !IsSlowPreset;

    // Status properties
    public AppMode Mode
    {
        get => _mode;
        private set
        {
            if (SetField(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(IsRunningOrTesting));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsBusy => Mode is AppMode.Running or AppMode.Testing or AppMode.CalibratingMenu
        or AppMode.CalibratingRadius or AppMode.SelectingArea or AppMode.AwaitingConfirmation;

    public bool IsRunningOrTesting => Mode is AppMode.Running or AppMode.Testing;

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public string CalibrationSummaryText
    {
        get
        {
            if (!_config.IsMenuCalibrated)
                return "Требуется калибровка иконки базы";
            if (!_config.HasCalibratedRadius)
                return "Иконка задана • Радиус по умолчанию";
            return "Калибровка готова";
        }
    }

    public string CalibrationBadgeState
    {
        get
        {
            if (!_config.IsMenuCalibrated) return "Missing";
            if (!_config.HasCalibratedRadius) return "Partial";
            return "Ready";
        }
    }

    // Config properties
    public int MenuX
    {
        get => _config.MenuX;
        set
        {
            if (_config.MenuX != value)
            {
                _config.MenuX = value;
                OnPropertyChanged();
                NotifyCalibrationChanged();
                SaveConfig();
            }
        }
    }

    public int MenuY
    {
        get => _config.MenuY;
        set
        {
            if (_config.MenuY != value)
            {
                _config.MenuY = value;
                OnPropertyChanged();
                NotifyCalibrationChanged();
                SaveConfig();
            }
        }
    }

    public double BaseRx
    {
        get => _config.BaseRx;
        set
        {
            double clamped = Math.Clamp(Math.Round(value), 10, 2000);
            if (Math.Abs(_config.BaseRx - clamped) > 0.01)
            {
                _config.BaseRx = clamped;
                _config.HasCalibratedRadius = true;
                OnPropertyChanged();
                NotifyCalibrationChanged();
                SaveConfig();
            }
        }
    }

    public double BaseRy
    {
        get => _config.BaseRy;
        set
        {
            double clamped = Math.Clamp(Math.Round(value), 10, 2000);
            if (Math.Abs(_config.BaseRy - clamped) > 0.01)
            {
                _config.BaseRy = clamped;
                _config.HasCalibratedRadius = true;
                OnPropertyChanged();
                NotifyCalibrationChanged();
                SaveConfig();
            }
        }
    }

    public int HoldBeforeDeleteMs
    {
        get => _config.HoldBeforeDeleteMs;
        set
        {
            int clamped = Math.Clamp(value, 20, 5000);
            if (_config.HoldBeforeDeleteMs != clamped)
            {
                _config.HoldBeforeDeleteMs = clamped;
                OnPropertyChanged();
                NotifyPresetChanged();
                SaveConfig();
            }
        }
    }

    public int ActionDelayMs
    {
        get => _config.ActionDelayMs;
        set
        {
            int clamped = Math.Clamp(value, 5, 2000);
            if (_config.ActionDelayMs != clamped)
            {
                _config.ActionDelayMs = clamped;
                OnPropertyChanged();
                NotifyPresetChanged();
                SaveConfig();
            }
        }
    }

    public int AfterDeleteDelayMs
    {
        get => _config.AfterDeleteDelayMs;
        set
        {
            int clamped = Math.Clamp(value, 5, 2000);
            if (_config.AfterDeleteDelayMs != clamped)
            {
                _config.AfterDeleteDelayMs = clamped;
                OnPropertyChanged();
                NotifyPresetChanged();
                SaveConfig();
            }
        }
    }

    public int KeyPressHoldMs
    {
        get => _config.KeyPressHoldMs;
        set
        {
            int clamped = Math.Clamp(value, 5, 500);
            if (_config.KeyPressHoldMs != clamped)
            {
                _config.KeyPressHoldMs = clamped;
                OnPropertyChanged();
                NotifyPresetChanged();
                SaveConfig();
            }
        }
    }

    public double OverlapPercent
    {
        get => _config.OverlapPercent;
        set
        {
            double clamped = Math.Clamp(Math.Round(value, 1), -25, 45);
            if (Math.Abs(_config.OverlapPercent - clamped) > 0.01)
            {
                _config.OverlapPercent = clamped;
                OnPropertyChanged();
                SaveConfig();
            }
        }
    }

    public int WindowOpacityPercent
    {
        get => _config.WindowOpacityPercent;
        set
        {
            int clamped = Math.Clamp(value, 35, 100);
            if (_config.WindowOpacityPercent != clamped)
            {
                _config.WindowOpacityPercent = clamped;
                OnPropertyChanged();
                SaveConfig();
            }
        }
    }

    public DeleteKeyMode DeleteKeyMode
    {
        get => _config.DeleteKeyMode;
        set
        {
            if (_config.DeleteKeyMode != value)
            {
                _config.DeleteKeyMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsScanCodeMode));
                OnPropertyChanged(nameof(IsVirtualKeyMode));
                SaveConfig();
            }
        }
    }

    public bool IsScanCodeMode
    {
        get => DeleteKeyMode == DeleteKeyMode.ScanCode;
        set { if (value) DeleteKeyMode = DeleteKeyMode.ScanCode; }
    }

    public bool IsVirtualKeyMode
    {
        get => DeleteKeyMode == DeleteKeyMode.VirtualKey;
        set { if (value) DeleteKeyMode = DeleteKeyMode.VirtualKey; }
    }

    public TargetAreaShape TargetAreaShape
    {
        get => _config.TargetAreaShape;
        set
        {
            if (_config.TargetAreaShape != value)
            {
                _config.TargetAreaShape = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsPerspectiveCircle));
                OnPropertyChanged(nameof(IsScreenCircle));
                OnPropertyChanged(nameof(IsRectangle));
                OnPropertyChanged(nameof(IsFreeEllipse));
                SaveConfig();
            }
        }
    }

    public bool IsPerspectiveCircle
    {
        get => TargetAreaShape == TargetAreaShape.PerspectiveCircle;
        set { if (value) TargetAreaShape = TargetAreaShape.PerspectiveCircle; }
    }

    public bool IsScreenCircle
    {
        get => TargetAreaShape == TargetAreaShape.ScreenCircle;
        set { if (value) TargetAreaShape = TargetAreaShape.ScreenCircle; }
    }

    public bool IsRectangle
    {
        get => TargetAreaShape == TargetAreaShape.Rectangle;
        set { if (value) TargetAreaShape = TargetAreaShape.Rectangle; }
    }

    public bool IsFreeEllipse
    {
        get => TargetAreaShape == TargetAreaShape.FreeEllipse;
        set { if (value) TargetAreaShape = TargetAreaShape.FreeEllipse; }
    }

    public LaunchMode LaunchMode
    {
        get => _config.LaunchMode;
        set
        {
            if (_config.LaunchMode != value)
            {
                _config.LaunchMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsImmediateLaunch));
                OnPropertyChanged(nameof(IsEnterConfirmLaunch));
                SaveConfig();
            }
        }
    }

    public bool IsImmediateLaunch
    {
        get => LaunchMode == LaunchMode.ImmediateOnRelease;
        set { if (value) LaunchMode = LaunchMode.ImmediateOnRelease; }
    }

    public bool IsEnterConfirmLaunch
    {
        get => LaunchMode == LaunchMode.ConfirmWithEnter;
        set { if (value) LaunchMode = LaunchMode.ConfirmWithEnter; }
    }

    public bool ExcludeGameHud
    {
        get => _config.ExcludeGameHud;
        set
        {
            if (_config.ExcludeGameHud != value)
            {
                _config.ExcludeGameHud = value;
                OnPropertyChanged();
                SaveConfig();
            }
        }
    }

    public bool SmartPlacementCheck
    {
        get => _config.SmartPlacementCheck;
        set
        {
            if (_config.SmartPlacementCheck != value)
            {
                _config.SmartPlacementCheck = value;
                OnPropertyChanged();
                SaveConfig();
            }
        }
    }

    public string SelectHotkeyDisplay =>
        _isCapturingSelectHotkey ? "Нажмите клавишу..." : KeyNameHelper.FormatVk(_config.SelectHotkeyVk);

    public string StopHotkeyDisplay =>
        _isCapturingStopHotkey ? "Нажмите клавишу..." : KeyNameHelper.FormatVk(_config.StopHotkeyVk);

    public string ConfigPathDisplay => _configService.ConfigFilePath;

    private void WireOverlayEvents()
    {
        _overlayWindow.MenuCalibrated += pt =>
        {
            _config.MenuX = (int)Math.Round(pt.X);
            _config.MenuY = (int)Math.Round(pt.Y);
            OnPropertyChanged(nameof(MenuX));
            OnPropertyChanged(nameof(MenuY));
            NotifyCalibrationChanged();
            SaveConfig();
            Mode = AppMode.Ready;
            StatusText = $"Иконка откалибрована ({_config.MenuX}, {_config.MenuY})";
        };

        _overlayWindow.RadiusCalibrated += (rx, ry) =>
        {
            _config.BaseRx = Math.Clamp(Math.Round(rx), 10, 2000);
            _config.BaseRy = Math.Clamp(Math.Round(ry), 10, 2000);
            _config.HasCalibratedRadius = true;
            OnPropertyChanged(nameof(BaseRx));
            OnPropertyChanged(nameof(BaseRy));
            NotifyCalibrationChanged();
            SaveConfig();
            Mode = AppMode.Ready;
            StatusText = $"Радиус откалиброван ({_config.BaseRx:F0} × {_config.BaseRy:F0})";
        };

        _overlayWindow.AreaAwaitingConfirmation += plan =>
        {
            Mode = AppMode.AwaitingConfirmation;
            StatusText = $"Выделено: {plan.Points.Count} баз (Enter — старт)";
        };

        _overlayWindow.AreaReadyToStart += plan =>
        {
            _menuPreClickedForSelection = false;
            _ = ExecuteCoveragePlanAsync(plan);
        };

        _overlayWindow.Cancelled += () =>
        {
            Mode = AppMode.Ready;
            StatusText = "Отменено";
            _ = DeselectMenuInGameIfNeededAsync();
        };
    }

    private void WireGlobalHook()
    {
        _hookService.KeyPressed += vk =>
        {
            _dispatcher.BeginInvoke(() => HandleGlobalKeyPress(vk));
        };
        _hookService.Install();
    }

    private void HandleGlobalKeyPress(int vk)
    {
        if (_isCapturingSelectHotkey || _isCapturingStopHotkey)
        {
            HandleHotkeyCapture(vk);
            return;
        }

        if (vk == _config.StopHotkeyVk)
        {
            if (IsBusy)
            {
                EmergencyStop();
            }
            return;
        }

        if (vk == WinApi.VK_ESCAPE)
        {
            if (IsBusy)
            {
                EmergencyStop();
            }
            return;
        }

        if ((vk == WinApi.VK_RETURN || vk == WinApi.VK_SPACE) &&
            Mode == AppMode.AwaitingConfirmation &&
            _overlayWindow.CurrentPlan is { } pendingPlan)
        {
            _ = ExecuteCoveragePlanAsync(pendingPlan);
            return;
        }

        if (vk == _config.SelectHotkeyVk)
        {
            if (!IsBusy && !_isStartingSelection)
            {
                _ = StartAreaSelectionAsync(preferCursorMonitor: true);
            }
        }
    }

    private void HandleHotkeyCapture(int vk)
    {
        if (vk == WinApi.VK_ESCAPE)
        {
            _isCapturingSelectHotkey = false;
            _isCapturingStopHotkey = false;
            OnPropertyChanged(nameof(SelectHotkeyDisplay));
            OnPropertyChanged(nameof(StopHotkeyDisplay));
            return;
        }

        if (_isCapturingSelectHotkey)
        {
            _isCapturingSelectHotkey = false;
            if (vk == _config.StopHotkeyVk)
            {
                StatusText = "Клавиша уже назначена на Стоп";
            }
            else
            {
                _config.SelectHotkeyVk = vk;
                SaveConfig();
                StatusText = $"Хоткей выделения: {KeyNameHelper.FormatVk(vk)}";
            }
            OnPropertyChanged(nameof(SelectHotkeyDisplay));
        }
        else if (_isCapturingStopHotkey)
        {
            _isCapturingStopHotkey = false;
            if (vk == _config.SelectHotkeyVk)
            {
                StatusText = "Клавиша уже назначена на Выделение";
            }
            else
            {
                _config.StopHotkeyVk = vk;
                SaveConfig();
                StatusText = $"Хоткей остановки: {KeyNameHelper.FormatVk(vk)}";
            }
            OnPropertyChanged(nameof(StopHotkeyDisplay));
        }
    }

    private void BeginCaptureSelectHotkey()
    {
        _isCapturingStopHotkey = false;
        _isCapturingSelectHotkey = true;
        OnPropertyChanged(nameof(SelectHotkeyDisplay));
        OnPropertyChanged(nameof(StopHotkeyDisplay));
        StatusText = "Нажмите новую клавишу для выделения области (Esc — отмена)";
    }

    private void BeginCaptureStopHotkey()
    {
        _isCapturingSelectHotkey = false;
        _isCapturingStopHotkey = true;
        OnPropertyChanged(nameof(SelectHotkeyDisplay));
        OnPropertyChanged(nameof(StopHotkeyDisplay));
        StatusText = "Нажмите новую клавишу для экстренной остановки (Esc — отмена)";
    }

    private void StartMenuCalibration()
    {
        ScreenRect monitor = MonitorHelper.GetActiveGameMonitorBounds(_mainWindow, preferCursorMonitor: false);
        Mode = AppMode.CalibratingMenu;
        StatusText = "Калибровка иконки базы...";
        _overlayWindow.BeginMenuCalibration(monitor, _config.Clone());
    }

    private void StartRadiusCalibration()
    {
        ScreenRect monitor = _config.IsMenuCalibrated
            ? MonitorHelper.GetMonitorBoundsAtPoint(new ScreenPoint(_config.MenuX, _config.MenuY))
            : MonitorHelper.GetActiveGameMonitorBounds(_mainWindow, preferCursorMonitor: false);

        Mode = AppMode.CalibratingRadius;
        StatusText = "Калибровка радиуса базы...";
        _overlayWindow.BeginRadiusCalibration(monitor, _config.Clone());
    }

    private async Task StartAreaSelectionAsync(bool preferCursorMonitor)
    {
        if (IsBusy || _isStartingSelection) return;

        if (!_config.IsMenuCalibrated)
        {
            StatusText = "Сначала укажите иконку 'Передовая база'!";
            return;
        }

        _isStartingSelection = true;
        try
        {
            ScreenPoint origCursor = MonitorHelper.GetCursorPhysicalPosition();
            ScreenRect monitor = MonitorHelper.GetActiveGameMonitorBounds(_mainWindow, preferCursorMonitor);

            // Click "Передовая база" once so the game shows its build/zoom preview, then return cursor to map
            await _inputService.MoveAndLeftClickAsync(
                _config.MenuX,
                _config.MenuY,
                _config.KeyPressHoldMs,
                CancellationToken.None);

            await Task.Delay(25);
            _inputService.MoveMouseAbsolute(origCursor.X, origCursor.Y);
            await Task.Delay(20);

            _menuPreClickedForSelection = true;
            Mode = AppMode.SelectingArea;
            StatusText = "Выделение области...";
            _overlayWindow.BeginAreaSelection(monitor, _config.Clone());
        }
        finally
        {
            _isStartingSelection = false;
        }
    }

    private async Task DeselectMenuInGameIfNeededAsync()
    {
        if (!_menuPreClickedForSelection) return;
        _menuPreClickedForSelection = false;

        _overlayWindow.RestoreGameForegroundWindow();
        await Task.Delay(25);
        await _inputService.RightClickCurrentPositionAsync(_config.KeyPressHoldMs, CancellationToken.None);
    }

    private void ApplyTimingPreset(string? presetName)
    {
        _suppressAutoSave = true;
        switch (presetName)
        {
            case "Fast":
                HoldBeforeDeleteMs = 120;
                ActionDelayMs = 30;
                AfterDeleteDelayMs = 40;
                KeyPressHoldMs = 20;
                StatusText = "Пресет: Быстрый";
                break;
            case "Medium":
                HoldBeforeDeleteMs = 250;
                ActionDelayMs = 60;
                AfterDeleteDelayMs = 80;
                KeyPressHoldMs = 30;
                StatusText = "Пресет: Средний";
                break;
            case "Slow":
                HoldBeforeDeleteMs = 450;
                ActionDelayMs = 100;
                AfterDeleteDelayMs = 120;
                KeyPressHoldMs = 45;
                StatusText = "Пресет: Медленный";
                break;
        }
        _suppressAutoSave = false;
        NotifyPresetChanged();
        SaveConfig();
    }

    private void NotifyPresetChanged()
    {
        OnPropertyChanged(nameof(IsFastPreset));
        OnPropertyChanged(nameof(IsMediumPreset));
        OnPropertyChanged(nameof(IsSlowPreset));
        OnPropertyChanged(nameof(IsCustomPreset));
    }

    private async Task ExecuteCoveragePlanAsync(CoveragePlan plan)
    {
        _menuPreClickedForSelection = false;
        _executionCts?.Dispose();
        _executionCts = new CancellationTokenSource();
        var ct = _executionCts.Token;

        AppConfig snapshot = _config.Clone();
        Mode = AppMode.Running;
        StatusText = $"Работает: 1 из {plan.Points.Count}";
        _overlayWindow.SwitchToRunningMode(plan, snapshot);

        try
        {
            await _runnerService.RunPlanAsync(
                plan,
                snapshot,
                onPointStatusChanged: (_, _) =>
                {
                    _dispatcher.BeginInvoke(() => _overlayWindow.CanvasOverlay.InvalidateVisual());
                },
                onProgress: (current, total) =>
                {
                    _dispatcher.BeginInvoke(() =>
                    {
                        StatusText = $"Работает: {current} из {total}";
                        _overlayWindow.UpdateExecutionProgress(current, total);
                    });
                },
                ct);

            _overlayWindow.HideAndClear();
            Mode = AppMode.Ready;
            int completed = plan.Points.Count(p => p.Status == PlacementStatus.Completed);
            int skipped = plan.Points.Count(p => p.Status == PlacementStatus.Skipped);
            StatusText = skipped > 0
                ? $"Готов ({completed} баз, пропущено: {skipped})"
                : $"Готов (выполнено {completed} баз)";
        }
        catch (OperationCanceledException)
        {
            _runnerService.EmergencyRelease();
            _overlayWindow.HideAndClear();
            Mode = AppMode.Stopped;
            StatusText = "Остановлено";
        }
        catch (Exception ex)
        {
            _runnerService.EmergencyRelease();
            _overlayWindow.HideAndClear();
            Mode = AppMode.Stopped;
            StatusText = $"Ошибка: {ex.Message}";
        }
    }

    private async void StartTestCycle()
    {
        if (!_config.IsMenuCalibrated)
        {
            StatusText = "Сначала укажите иконку 'Передовая база'!";
            return;
        }

        _executionCts?.Dispose();
        _executionCts = new CancellationTokenSource();
        var ct = _executionCts.Token;

        AppConfig snapshot = _config.Clone();
        Mode = AppMode.Testing;

        try
        {
            await _runnerService.RunSingleTestCycleAsync(
                snapshot,
                onCountdownSecond: sec =>
                {
                    _dispatcher.BeginInvoke(() => StatusText = $"Тест через {sec} сек... Наведите курсор на карту");
                },
                onExecutingAtPoint: pt =>
                {
                    _dispatcher.BeginInvoke(() => StatusText = $"Тест: цикл в ({pt.X:F0}, {pt.Y:F0})");
                },
                ct);

            Mode = AppMode.Ready;
            StatusText = "Готов (тест 1 цикла завершен)";
        }
        catch (OperationCanceledException)
        {
            _runnerService.EmergencyRelease();
            Mode = AppMode.Stopped;
            StatusText = "Остановлено";
        }
        catch (Exception ex)
        {
            _runnerService.EmergencyRelease();
            Mode = AppMode.Stopped;
            StatusText = $"Ошибка теста: {ex.Message}";
        }
    }

    public void EmergencyStop()
    {
        bool wasSelecting = Mode is AppMode.SelectingArea or AppMode.AwaitingConfirmation;
        _executionCts?.Cancel();
        _runnerService.EmergencyRelease();
        _overlayWindow.HideAndClear();
        Mode = AppMode.Stopped;
        StatusText = "Остановлено";
        if (wasSelecting)
        {
            _ = DeselectMenuInGameIfNeededAsync();
        }
        else
        {
            _menuPreClickedForSelection = false;
        }
    }

    private void NotifyCalibrationChanged()
    {
        OnPropertyChanged(nameof(CalibrationSummaryText));
        OnPropertyChanged(nameof(CalibrationBadgeState));
    }

    private void SaveConfig()
    {
        if (_suppressAutoSave) return;
        _configService.Save(_config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _executionCts?.Cancel();
        _executionCts?.Dispose();
        _executionCts = null;
        _runnerService.EmergencyRelease();
        _hookService.Dispose();
        _overlayWindow.ForceClose();
    }
}
