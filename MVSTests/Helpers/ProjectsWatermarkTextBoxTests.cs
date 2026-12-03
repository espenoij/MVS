using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MVS;
using MVS.Views.Controls;
using MVSTests.TestInfrastructure;

namespace MVSTests.Helpers
{
    [TestClass]
    public class ProjectsWatermarkTextBoxTests
    {
        [TestMethod]
        public void ProjectWizardFields_UseNativeWatermarkTextBoxes()
        {
            StaTestHelper.Run(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var control = new Projects();
                var projectNameField = control.FindName("tbDataSetName") as TextBox;
                var operatorField = control.FindName("tbOperator") as WatermarkTextBox;
                var vesselField = control.FindName("tbVesselName") as WatermarkTextBox;
                var locationField = control.FindName("tbLocation") as WatermarkTextBox;
                var commentsField = control.FindName("tbDataSetComments") as WatermarkTextBox;

                Assert.IsNotNull(projectNameField);
                Assert.IsNotNull(operatorField);
                Assert.IsNotNull(vesselField);
                Assert.IsNotNull(locationField);
                Assert.IsNotNull(commentsField);

                Assert.AreEqual("Required", operatorField.WatermarkContent);
                Assert.AreEqual("Required", vesselField.WatermarkContent);
                Assert.AreEqual("Required", locationField.WatermarkContent);
                Assert.AreEqual("Optional", commentsField.WatermarkContent);

                Assert.AreEqual(48d, projectNameField.MinHeight);
                Assert.AreEqual(48d, operatorField.MinHeight);
                Assert.AreEqual(VerticalAlignment.Center, operatorField.VerticalContentAlignment);
                Assert.AreEqual(48d, vesselField.MinHeight);
                Assert.AreEqual(48d, locationField.MinHeight);
                Assert.IsTrue(commentsField.AcceptsReturn);
                Assert.AreEqual(TextWrapping.Wrap, commentsField.TextWrapping);
                Assert.AreEqual(ScrollBarVisibility.Auto, commentsField.VerticalScrollBarVisibility);
                Assert.AreEqual(60d, commentsField.Height);
                Assert.AreEqual(60d, commentsField.MinHeight);
                Assert.AreEqual(120d, commentsField.MaxHeight);
            });
        }

