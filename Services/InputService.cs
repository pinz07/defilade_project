using System.Runtime.InteropServices;
using DefiladeReconAssistant.Models;

namespace DefiladeReconAssistant.Services;

public sealed class InputService
{
    private const int MoveStabilizeDelayMs = 18;
    private static readonly int InputSize = Marshal.SizeOf<WinApi.INPUT>();

    public static int NativeInputStructSize => InputSize;

    public void MoveMouseAbsolute(double physicalX, double physicalY)
    {
        int vLeft = WinApi.GetSystemMetrics(WinApi.SM_XVIRTUALSCREEN);
        int vTop = WinApi.GetSystemMetrics(WinApi.SM_YVIRTUALSCREEN);
        int vWidth = Math.Max(1, WinApi.GetSystemMetrics(WinApi.SM_CXVIRTUALSCREEN));
        int vHeight = Math.Max(1, WinApi.GetSystemMetrics(WinApi.SM_CYVIRTUALSCREEN));

        // Center of the target physical pixel mapped onto [0..65535] virtual desktop space
        int normX = Math.Clamp((int)Math.Round((physicalX - vLeft + 0.5) * 65535.0 / vWidth), 0, 65535);
        int normY = Math.Clamp((int)Math.Round((physicalY - vTop + 0.5) * 65535.0 / vHeight), 0, 65535);

        var input = new WinApi.INPUT
        {
            type = WinApi.INPUT_MOUSE,
            U = new WinApi.InputUnion
            {
                mi = new WinApi.MOUSEINPUT
                {
                    dx = normX,
                    dy = normY,
                    dwFlags = WinApi.MOUSEEVENTF_MOVE | WinApi.MOUSEEVENTF_ABSOLUTE | WinApi.MOUSEEVENTF_VIRTUALDESK
                }
            }
        };

        SendInputs(input);
    }

    public async Task MoveAndLeftClickAsync(
        double physicalX,
        double physicalY,
        int keyPressHoldMs,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        MoveMouseAbsolute(physicalX, physicalY);

        await Task.Delay(MoveStabilizeDelayMs, ct).ConfigureAwait(false);

        SendMouseButton(left: true, down: true);
        try
        {
            await Task.Delay(Math.Max(5, keyPressHoldMs), ct).ConfigureAwait(false);
        }
        finally
        {
            SendMouseButton(left: true, down: false);
        }
    }

    public async Task RightClickCurrentPositionAsync(int keyPressHoldMs, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        SendMouseButton(left: false, down: true);
        try
        {
            await Task.Delay(Math.Max(5, keyPressHoldMs), ct).ConfigureAwait(false);
        }
        finally
        {
            SendMouseButton(left: false, down: false);
        }
    }

    public async Task PressDeleteAsync(
        DeleteKeyMode mode,
        int keyPressHoldMs,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        SendDeleteKey(mode, down: true);
        try
        {
            await Task.Delay(Math.Max(5, keyPressHoldMs), ct).ConfigureAwait(false);
        }
        finally
        {
            SendDeleteKey(mode, down: false);
        }
    }

    /// <summary>
    /// Releases any mouse button or Delete key that might have been held when an emergency stop fires.
    /// </summary>
    public void ReleaseAllInputs()
    {
        var inputs = new[]
        {
            new WinApi.INPUT
            {
                type = WinApi.INPUT_MOUSE,
                U = new WinApi.InputUnion
                {
                    mi = new WinApi.MOUSEINPUT { dwFlags = WinApi.MOUSEEVENTF_LEFTUP }
                }
            },
            new WinApi.INPUT
            {
                type = WinApi.INPUT_MOUSE,
                U = new WinApi.InputUnion
                {
                    mi = new WinApi.MOUSEINPUT { dwFlags = WinApi.MOUSEEVENTF_RIGHTUP }
                }
            },
            new WinApi.INPUT
            {
                type = WinApi.INPUT_KEYBOARD,
                U = new WinApi.InputUnion
                {
                    ki = new WinApi.KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = WinApi.SCANCODE_DELETE,
                        dwFlags = WinApi.KEYEVENTF_KEYUP | WinApi.KEYEVENTF_SCANCODE | WinApi.KEYEVENTF_EXTENDEDKEY
                    }
                }
            },
            new WinApi.INPUT
            {
                type = WinApi.INPUT_KEYBOARD,
                U = new WinApi.InputUnion
                {
                    ki = new WinApi.KEYBDINPUT
                    {
                        wVk = WinApi.VK_DELETE,
                        wScan = 0,
                        dwFlags = WinApi.KEYEVENTF_KEYUP | WinApi.KEYEVENTF_EXTENDEDKEY
                    }
                }
            }
        };

        WinApi.SendInput((uint)inputs.Length, inputs, InputSize);
    }

    private static void SendMouseButton(bool left, bool down)
    {
        uint flag = left
            ? (down ? WinApi.MOUSEEVENTF_LEFTDOWN : WinApi.MOUSEEVENTF_LEFTUP)
            : (down ? WinApi.MOUSEEVENTF_RIGHTDOWN : WinApi.MOUSEEVENTF_RIGHTUP);

        var input = new WinApi.INPUT
        {
            type = WinApi.INPUT_MOUSE,
            U = new WinApi.InputUnion
            {
                mi = new WinApi.MOUSEINPUT
                {
                    dwFlags = flag
                }
            }
        };
        SendInputs(input);
    }

    private static void SendDeleteKey(DeleteKeyMode mode, bool down)
    {
        WinApi.KEYBDINPUT ki = mode == DeleteKeyMode.ScanCode
            ? new WinApi.KEYBDINPUT
            {
                wVk = 0,
                wScan = WinApi.SCANCODE_DELETE,
                dwFlags = (down ? 0 : WinApi.KEYEVENTF_KEYUP)
                          | WinApi.KEYEVENTF_SCANCODE
                          | WinApi.KEYEVENTF_EXTENDEDKEY
            }
            : new WinApi.KEYBDINPUT
            {
                wVk = WinApi.VK_DELETE,
                wScan = 0,
                dwFlags = (down ? 0 : WinApi.KEYEVENTF_KEYUP)
                          | WinApi.KEYEVENTF_EXTENDEDKEY
            };

        var input = new WinApi.INPUT
        {
            type = WinApi.INPUT_KEYBOARD,
            U = new WinApi.InputUnion { ki = ki }
        };
        SendInputs(input);
    }

    private static void SendInputs(params WinApi.INPUT[] inputs)
    {
        WinApi.SendInput((uint)inputs.Length, inputs, InputSize);
    }
}
