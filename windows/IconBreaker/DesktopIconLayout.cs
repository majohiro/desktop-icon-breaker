using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace IconBreaker;

/// <summary>Reads Explorer's accessible desktop icon bounds without changing desktop state.</summary>
internal static class DesktopIconLayout
{
    public static IReadOnlyList<DesktopIconSlot> ReadSlots()
    {
        try
        {
            var listView = FindDesktopListView();
            if (listView == IntPtr.Zero) return [];
            var root = AutomationElement.FromHandle(listView);
            var items = root.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            var result = new List<DesktopIconSlot>(items.Count);
            foreach (AutomationElement item in items)
            {
                try
                {
                    var name = item.Current.Name;
                    var bounds = item.Current.BoundingRectangle;
                    if (string.IsNullOrWhiteSpace(name) || bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
                    result.Add(new DesktopIconSlot(name, bounds));
                }
                catch (ElementNotAvailableException) { }
            }
            return result;
        }
        catch (ElementNotAvailableException) { return []; }
        catch (InvalidOperationException) { return []; }
        catch (COMException) { return []; }
        catch (Exception) { return []; }
    }

    internal static IntPtr FindDesktopListView()
    {
        var progman = FindWindow("Progman", null);
        var view = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (view == IntPtr.Zero)
        {
            EnumWindows((top, _) =>
            {
                var candidate = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (candidate == IntPtr.Zero) return true;
                view = candidate;
                return false;
            }, IntPtr.Zero);
        }
        return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", "FolderView");
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
}

internal sealed record DesktopIconSlot(string Name, Rect Bounds);
