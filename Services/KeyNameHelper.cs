using System.Windows.Input;

namespace DefiladeReconAssistant.Services;

public static class KeyNameHelper
{
    public static string FormatVk(int virtualKey)
    {
        if (virtualKey <= 0) return "—";

        Key key = KeyInterop.KeyFromVirtualKey(virtualKey);
        return key switch
        {
            Key.None => $"VK 0x{virtualKey:X2}",
            Key.Return => "Enter",
            Key.Capital => "CapsLock",
            Key.Prior => "PageUp",
            Key.Next => "PageDown",
            Key.Oem3 => "~",
            _ => key.ToString()
        };
    }
}
