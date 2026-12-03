using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MVSTests.TestInfrastructure;

namespace MVSTests.Helpers
{
    [TestClass]
    public class WindowCaptionThemeTests
    {
        [TestMethod]
        public void CaptionColors_MatchProjectHeaderAndRespectHighContrast()
        {
            StaTestHelper.Run(() =>
            {
                MVS.WindowCaptionTheme.Register();
                var resources = new ResourceDictionary
                {
                    Source = new Uri("/MVS;component/Themes/SesBrand.xaml", UriKind.Relative)
                };
                var window = new Window { ShowInTaskbar = false, Content = new System.Windows.Controls.Button() };
                window.Resources.MergedDictionaries.Add(resources);
                var colors = new Dictionary<int, int>();
                Action<IntPtr, int, int> recordColor = (handle, attribute, color) => colors.Add(attribute, color);
                MVS.WindowCaptionTheme.Apply(window, false, recordColor);
                Assert.AreEqual(0, colors.Count);
                try
                {
                    window.Show();
                    IntPtr handle = new WindowInteropHelper(window).Handle;
                    MVS.WindowCaptionTheme.Apply(window, false, (actualHandle, attribute, color) =>
                    {
                        Assert.AreEqual(handle, actualHandle);
                        recordColor(actualHandle, attribute, color);
                        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                            Assert.AreEqual(0, DwmSetWindowAttribute(actualHandle, attribute, ref color, sizeof(int)));
                    });
                    Assert.AreEqual(2, colors.Count);
                    Assert.AreEqual(ToColorRef((Color)resources["SesDarkBlueGreyColor"]), colors[35]);
                    Assert.AreEqual(ToColorRef((Color)resources["SesWhiteColor"]), colors[36]);
                    Assert.AreEqual(WindowStyle.SingleBorderWindow, window.WindowStyle);

                    colors.Clear();
                    MVS.WindowCaptionTheme.Apply(window, true, recordColor);
                    Assert.AreEqual(2, colors.Count);
                    Assert.AreEqual(-1, colors[35]);
                    Assert.AreEqual(-1, colors[36]);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        private static int ToColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
