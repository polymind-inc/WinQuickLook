using System;
using System.Runtime.InteropServices;

public static class PreviewTestWindow
{
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] public static extern int GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr wParam,
        IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    public static int HitTest(IntPtr preview, int x, int y)
    {
        // WinUI routes caption and client input through different child windows.
        var target = WindowFromPoint(new System.Drawing.Point(x, y));
        if (GetAncestor(target, 2) != preview) throw new Exception("Preview is obscured");
        var point = (y << 16) | (x & 0xffff);
        if (SendMessageTimeoutW(target, 0x84, 0, point, 2, 1000, out var hit) == 0)
            throw new Exception("WM_NCHITTEST failed");
        return (int)hit;
    }
}
