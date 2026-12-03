using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MVS;
using MVS.Views.Controls;
using MVSTests.TestInfrastructure;

namespace MVSTests.Helpers
{
    [TestClass]
    public class ReportMetadataWatermarkTextBoxTests
    {
        [TestMethod]
        public void ReportMetadataFields_UseNativeWatermarkTextBoxes()
        {
            StaTestHelper.Run(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var editor = new ReportMetadataEditor();
                var window = new Window
                {
                    Content = editor,
                    Width = 700,
                    Height = 800,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None
                };
                window.Show();
                try
                {
                    editor.UpdateLayout();
                    var fields = FindVisualChildren<WatermarkTextBox>(editor).ToArray();
                    Assert.AreEqual(32, fields.Length);
                    Assert.IsTrue(fields.All(field => !string.IsNullOrWhiteSpace(field.WatermarkContent)));

                    var objective = FindByBindingPath(fields, "TestObjective");
                    Assert.AreEqual("Mandatory", objective.WatermarkContent);
                    Assert.AreEqual(TextWrapping.Wrap, objective.TextWrapping);
                    Assert.IsTrue(objective.AcceptsReturn);
                    Assert.AreEqual(
                        UpdateSourceTrigger.PropertyChanged,
                        BindingOperations.GetBinding(objective, TextBox.TextProperty).UpdateSourceTrigger);

                    var additionalEquipment = FindByBindingPath(fields, "AdditionalEquipment");
                    Assert.AreEqual("Optional", additionalEquipment.WatermarkContent);
                    Assert.AreEqual(
                        UpdateSourceTrigger.LostFocus,
                        BindingOperations.GetBinding(additionalEquipment, TextBox.TextProperty).UpdateSourceTrigger);

                    objective.ApplyTemplate();
                    var watermark = objective.Template.FindName("PART_Watermark", objective) as TextBlock;
                    Assert.IsNotNull(watermark);
                    Assert.AreEqual(Visibility.Visible, watermark.Visibility);
                    objective.Text = "entered value";
                    Assert.AreEqual(Visibility.Collapsed, watermark.Visibility);
                    objective.Text = string.Empty;
                    Assert.AreEqual(Visibility.Visible, watermark.Visibility);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        [TestMethod]
        public void ReportFields_AlignWatermarksWithTextAndHideThemWhileEditing()
        {
            StaTestHelper.Run(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var editor = new ReportMetadataEditor();
                var window = new Window
                {
                    Content = editor,
                    Width = 700,
                    Height = 800,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None
                };
                window.Show();
                try
                {
                    editor.UpdateLayout();
                    var fields = FindVisualChildren<WatermarkTextBox>(editor).ToArray();
                    foreach (var path in new[] { "DutManufacturer", "AdditionalEquipment" })
                    {
                        var field = FindByBindingPath(fields, path);
                        field.Text = string.Empty;
                        field.ApplyTemplate();
                        editor.UpdateLayout();
                        var watermark = (TextBlock)field.Template.FindName("PART_Watermark", field);
                        Assert.AreEqual(Visibility.Visible, watermark.Visibility, path);
                        var watermarkPosition = watermark.TranslatePoint(new Point(), field);

                        field.Text = "Sample";
                        editor.UpdateLayout();
                        var textRect = field.GetRectFromCharacterIndex(0);
                        Assert.IsFalse(textRect.IsEmpty, path);
                        Assert.AreEqual(watermarkPosition.X, textRect.X, 1, path + " horizontal alignment");
                        Assert.AreEqual(watermarkPosition.Y, textRect.Y, 1, path + " vertical alignment");
                        Assert.AreEqual(Visibility.Collapsed, watermark.Visibility, path);

                        field.Text = string.Empty;
                        Assert.IsTrue(field.Focus(), path);
                        Assert.IsTrue(field.IsKeyboardFocused, path);
                        Assert.AreEqual(Visibility.Collapsed, watermark.Visibility, path);
                        Assert.IsTrue(FindByBindingPath(fields, "TestObjective").Focus());
                        Assert.AreEqual(Visibility.Visible, watermark.Visibility, path);
                    }
                }
                finally
                {
                    window.Close();
                }
            });
        }

        [TestMethod]
        public void ReportLabels_MarkExactlyTheFieldsRequiredForGeneration()
        {
            StaTestHelper.Run(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var editor = new ReportMetadataEditor();
                var window = new Window
                {
                    Content = editor,
                    Width = 700,
                    Height = 800,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None
                };
                window.Show();
                try
                {
                    editor.UpdateLayout();
                    var fields = FindVisualChildren<WatermarkTextBox>(editor).ToArray();
                    var empty = new MruReportMetadata();
                    var missingCount = empty.GetMissingRequiredFields().Count;
                    foreach (var field in fields)
                    {
                        var path = BindingOperations.GetBinding(field, TextBox.TextProperty).Path.Path;
                        var metadata = new MruReportMetadata();
                        typeof(MruReportMetadata).GetProperty(path).SetValue(metadata, "value");
                        var required = metadata.GetMissingRequiredFields().Count < missingCount;
                        var parent = (StackPanel)field.Parent;
                        var label = (TextBlock)parent.Children[parent.Children.IndexOf(field) - 1];
                        var labelText = new TextRange(label.ContentStart, label.ContentEnd).Text;
                        Assert.AreEqual(required, labelText.EndsWith(" *"), $"{path}: [{labelText}]");
                        Assert.AreEqual(TextWrapping.Wrap, label.TextWrapping, path);
                        if (required)
                        {
                            var marker = label.Inlines.OfType<Run>().Single(run => run.Text == "*");
                            Assert.AreEqual(editor.FindResource("SesErrorBrush"), marker.Foreground, path);
                            Assert.AreEqual(label.Foreground, label.Inlines.OfType<Run>().First().Foreground, path);
                        }
                    }

                    var sampleRate = FindVisualChildren<SampleRateInput>(editor).Single();
                    var sampleParent = (StackPanel)sampleRate.Parent;
                    var sampleLabel = (TextBlock)sampleParent.Children[sampleParent.Children.IndexOf(sampleRate) - 1];
                    Assert.AreEqual("Sample rate (Hz) *", new TextRange(sampleLabel.ContentStart, sampleLabel.ContentEnd).Text);
                    Assert.AreEqual(editor.FindResource("SesErrorBrush"), sampleLabel.Inlines.OfType<Run>().Single(run => run.Text == "*").Foreground);
                    var legend = FindVisualChildren<TextBlock>(editor).Single(label => new TextRange(label.ContentStart, label.ContentEnd).Text == "* Mandatory field");
                    Assert.AreEqual(editor.FindResource("SesErrorBrush"), legend.Inlines.OfType<Run>().Single(run => run.Text == "*").Foreground);

                    var manufacturer = FindByBindingPath(fields, "DutManufacturer");
                    var manufacturerParent = (StackPanel)manufacturer.Parent;
                    var manufacturerLabel = (TextBlock)manufacturerParent.Children[manufacturerParent.Children.IndexOf(manufacturer) - 1];
                    manufacturer.Text = string.Empty;
                    Assert.IsTrue(manufacturer.Focus());
                    Assert.AreEqual("Manufacturer *", new TextRange(manufacturerLabel.ContentStart, manufacturerLabel.ContentEnd).Text);
                    manufacturer.Text = "Example";
                    Assert.AreEqual("Manufacturer *", new TextRange(manufacturerLabel.ContentStart, manufacturerLabel.ContentEnd).Text);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        private static WatermarkTextBox FindByBindingPath(
            WatermarkTextBox[] fields,
            string path)
        {
            return fields.Single(field =>
                BindingOperations.GetBinding(field, TextBox.TextProperty)?.Path.Path == path);
        }

        private static System.Collections.Generic.IEnumerable<T> FindVisualChildren<T>(
            DependencyObject parent)
            where T : DependencyObject
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is T typedChild)
                    yield return typedChild;

                foreach (var descendant in FindVisualChildren<T>(child))
                    yield return descendant;
            }
        }
    }
}
