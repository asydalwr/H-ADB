using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace H_ADB.Controls;

/// <summary>
/// Native Win32 child HWND container inside WPF for zero-drop scrcpy window embedding and reparenting.
/// </summary>
public sealed class MirrorHwndHost : HwndHost
{
    private const int WS_CHILD = 0x40000000;
    private const int WS_VISIBLE = 0x10000000;
    private const int WS_CLIPCHILDREN = 0x02000000;

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle,
        string lpszClassName,
        string lpszWindowName,
        int style,
        int x, int y, int width, int height,
        IntPtr hwndParent,
        IntPtr hMenu,
        IntPtr hInst,
        IntPtr pvParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    private IntPtr _hwnd = IntPtr.Zero;
    public new IntPtr Handle => _hwnd;

    public event Action<int, int>? HostResized;

    public (int Width, int Height) GetPhysicalSize()
    {
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        int w = Math.Max(100, (int)Math.Round(ActualWidth * scaleX));
        int h = Math.Max(100, (int)Math.Round(ActualHeight * scaleY));
        return (w, h);
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = CreateWindowEx(
            0,
            "Static",
            string.Empty,
            WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
            0, 0,
            Math.Max(100, (int)ActualWidth),
            Math.Max(100, (int)ActualHeight),
            hwndParent.Handle,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);

        return new HandleRef(this, _hwnd);
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        var (w, h) = GetPhysicalSize();
        HostResized?.Invoke(w, h);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }
}
