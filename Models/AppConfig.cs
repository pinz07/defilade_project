using System.Text.Json.Serialization;

namespace DefiladeReconAssistant.Models;

public enum DeleteKeyMode
{
    ScanCode = 0,
    VirtualKey = 1
}

public enum TargetAreaShape
{
    PerspectiveCircle = 0,
    ScreenCircle = 1,
    Rectangle = 2,
    FreeEllipse = 3
}

public enum LaunchMode
{
    ImmediateOnRelease = 0,
    ConfirmWithEnter = 1
}

public sealed class AppConfig
{
    public int MenuX { get; set; }
    public int MenuY { get; set; }
    public double BaseRx { get; set; } = 160;
    public double BaseRy { get; set; } = 110;

    public int HoldBeforeDeleteMs { get; set; } = 250;
    public int ActionDelayMs { get; set; } = 60;
    public int AfterDeleteDelayMs { get; set; } = 80;
    public int KeyPressHoldMs { get; set; } = 30;
    public double OverlapPercent { get; set; } = 10.0;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeleteKeyMode DeleteKeyMode { get; set; } = DeleteKeyMode.ScanCode;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TargetAreaShape TargetAreaShape { get; set; } = TargetAreaShape.PerspectiveCircle;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LaunchMode LaunchMode { get; set; } = LaunchMode.ImmediateOnRelease;

    /// <summary>
    /// Virtual-key code for area selection hotkey (default F7 = 0x76).
    /// </summary>
    public int SelectHotkeyVk { get; set; } = 0x76;

    /// <summary>
    /// Virtual-key code for emergency stop hotkey (default F8 = 0x77).
    /// </summary>
    public int StopHotkeyVk { get; set; } = 0x77;

    /// <summary>
    /// Avoid placing points over game HUD panels (minimap, unit card, top bars) and screen edges.
    /// </summary>
    public bool ExcludeGameHud { get; set; } = true;

    /// <summary>
    /// Detect blocked placement indicators (gray/yellow/red diamonds, river, unbuildable roads),
    /// search nearby spiral offsets, and mark failed points red without breaking the loop.
    /// </summary>
    public bool SmartPlacementCheck { get; set; } = true;

    /// <summary>
    /// Main window opacity in percent (35..100).
    /// </summary>
    public int WindowOpacityPercent { get; set; } = 85;

    public bool HasCalibratedRadius { get; set; }

    [JsonIgnore]
    public bool IsMenuCalibrated => MenuX != 0 || MenuY != 0;

    [JsonIgnore]
    public bool IsRadiusValid => BaseRx >= 10 && BaseRy >= 10;

    [JsonIgnore]
    public bool IsFullyCalibrated => IsMenuCalibrated && IsRadiusValid && HasCalibratedRadius;

    public AppConfig Clone() => new()
    {
        MenuX = MenuX,
        MenuY = MenuY,
        BaseRx = BaseRx,
        BaseRy = BaseRy,
        HasCalibratedRadius = HasCalibratedRadius,
        HoldBeforeDeleteMs = HoldBeforeDeleteMs,
        ActionDelayMs = ActionDelayMs,
        AfterDeleteDelayMs = AfterDeleteDelayMs,
        KeyPressHoldMs = KeyPressHoldMs,
        OverlapPercent = OverlapPercent,
        DeleteKeyMode = DeleteKeyMode,
        TargetAreaShape = TargetAreaShape,
        LaunchMode = LaunchMode,
        SelectHotkeyVk = SelectHotkeyVk,
        StopHotkeyVk = StopHotkeyVk,
        ExcludeGameHud = ExcludeGameHud,
        SmartPlacementCheck = SmartPlacementCheck,
        WindowOpacityPercent = WindowOpacityPercent
    };
}
