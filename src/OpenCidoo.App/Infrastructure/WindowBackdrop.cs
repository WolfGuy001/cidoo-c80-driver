using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace OpenCidoo.App.Infrastructure;

/// <summary>Windows 11 DWM backdrop (Mica), dark title bar attribute and rounded corners.</summary>
public static class WindowBackdrop
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwcpRound = 2;
    private const int DwmsbtMainWindow = 2; // Mica

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    public static bool MicaApplied { get; private set; }

    public static void Apply(Window window, bool dark)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        int round = DwmwcpRound;
        DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));

        if (Environment.OSVersion.Version.Build >= 22621)
        {
            // Let the DWM system backdrop (Mica) show through the transparent WPF client area.
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
            int backdrop = DwmsbtMainWindow;
            MicaApplied = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int)) == 0;
        }

        SetDark(hwnd, dark);
    }

    public static void SetDark(Window window, bool dark)
    {
        SetDark(new WindowInteropHelper(window).Handle, dark);
    }

    public static void SetDark(IntPtr hwnd, bool dark)
    {
        if (hwnd == IntPtr.Zero)
            return;
        int value = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
    }
}