        [TestMethod]
        public void ProjectDetails_UsesUnderlinesAndAlignsValuesWithLabels()
        {
            StaTestHelper.Run(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var control = new Projects();
                var name = (TextBox)control.FindName("tbDataSetName");
                var operatorField = (WatermarkTextBox)control.FindName("tbOperator");
                var vessel = (WatermarkTextBox)control.FindName("tbVesselName");
                var location = (WatermarkTextBox)control.FindName("tbLocation");
                var id = (Label)control.FindName("lbDataSetID");
                id.Content = "18";
                name.Text = "Project";
                operatorField.Text = "Operator";
                vessel.Text = "Vessel";

                var window = new Window
                {
                    Content = control,
                    Width = 1400,
                    Height = 900,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None
                };
                window.Show();
                try
                {
                    control.UpdateLayout();
                    var grid = (Grid)name.Parent;
                    var fields = new TextBox[] { name, operatorField, vessel, location };
                    foreach (var field in fields)
                    {
                        Assert.AreEqual(new Thickness(0, 0, 0, 1), field.BorderThickness);
                        Assert.AreEqual(new Thickness(8, 0, 8, 0), field.Padding);
                        Assert.AreEqual(VerticalAlignment.Center, field.VerticalContentAlignment);
                        Assert.AreEqual(48d, field.ActualHeight, 0.1);
                        var label = grid.Children.OfType<TextBlock>()
                            .Single(item => Grid.GetRow(item) == Grid.GetRow(field));
                        var labelText = new TextRange(label.ContentStart, label.ContentEnd).Text;
                        Assert.IsTrue(labelText.EndsWith(" *"), $"{field.Name}: [{labelText}]");
                        var marker = label.Inlines.OfType<Run>().Single(run => run.Text == "*");
                        Assert.AreEqual(control.FindResource("SesErrorBrush"), marker.Foreground, field.Name);
                        Assert.AreEqual(label.Foreground, label.Inlines.OfType<Run>().First().Foreground, field.Name);
                    }
                    var legend = FindVisualText(control, "* Mandatory field");
                    Assert.IsNotNull(legend);
                    Assert.AreEqual(control.FindResource("SesErrorBrush"), legend.Inlines.OfType<Run>().Single(run => run.Text == "*").Foreground);

                    foreach (var field in fields.Take(3))
                    {
                        var label = grid.Children.OfType<TextBlock>()
                            .Single(item => Grid.GetRow(item) == Grid.GetRow(field));
                        var labelCenter = label.TranslatePoint(new Point(0, label.ActualHeight / 2), grid).Y;
                        var textRect = field.GetRectFromCharacterIndex(0);
                        Assert.IsFalse(textRect.IsEmpty, "The field text should be laid out.");
                        var textCenter = field.TranslatePoint(new Point(0, textRect.Top + textRect.Height / 2), grid).Y;
                        Assert.IsTrue(Math.Abs(labelCenter - textCenter) <= 2,
                            $"{label.Text} label and value should be vertically aligned.");
                    }

                    location.ApplyTemplate();
                    var watermark = (TextBlock)location.Template.FindName("PART_Watermark", location);
                    Assert.AreEqual(Visibility.Visible, watermark.Visibility);
                    var locationLabel = grid.Children.OfType<TextBlock>()
                        .Single(item => Grid.GetRow(item) == Grid.GetRow(location));
                    var locationLabelCenter = locationLabel.TranslatePoint(new Point(0, locationLabel.ActualHeight / 2), grid).Y;
                    var watermarkCenter = watermark.TranslatePoint(new Point(0, watermark.ActualHeight / 2), grid).Y;
                    Assert.IsTrue(Math.Abs(locationLabelCenter - watermarkCenter) <= 2,
                        "The Location label and placeholder should be vertically aligned.");

                    var nameStart = name.TranslatePoint(name.GetRectFromCharacterIndex(0).TopLeft, grid).X;
                    foreach (var field in fields.Skip(1).Take(2))
                    {
                        var textStart = field.TranslatePoint(field.GetRectFromCharacterIndex(0).TopLeft, grid).X;
                        Assert.AreEqual(nameStart, textStart, 1, $"{field.Name} should start at the same position as the project name.");
                    }
                    var watermarkStart = watermark.TranslatePoint(new Point(), grid).X;
                    Assert.AreEqual(nameStart, watermarkStart, 1, "The placeholder should align with the entered values.");
                    var idText = FindVisualText(id, "18");
                    Assert.IsNotNull(idText);
                    var idStart = idText.TranslatePoint(new Point(), grid).X;
                    Assert.AreEqual(nameStart, idStart, 1, "The ID should align with the entered values.");

                    location.Text = "Location";
                    control.UpdateLayout();
                    var locationStart = location.TranslatePoint(location.GetRectFromCharacterIndex(0).TopLeft, grid).X;
                    Assert.AreEqual(watermarkStart, locationStart, 1, "Entering a value should not change its horizontal alignment.");
                    Assert.AreEqual(Visibility.Collapsed, watermark.Visibility);

                    name.Text = string.Join(" ", Enumerable.Repeat("Long project name", 40));
                    control.UpdateLayout();
                    Assert.IsTrue(name.ActualHeight > 48, "A wrapped project name must not be clipped by a fixed-height row.");
                }
                finally
                {
                    window.Close();
                }
            });
        }

        private static TextBlock FindVisualText(DependencyObject parent, string text)
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is TextBlock block && new TextRange(block.ContentStart, block.ContentEnd).Text == text)
                    return block;

                var result = FindVisualText(child, text);
                if (result != null)
                    return result;
            }

            return null;
        }
    }
}
