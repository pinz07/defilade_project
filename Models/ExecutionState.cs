namespace DefiladeReconAssistant.Models;

public enum AppMode
{
    Ready,
    CalibratingMenu,
    CalibratingRadius,
    SelectingArea,
    AwaitingConfirmation,
    Running,
    Testing,
    Stopped
}

public sealed record ExecutionProgress(
    AppMode Mode,
    int CurrentIndex,
    int TotalCount,
    string Message);
