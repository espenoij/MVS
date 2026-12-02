using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MVS;
using MVSTests.TestInfrastructure;

namespace MVSTests.Helpers
{
    [TestClass]
    public class GridRowLayoutTests
    {
        [TestMethod]
        public void SensorSetupAndMessages_RowsAre48DipsAndTextIsCentered()
        {
            StaTestHelper.Run(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var setup = new SensorSetupPage();
                var setupGrid = (DataGrid)setup.FindName("gvProjects");
                setupGrid.ItemsSource = new[] { new { id = 1, type = "FileReader", source = "source", mruTypeString = "Reference", name = "Pitch" } };
                AssertRowLayout(setupGrid);

                var messages = new ErrorMessagesPage();
                var messagesGrid = (DataGrid)messages.FindName("lvErrorMessagesData");
                messagesGrid.ItemsSource = new[] { new { timestampString = "12:00", idString = "1", typeString = "Info", message = "Message" } };
                AssertRowLayout(messagesGrid);
            });
        }

        private static void AssertRowLayout(DataGrid grid)
        {
            ((Panel)grid.Parent).Children.Remove(grid);
            var window = new Window { Content = grid, Width = 1400, Height = 300, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            window.Show();
            try
            {
                grid.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
                Assert.IsNotNull(row);
                Assert.AreEqual(48d, row.ActualHeight, 0.1);
                foreach (var column in grid.Columns.OfType<DataGridTextColumn>())
                {
                    var text = (TextBlock)column.GetCellContent(row);
                    Assert.IsNotNull(text, $"{column.Header} cell should be realized.");
                    var top = text.TranslatePoint(new Point(), row).Y;
                    Assert.AreEqual(row.ActualHeight / 2, top + text.ActualHeight / 2, 1.5,
                        $"{column.Header} text should be centered in the row.");
                }
            }
            finally
            {
                window.Close();
            }
        }
    }
}
