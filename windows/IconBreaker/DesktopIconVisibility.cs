using System.Runtime.InteropServices;

namespace IconBreaker;

/// <summary>Temporarily hides Explorer's icon view while the matching game sprites are in play.</summary>
internal static class DesktopIconVisibility
{
    private static IntPtr _hiddenView;

    public static void Hide()
    {
        var view = DesktopIconLayout.FindDesktopListView();
        if (view == IntPtr.Zero || !IsWindowVisible(view)) return;
        if (ShowWindow(view, SwHide)) _hiddenView = view;
    }

    public static void Restore()
    {
        // Always restore, even if the cached handle is stale or a previous restore already ran:
        // showing an already visible list view is a no-op, while missing it leaves the user
        // with an icon-less desktop after an unexpected exit path.
        var view = _hiddenView != IntPtr.Zero && IsWindow(_hiddenView) ? _hiddenView : DesktopIconLayout.FindDesktopListView();
        if (view != IntPtr.Zero) ShowWindow(view, SwShowNoActivate);
        _hiddenView = IntPtr.Zero;
    }

    private const int SwHide = 0;
    private const int SwShowNoActivate = 8;
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr hwnd, int command);
}
