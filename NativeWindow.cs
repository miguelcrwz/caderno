using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Caderno;

/// <summary>What only Windows itself can do: dark frame, see-through window, global shortcut, bringing the open copy forward.</summary>
static class NativeWindow
{
    public const int HotkeyMessage = 0x0312;

    const int DarkMode = 20, CornerPreference = 33, BorderColor = 34, RoundCorners = 2;
    const int Border = 0x00242222; // #222224; COLORREF is 0x00BBGGRR
    const int ExStyle = -20;
    const long Layered = 0x00080000;
    const uint UseAlpha = 0x2;
    const uint ModAlt = 0x1, ModControl = 0x2, NoRepeat = 0x4000, KeyN = 0x4E;
    const int Restore = 9;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int mode = 1, corner = RoundCorners, border = Border;
        DwmSetWindowAttribute(handle, DarkMode, ref mode, sizeof(int));
        DwmSetWindowAttribute(handle, CornerPreference, ref corner, sizeof(int)); // Windows 11; ignored on 10
        DwmSetWindowAttribute(handle, BorderColor, ref border, sizeof(int));
    }

    const int StyleChanging = 0x007C;

    /// <summary>
    /// WPF clears the layered bit on every style change of a window it didn't create transparent.
    /// Call from the window's hook while it should be see-through: it puts the bit back and stops WPF from clearing it.
    /// </summary>
    public static bool KeepLayered(int message, IntPtr wParam, IntPtr lParam)
    {
        if (message != StyleChanging || wParam.ToInt64() != ExStyle) return false;
        const int newStyleOffset = 4; // STYLESTRUCT { DWORD styleOld; DWORD styleNew; }
        Marshal.WriteInt32(lParam, newStyleOffset, Marshal.ReadInt32(lParam, newStyleOffset) | (int)Layered);
        return true;
    }

    /// <summary>1 = solid. Below 1 the window becomes a layered window and Windows blends it with what is behind.</summary>
    public static void SetAlpha(IntPtr window, double opacity)
    {
        if (window == IntPtr.Zero) return;
        long style = GetWindowLongPtr(window, ExStyle).ToInt64();
        if (opacity >= 1)
        {
            if ((style & Layered) != 0) SetWindowLongPtr(window, ExStyle, new IntPtr(style & ~Layered));
            return;
        }
        if ((style & Layered) == 0) SetWindowLongPtr(window, ExStyle, new IntPtr(style | Layered));
        SetLayeredWindowAttributes(window, 0, (byte)Math.Round(opacity * 255), UseAlpha);
    }

    /// <summary>Ctrl+Alt+N anywhere in Windows. False when another program already owns that shortcut.</summary>
    public static bool RegisterSummonKey(IntPtr window, int id) => RegisterHotKey(window, id, ModControl | ModAlt | NoRepeat, KeyN);

    public static void UnregisterSummonKey(IntPtr window, int id) => UnregisterHotKey(window, id);

    /// <summary>Shows the Caderno window that is already open (restoring it if minimized).</summary>
    public static void BringOtherInstanceToFront()
    {
        var current = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(current.ProcessName))
        {
            if (other.Id == current.Id || other.MainWindowHandle == IntPtr.Zero) continue;
            if (IsIconic(other.MainWindowHandle)) ShowWindow(other.MainWindowHandle, Restore);
            SetForegroundWindow(other.MainWindowHandle);
            return;
        }
    }
}
