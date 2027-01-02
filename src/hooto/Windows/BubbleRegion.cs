using System.Runtime.InteropServices;

namespace Hooto.Windows;

internal sealed class BubbleRegion(WindowId id) : IDisposable
{
    private readonly nint window = id.Handle;
    private const string PropertyName = "Hooto.BubbleRegion.Hidden";
    private const nint MarkerValue = 1;

    internal static void RestoreIfMarked(WindowId id)
    {
        if (GetProp(id.Handle, PropertyName) == MarkerValue)
            new BubbleRegion(id).SetHidden(false);
    }

    // Clip only the pixels and hit target. WS_VISIBLE remains the input driver's signal.
    internal void SetHidden(bool hidden)
    {
        if (!IsOwner()) return;
        bool marked = GetProp(window, PropertyName) == MarkerValue;
        if (!hidden && !marked) return;
        nint region = CreateRectRgn(0, 0, 0, 0);
        if (region == 0) return;
        try
        {
            int type = GetWindowRgn(window, region);
            if (!IsOwner()) return;
            if (!hidden)
            {
                // Leave a replacement region supplied by the input method alone.
                if (type != 1 || SetWindowRgn(window, 0, true) != 0)
                    RemoveProp(window, PropertyName);
                return;
            }
            if (type != 0) return;
            if (!marked && !SetProp(window, PropertyName, MarkerValue)) return;
            if (SetWindowRgn(window, region, true) != 0)
                region = 0; // Ownership transferred to Windows.
            else
                RemoveProp(window, PropertyName);
        }
        finally
        {
            if (region != 0) DeleteObject(region);
        }
    }

    public void Dispose() => SetHidden(false);

    private bool IsOwner() => WindowSurvey.Exists(id);

    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(nint hwnd, nint region);
    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetProp(nint hwnd, string name, nint value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetProp(nint hwnd, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint RemoveProp(nint hwnd, string name);
}
