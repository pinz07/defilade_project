using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DefiladeReconAssistant.Services;

public sealed class GlobalHookService : IDisposable
{
    private IntPtr _hookId = IntPtr.Zero;
    private WinApi.LowLevelKeyboardProc? _hookProc;
    private readonly HashSet<int> _pressedKeys = new();
    private bool _disposed;

    public event Action<int>? KeyPressed;

    /// <summary>
    /// When true, key presses are still reported via KeyPressed (for hotkey capture),
    /// and never swallowed.
    /// </summary>
    public bool IsInstalled => _hookId != IntPtr.Zero;

    public void Install()
    {
        if (_hookId != IntPtr.Zero) return;

        _hookProc = HookCallback;
        using Process curProcess = Process.GetCurrentProcess();
        using ProcessModule? curModule = curProcess.MainModule;
        IntPtr hMod = WinApi.GetModuleHandle(curModule?.ModuleName);

        _hookId = WinApi.SetWindowsHookEx(WinApi.WH_KEYBOARD_LL, _hookProc, hMod, 0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var hookStruct = Marshal.PtrToStructure<WinApi.KBDLLHOOKSTRUCT>(lParam);
            int vk = (int)hookStruct.vkCode;

            if (msg == WinApi.WM_KEYDOWN || msg == WinApi.WM_SYSKEYDOWN)
            {
                if (_pressedKeys.Add(vk))
                {
                    KeyPressed?.Invoke(vk);
                }
            }
            else if (msg == WinApi.WM_KEYUP || msg == WinApi.WM_SYSKEYUP)
            {
                _pressedKeys.Remove(vk);
            }
        }

        return WinApi.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Uninstall()
    {
        if (_hookId != IntPtr.Zero)
        {
            WinApi.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
        _pressedKeys.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Uninstall();
        _hookProc = null;
        GC.SuppressFinalize(this);
    }

    ~GlobalHookService()
    {
        Uninstall();
    }
}
