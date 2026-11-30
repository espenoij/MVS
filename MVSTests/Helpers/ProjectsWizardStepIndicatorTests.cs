using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MVS;
using MVSTests.TestInfrastructure;

namespace MVSTests.Helpers
{
    [TestClass]
    public class ProjectsWizardStepIndicatorTests
    {
        [TestMethod]
        public void StepIndicator_PreservesOrderStatusAndReachability()
        {
            StaTestHelper.Run(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var control = new Projects();
                var indicator = control.FindName("wizardStepBar") as UniformGrid;
                Assert.IsNotNull(indicator, "Wizard steps should use the native WPF step indicator.");

                var steps = indicator.Children.OfType<Button>().ToArray();
                CollectionAssert.AreEqual(
                    new[] { "Setup", "LiDAR", "Capture", "Review", "Report" },
                    steps.Select(step => step.Content as string).ToArray());

                var updateSteps = typeof(Projects).GetMethod(
                    "UpdateStepProgressBar",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(updateSteps);
                updateSteps.Invoke(control, new object[] { 3 });

                CollectionAssert.AreEqual(
                    new[] { "Completed", "Completed", "Current", "Upcoming", "Upcoming" },
                    steps.Select(step => step.Tag as string).ToArray());
                CollectionAssert.AreEqual(
                    new[] { true, false, false, false, false },
                    steps.Select(step => step.IsEnabled).ToArray());
            });
        }

        [TestMethod]
        public void Selection_RecordedProjectUnlocksResultsAndSwitchingProjectRestoresSetupGating()
        {
            StaTestHelper.Run(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var control = new Projects();
                var viewModel = new MainWindowVM();
                typeof(Projects).GetField("mainWindowVM", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(control, viewModel);
                var refresh = typeof(Projects).GetMethod("UpdateWizardNavigation", BindingFlags.Instance | BindingFlags.NonPublic);
                var steps = ((UniformGrid)control.FindName("wizardStepBar")).Children.OfType<Button>().ToArray();
                var banner = (TextBlock)control.FindName("tbRequirements");
                var header = (TextBlock)control.FindName("tbWizardProjectName");
                var status = (TextBlock)control.FindName("tbAnalysisStatus");

                viewModel.SelectedProject = new Project
                {
                    Name = "Recorded project",
                    StartTime = new DateTime(2025, 1, 8, 12, 0, 0),
                    EndTime = new DateTime(2025, 1, 8, 12, 45, 0)
                };
                refresh.Invoke(control, null);

                Assert.AreEqual("Recorded project", header.Text);
                Assert.AreEqual(Visibility.Visible, header.Visibility);
                Assert.AreEqual(
                    "Project 'Recorded project' has recorded motion data. Select Review to view the results or Report to prepare a report. Missing setup fields: operator, vessel name, location.",
                    banner.Text);
                Assert.AreEqual("Recorded project selected. Select Review to view the results.", status.Text);
                CollectionAssert.AreEqual(new[] { true, true, true, true, true }, steps.Select(step => step.IsEnabled).ToArray());
                CollectionAssert.AreEqual(new[] { "Current", "Completed", "Completed", "Upcoming", "Upcoming" }, steps.Select(step => step.Tag as string).ToArray());
                Assert.AreEqual(false, typeof(Projects).GetMethod("CanGenerateReport", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(control, null));

                viewModel.SelectedProject = new Project { Name = "New project" };
                refresh.Invoke(control, null);

                Assert.AreEqual("New project", header.Text);
                Assert.AreEqual("Project selected. Complete the missing setup fields to continue.", status.Text);
                StringAssert.Contains(banner.Text, "\u2717 Enter operator");
                CollectionAssert.AreEqual(new[] { true, false, false, false, false }, steps.Select(step => step.IsEnabled).ToArray());
                CollectionAssert.AreEqual(new[] { "Current", "Upcoming", "Upcoming", "Upcoming", "Upcoming" }, steps.Select(step => step.Tag as string).ToArray());

                viewModel.SelectedProject.Operator = "Operator";
                viewModel.SelectedProject.VesselName = "Vessel";
                viewModel.SelectedProject.Location = "Location";
                refresh.Invoke(control, null);
                CollectionAssert.AreEqual(new[] { true, true, false, false, false }, steps.Select(step => step.IsEnabled).ToArray());
                Assert.AreEqual("Project selected. Continue to LiDAR correction.", status.Text);

                viewModel.SelectedProject = null;
                refresh.Invoke(control, null);
                Assert.AreEqual(Visibility.Collapsed, header.Visibility);
                StringAssert.Contains(banner.Text, "\u2717 Select a project");
                Assert.AreEqual("Select or create a project to begin.", status.Text);
                CollectionAssert.AreEqual(new[] { true, false, false, false, false }, steps.Select(step => step.IsEnabled).ToArray());
            });
        }
    }
}
