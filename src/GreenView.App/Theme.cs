using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace GreenView;

internal static class Theme
{
    private static readonly SolidColorBrush Bg = new(Color.FromRgb(0x12, 0x12, 0x12));
    private static readonly SolidColorBrush Fg = new(Color.FromRgb(0xE6, 0xE6, 0xE6));

    public static void ApplyDarkTitle(Window window)
    {
        window.Background = Bg;
        window.Foreground = Fg;
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var useDark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int));
            DwmSetWindowAttribute(hwnd, 19, ref useDark, sizeof(int));
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
