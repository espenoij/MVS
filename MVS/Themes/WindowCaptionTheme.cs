using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MVS
{
    internal static class WindowCaptionTheme
    {
        private const int CaptionColorAttribute = 35;
        private const int TextColorAttribute = 36;
        private const int DefaultColor = unchecked((int)0xFFFFFFFF);
        private static bool registered;

        internal static void Register()
        {
            if (registered)
                return;

            registered = true;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(WindowLoaded));
            SystemParameters.StaticPropertyChanged += SystemParametersChanged;
        }

        private static void WindowLoaded(object sender, RoutedEventArgs e)
        {
            if (ReferenceEquals(sender, e.OriginalSource) && sender is Window window)
                Apply(window);
        }

        private static void SystemParametersChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SystemParameters.HighContrast) || Application.Current == null)
                return;

            foreach (Window window in Application.Current.Windows)
                Apply(window);
        }

        internal static void Apply(Window window)
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                Apply(window, SystemParameters.HighContrast, SetColor);
        }

        internal static void Apply(Window window, bool highContrast, Action<IntPtr, int, int> setColor)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
                return;

            int captionColor = DefaultColor;
            int textColor = DefaultColor;
            if (!highContrast)
            {
                captionColor = ToColorRef((Color)window.FindResource("SesDarkBlueGreyColor"));
                textColor = ToColorRef((Color)window.FindResource("SesWhiteColor"));
            }

            setColor(handle, CaptionColorAttribute, captionColor);
            setColor(handle, TextColorAttribute, textColor);
        }

        private static int ToColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);

        private static void SetColor(IntPtr handle, int attribute, int color)
        {
            int result = DwmSetWindowAttribute(handle, attribute, ref color, sizeof(int));
            if (result < 0)
                Trace.TraceWarning("Could not set window caption attribute {0}: 0x{1:X8}", attribute, result);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
