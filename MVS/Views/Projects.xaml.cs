 using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using MVS.Models;
using MVS.Views.Controls;
using static MVS.MainWindow;

namespace MVS
{
    /// <summary>
    /// Interaction logic for Projects.xaml
    /// </summary>
    public partial class Projects : UserControl
    {
        // Database handler
        private MVSDatabase mvsDatabase;

        // Motion Data Set List
        private ObservableCollectionEx<Project> mvsProjectList = new ObservableCollectionEx<Project>();

        private MainWindowVM mainWindowVM;
        private Config config;
        private ProjectVM projectVM;

        // LiDAR wizard view model (Step 2). Used to gate wizard navigation on correction state.
        private LivoxLidarVM _livoxVM;

        // Currently subscribed project (for live wizard re-evaluation on Name/InputMRUs changes).
        private Project _subscribedProject;

        // Data View worker
        private readonly BackgroundWorker dataViewWorker = new BackgroundWorker();

        private MainWindow.UpdateUIButtonsCallback updateUIButtonsCallback;
        private Action startRecordingCallback;
        private Action stopRecordingCallback;
        // Progress dialog
        private DialogDataAnalysisProgress progressDlg;

        // ---- Step 5 report generation / preview state ----
        // The generated PDF is cached in-memory so navigating back to Step 5 and
        // saving to disc do not trigger a fresh (potentially slow) generation.
        private byte[] _reportPdfBytes;
        // Id of the project the cached report belongs to (used to detect staleness).
        private int? _reportProjectId;
        // Guards against concurrent/re-entrant generation while a report is building.
        private bool _reportGenerating;
        // Tracks whether a report has been generated for the current project session.
        private bool _reportGenerated;
        // Tracks whether input fields changed after the last report generation.
        private bool _reportNeedsUpdate;
        // Guards TextChanged handlers during LoadSelectedItemsDetails.
        private bool _loadingDetails;

        // Tracks whether the review (Step 4) charts have been populated from the full
        // database session for the current project. Live capture does not set this;
        // the review charts are (re)built from the database only when the user enters
        // Step 4, so review graphs update only after capture is complete.
        private bool _reviewDataLoaded;

        // Live-update timer for the duration banner while recording is active.
        private readonly DispatcherTimer _recordingBannerTimer;
        private DateTime _recordingStartTime;

        public Projects()
        {
            InitializeComponent();

            _recordingBannerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _recordingBannerTimer.Tick += (s, e) => durationBanner.UpdateLive(_recordingStartTime);
        }

        public void Init(MainWindowVM mainWindowVM, ProjectVM projectVM, Config config, MVSDatabase mvsDatabase, UpdateUIButtonsCallback updateUIButtonsCallback, Action startRecordingCallback, Action stopRecordingCallback)
        {
            // Database
            this.mvsDatabase = mvsDatabase;

            // Config
            this.config = config;

            // VM
            this.mainWindowVM = mainWindowVM;
            this.projectVM = projectVM;

            this.updateUIButtonsCallback = updateUIButtonsCallback;
            this.startRecordingCallback = startRecordingCallback;
            this.stopRecordingCallback = stopRecordingCallback;

            // Wire the MainWindowVM bridge
            // recording-button bindings (StartButtonEnabled / StopButtonEnabled)
            // resolve to MainWindowVM and never briefly inherit ProjectVM.
            mainWindowVMBridge.DataContext = mainWindowVM;

            DataContext = projectVM;

            InitUI();
        }

        public void InitUI()
        {
            // Wire up the embedded Data Analysis charts (Step 4 — Review).
            ucDataAnalysis.Init(projectVM);

            // Wire up the live input charts shown during capture (Step 3).
            ucCaptureCharts.Init(projectVM);

            // Liste med sensor verdier
            gvProjects.ItemsSource = mvsProjectList;

            // Analysis init
            InitDataViewWorker();

            // Laste sensor data
            LoadProjects();

            //// Sette første set som selected
            //if (gvProjects.Items.Count > 0)
            //{
            //    gvProjects.SelectedItem = gvProjects.Items[0];
            //    mainWindowVM.SelectedSession = (MotionDataSet)gvProjects.Items[0];
            //    LoadSelectedItemsDetails();
            //}

            // Explicitly clear the report metadata editor's DataContext so it does
            // not inherit ProjectVM and fire spurious binding errors before a project
            // is selected (Metadata = null sets DataContext = null, overriding inheritance).
            ucReportMetadata.Metadata = null;

            UpdateUIStates(false);

            // Set initial wizard step.
            SetWizardStep(1);
            UpdateWizardNavigation();
        }

        private IReadOnlyList<string> GetMissingRequiredReportFields()
        {
            var metadata = mainWindowVM?.SelectedProject?.ReportMetadata;
            return metadata?.GetMissingRequiredFields() ?? Array.Empty<string>();
        }

        private bool CanGenerateReport()
        {
            return mainWindowVM?.SelectedProject != null &&
                   projectVM != null &&
                   mainWindowVM.SelectedProject.ReportMetadata != null &&
                   mainWindowVM.SelectedProject.ReportMetadata.HasAllRequiredFields();
        }

        private string GetReportRequirementsText()
        {
            var missing = GetMissingRequiredReportFields();
            if (missing.Count == 0)
                return "Step 5 complete — all required Report Details fields are filled. You can generate the report.";

            return "To generate a report you must fill these required Report Details fields: " +
                   string.Join("; ", missing) + ".";
        }

        /// <summary>
        /// Wires the embedded Livox LiDAR wizard page (wizard step 2) to its view model.
        /// Called from MainWindow after the LivoxLidarVM has been constructed.
        /// </summary>
        public void InitLidar(LivoxLidarVM livoxVM)
        {
            _livoxVM = livoxVM;

            // Re-evaluate wizard navigation whenever the LiDAR correction state changes
            // (e.g. when the user applies or clears the correction in Step 2).
            if (livoxVM?.Correction != null)
                livoxVM.Correction.PropertyChanged += (s, e) => Dispatcher.Invoke(UpdateWizardNavigation);

            ucWizardLivoxLidarPage.Init(livoxVM);

            UpdateWizardNavigation();
        }

        public void UpdateUIStates(bool serverStarted)
        {
            // Vi kan ikke utføre data set endringer dersom server kjører.
            if (serverStarted)
            {
                btnNew.IsEnabled = false;
                btnDelete.IsEnabled = false;
                btnClearRecording.IsEnabled = false;

                gvProjects.IsEnabled = false;

                // Disable report fields when server is running
                tbDataSetName.IsEnabled = false;
                tbDataSetComments.IsEnabled = false;
                tbOperator.IsEnabled = false;
                tbVesselName.IsEnabled = false;
                tbLocation.IsEnabled = false;
                chkCorrectionApplied.IsEnabled = false;
                ucReportMetadata.IsEnabled = false;
            }
            else
            {
                btnNew.IsEnabled = true;

                // Er et data sett valgt?
                if (mainWindowVM?.SelectedProject == null)
                {
                    btnDelete.IsEnabled = false;
                    btnClearRecording.IsEnabled = false;
                }
                else
                {
                    btnDelete.IsEnabled = true;

                    if (mainWindowVM.SelectedProject.StartTime == System.Data.SqlTypes.SqlDateTime.MinValue.Value)
                    {
                        btnClearRecording.IsEnabled = false;
                    }
                    else
                    {
                        btnClearRecording.IsEnabled = true;
                    }
                }

                gvProjects.IsEnabled = true;

                // Enable/disable report fields based on project selection
                if (mainWindowVM?.SelectedProject != null)
                {
                    tbDataSetName.IsEnabled = true;
                    tbDataSetComments.IsEnabled = true;
                    tbOperator.IsEnabled = true;
                    tbVesselName.IsEnabled = true;
                    tbLocation.IsEnabled = true;
                    chkCorrectionApplied.IsEnabled = true;
                    ucReportMetadata.IsEnabled = true;
                }
                else
                {
                    tbDataSetName.IsEnabled = false;
                    tbDataSetComments.IsEnabled = false;
                    tbOperator.IsEnabled = false;
                    tbVesselName.IsEnabled = false;
                    tbLocation.IsEnabled = false;
                    chkCorrectionApplied.IsEnabled = false;
                    ucReportMetadata.IsEnabled = false;
                }
            }
        }

        private void LoadProjects()
        {
            // Hente liste med data set fra database
            List<Project> sessionList = mvsDatabase.GetAllProjects();

            if (sessionList != null)
            {
                // Legge alle data inn i listview for visning på skjerm
                foreach (var item in sessionList)
                {
                    // Laste timestamps på data set
                    mvsDatabase.LoadTimestamps(item);

                    mvsProjectList.Insert(0, item);
                }
            }
        }

        public void Start()
        {
            UpdateUIStates(true);

            // Start live banner updates. Recording status is shown in-page via the
            // duration banner; no separate popup dialog is used.
            _recordingStartTime = DateTime.UtcNow;
            durationBanner.UpdateLive(_recordingStartTime);
            _recordingBannerTimer.Start();
        }

        public void Stop(OperationsMode mode)
        {
            // Stop live banner updates.
            _recordingBannerTimer.Stop();

            // Laste timestamps på data set
            mvsDatabase.LoadTimestamps(mainWindowVM.SelectedProject);

            // Oppdatere databasen
            mvsDatabase.Update(mainWindowVM.SelectedProject);

            UpdateUIStates(false);

            // Legge data i UI
            LoadSelectedItemsDetails();

            // The Review (Step 4) charts are intentionally NOT loaded here. They are
            // (re)built from the full database session only when the user navigates to
            // the review step, so review graphs update only after capture is complete.
            if (mode == OperationsMode.Recording &&
                mainWindowVM.SelectedProject != null &&
                mainWindowVM.SelectedProject.DataSetHasData())
            {
                _reviewDataLoaded = false;
            }
        }

        private void btnNew_Click(object sender, RoutedEventArgs e)
        {
            // Legge inne nytt tomt motion data set objekt
            Project newSession = new Project();

            // Store motion data set in database
            newSession.Id = mvsDatabase.Insert(newSession);

            // Legge i listen
            mvsProjectList.Insert(0, newSession);

            // Sette ny item som selected (vil også laste data ettersom SelectionChange under kalles automatisk når vi gjør dette)
            int index = gvProjects.Items.IndexOf(newSession);
            gvProjects.SelectedItem = gvProjects.Items[index];

            updateUIButtonsCallback();
        }

        private void btnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (mainWindowVM.SelectedProject != null)
            {
                if (DialogHandler.Confirm("Delete the selected motion data set and all associated data?"))
                {
                    // Slette lagret LiDAR scan for prosjektet
                    _livoxVM?.DeleteScanForProject(mainWindowVM.SelectedProject.Id);

                    // Slette fra database
                    mvsDatabase.Remove(mainWindowVM.SelectedProject);

                    // Slette fra listen
                    mvsProjectList.Remove(mainWindowVM.SelectedProject);

                    // Sette item 0 som selected (vil også laste data ettersom SelectionChange under kalles automatisk når vi gjør dette)
                    gvProjects.SelectedItem = gvProjects.Items[0];
                }
            }

            updateUIButtonsCallback();
        }

        private void btnStartRecording_Click(object sender, RoutedEventArgs e)
        {
            startRecordingCallback?.Invoke();
        }

        private void btnStopRecording_Click(object sender, RoutedEventArgs e)
        {
            stopRecordingCallback?.Invoke();
        }

        private void btnClearRecording_Click(object sender, RoutedEventArgs e)
        {
            var project = mainWindowVM?.SelectedProject;
            if (project == null || !project.DataSetHasData())
                return;

            if (DialogHandler.Confirm("This will permanently delete all recorded motion data for this project.\n\nThis action cannot be undone."))
            {
                mvsDatabase.DeleteData(project);
                project.ClearTimestamps();
                projectVM?.ResetAnalysisResults();
                _reviewDataLoaded = false;
                LoadSelectedItemsDetails();
            }
        }

        private void gvProjects_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            mainWindowVM.SelectedProject = (sender as DataGrid).SelectedItem as Project;

            // Reset all downstream wizard data (LiDAR correction, analysis results and
            // the wizard step) so nothing from the previously selected project carries
            // over to the newly created or selected one.
            ResetDownstreamData();

            // Restore any LiDAR scan (point cloud + fit + edge) previously captured
            // for the selected project so Step 2 shows the stored data.
            _livoxVM?.SetCurrentProject(mainWindowVM.SelectedProject?.Id ?? 0);

            LoadSelectedItemsDetails();
            UpdateUIStates(false);

            if (mainWindowVM.SelectedProject != null &&
                mainWindowVM.SelectedProject.DataSetHasData())
            {
                // Existing project with data: load and display the full session now.
                _reviewDataLoaded = true;

                // Starte data analyse
                dataViewWorker.RunWorkerAsync();

                // Åpne progress dialog
                ShowAnalysisProgressDialog();
            }

            updateUIButtonsCallback();
        }

        /// <summary>
        /// Resets all downstream wizard data so that state from a previously selected
        /// project does not carry over when a new project is created or selected.
        /// Clears the shared LiDAR correction (step 2), the captured/analysis results
        /// (steps 3-4) and returns the wizard to the first step.
        /// </summary>
        private void ResetDownstreamData()
        {
            // Step 2 — clear the shared in-memory LiDAR correction state.
            _livoxVM?.ResetCorrection();

            // Steps 3-4 — clear analysis data and statistics from the previous project.
            projectVM?.ResetAnalysisResults();

            // Review charts must be re-loaded from the database for the new project.
            _reviewDataLoaded = false;

            // Step 5 — drop any cached report and reset generation state for the new project.
            _reportGenerated = false;
            _reportNeedsUpdate = false;
            InvalidateReportCache();

            // Return the wizard to the first step.
            SetWizardStep(1);
        }

        private void LoadSelectedItemsDetails()
        {
            _loadingDetails = true;
            if (mainWindowVM.SelectedProject != null)
            {
                lbDataSetID.Content = mainWindowVM.SelectedProject.Id.ToString();
                tbDataSetName.Text = mainWindowVM.SelectedProject.Name;
                tbDataSetComments.Text = mainWindowVM.SelectedProject.Comments;
                tbOperator.Text = mainWindowVM.SelectedProject.Operator;
                tbVesselName.Text = mainWindowVM.SelectedProject.VesselName;
                tbLocation.Text = mainWindowVM.SelectedProject.Location;
                SetCorrectionCheckbox(mainWindowVM.SelectedProject.HasCorrectionApplied);

                // Application always uses Reference MRU + Vessel MRU.
                if (mainWindowVM.SelectedProject.InputMRUs != InputMRUType.ReferenceMRU_TestMRU)
                {
                    mainWindowVM.SelectedProject.InputMRUs = InputMRUType.ReferenceMRU_TestMRU;
                    mvsDatabase.Update(mainWindowVM.SelectedProject);
                }
                lbDataSetDate.Content = mainWindowVM.SelectedProject.DateString;
                lbDataSetStartTime.Content = mainWindowVM.SelectedProject.StartTimeString2;
                lbDataSetEndTime.Content = mainWindowVM.SelectedProject.EndTimeString2;
                lbDataSetDuration.Content = mainWindowVM.SelectedProject.DurationString;

                tbDurationWarning.Visibility = mainWindowVM.SelectedProject.DurationWarning();

                // Scrub stale auto-generated no-data placeholder text so the
                // assessment field appears empty and gets regenerated with real
                // numbers the first time the user clicks Generate Report.
                ScrubStaleAssessmentText(mainWindowVM.SelectedProject.ReportMetadata);

                ucReportMetadata.Metadata = mainWindowVM.SelectedProject.ReportMetadata;
            }
            else
            {
                lbDataSetID.Content = string.Empty;
                tbDataSetName.Text = string.Empty;
                tbDataSetComments.Text = string.Empty;
                tbOperator.Text = string.Empty;
                tbVesselName.Text = string.Empty;
                tbLocation.Text = string.Empty;
                SetCorrectionCheckbox(false);
                lbDataSetDate.Content = string.Empty;
                lbDataSetStartTime.Content = string.Empty;
                lbDataSetEndTime.Content = string.Empty;
                lbDataSetDuration.Content = string.Empty;

                tbDurationWarning.Visibility = Visibility.Collapsed;

                ucReportMetadata.Metadata = null;
            }

            // Refresh the wizard widgets (duration banner, cards, step-4 labels).
            durationBanner.Update(mainWindowVM.SelectedProject);
            RefreshResultCards();

            // Subscribe to the selected project so Step 1 gating reacts live to
            // Name / Input MRU changes.
            SubscribeToProject(mainWindowVM.SelectedProject);

            UpdateReportButtonState();
            UpdateWizardNavigation();
            _loadingDetails = false;
        }

        /// <summary>
        /// Subscribes to the selected project's PropertyChanged so the wizard navigation
        /// (and requirements banner) re-evaluate live as the user edits Name / Input MRUs.
        /// </summary>
        private void SubscribeToProject(Project project)
        {
            if (ReferenceEquals(_subscribedProject, project))
                return;

            if (_subscribedProject != null)
                _subscribedProject.PropertyChanged -= SelectedProject_PropertyChanged;

            _subscribedProject = project;

            if (_subscribedProject != null)
                _subscribedProject.PropertyChanged += SelectedProject_PropertyChanged;
        }

        private void SelectedProject_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // If the applied corrections change, the cached report no longer matches
            // the project state, so drop it and let Step 5 regenerate on next visit.
            if (e.PropertyName == nameof(Project.HasCorrectionApplied) ||
                (e.PropertyName != null && e.PropertyName.StartsWith("AppliedCorrection", StringComparison.Ordinal)))
            {
                InvalidateReportCache();

                // Keep the checkbox on Step 5 in sync with the project's correction state.
                var project = mainWindowVM?.SelectedProject;
                if (project != null)
                    SetCorrectionCheckbox(project.HasCorrectionApplied);
            }

            UpdateWizardNavigation();
        }

        private void tbDataSetName_LostFocus(object sender, RoutedEventArgs e)
        {
            tbDataSetName_Update(sender);
        }

        private void tbDataSetName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return)
            {
                tbDataSetName_Update(sender);
                Keyboard.ClearFocus();
            }
        }

        private void tbDataSetName_Update(object sender)
        {
            if (mainWindowVM.SelectedProject != null)
            {
                mainWindowVM.SelectedProject.Name = (sender as TextBox).Text;

                // Oppdatere database
                mvsDatabase.Update(mainWindowVM.SelectedProject);

                mainWindowVM.SelectedSessionNameUpdated();
            }
        }

        private void tbDataSetDescription_LostFocus(object sender, RoutedEventArgs e)
        {
            tbDataSetDescription_Update(sender);
        }

        private void tbDataSetDescription_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return)
            {
                tbDataSetDescription_Update(sender);
                Keyboard.ClearFocus();
            }
        }

        private void tbDataSetDescription_Update(object sender)
        {
            if (mainWindowVM.SelectedProject != null)
            {
                mainWindowVM.SelectedProject.Comments = (sender as TextBox).Text;

                // Oppdatere database
                mvsDatabase.Update(mainWindowVM.SelectedProject);
            }
        }

        private void tbOperator_LostFocus(object sender, RoutedEventArgs e)
        {
            tbOperator_Update(sender);
        }

        private void tbOperator_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return)
            {
                tbOperator_Update(sender);
                Keyboard.ClearFocus();
            }
        }

        private void tbOperator_Update(object sender)
        {
            if (mainWindowVM.SelectedProject != null)
            {
                mainWindowVM.SelectedProject.Operator = (sender as TextBox).Text;
                mvsDatabase.Update(mainWindowVM.SelectedProject);
                InvalidateReportCache();
            }
        }

        private void tbVesselName_LostFocus(object sender, RoutedEventArgs e)
        {
            tbVesselName_Update(sender);
        }

        private void tbVesselName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return)
            {
                tbVesselName_Update(sender);
                Keyboard.ClearFocus();
            }
        }

        private void tbVesselName_Update(object sender)
        {
            if (mainWindowVM.SelectedProject != null)
            {
                mainWindowVM.SelectedProject.VesselName = (sender as TextBox).Text;
                mvsDatabase.Update(mainWindowVM.SelectedProject);
                InvalidateReportCache();
            }
        }

        // Persist the extended report metadata whenever a field is committed.
        private void ucReportMetadata_MetadataChanged(object sender, EventArgs e)
        {
            if (mainWindowVM.SelectedProject != null)
            {
                mvsDatabase.Update(mainWindowVM.SelectedProject);
                InvalidateReportCache();
            }

            UpdateReportButtonState();
            UpdateWizardNavigation();
        }

        private void ucReportMetadata_ValidationStateChanged(object sender, EventArgs e)
        {
            if (_loadingDetails)
                return;

            InvalidateReportCache();
            UpdateWizardNavigation();
        }

        // Fill any empty Report Details fields with the standard default text.
        private void btnInsertDefaultText_Click(object sender, RoutedEventArgs e)
        {
            var project = mainWindowVM?.SelectedProject;
            if (project == null)
                return;

            ShowInsertDefaultTextDialog(project);
        }

        private void ShowInsertDefaultTextDialog(Project project)
        {
            ArgumentNullException.ThrowIfNull(project);

            var owner = Window.GetWindow(this);
            var dialog = new Window
            {
                Title = "Insert Default Text",
                Width = 520,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = owner,
            };

            var layout = new Grid
            {
                Margin = new Thickness(24),
            };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconBorder = new Border
            {
                Width = 56,
                Height = 56,
                CornerRadius = new CornerRadius(28),
                BorderThickness = new Thickness(2),
                BorderBrush = TryFindResource("SesEnergyGreenBrush") as System.Windows.Media.Brush,
                Margin = new Thickness(0, 0, 16, 0),
                VerticalAlignment = VerticalAlignment.Top,
            };

            var iconText = new TextBlock
            {
                Text = "?",
                FontSize = 34,
                FontWeight = FontWeights.SemiBold,
                Foreground = TryFindResource("SesEnergyGreenBrush") as System.Windows.Media.Brush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
            };
            iconBorder.Child = iconText;
            Grid.SetColumn(iconBorder, 0);
            layout.Children.Add(iconBorder);

            var messageText = new TextBlock
            {
                Text = "This will overwrite any fields that are still empty with standard boilerplate text.\n\nFields you have already filled in will not be changed.\n\nProceed?",
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 24,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(messageText, 1);
            layout.Children.Add(messageText);

            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 24, 0, 0),
            };
            Grid.SetRow(buttonPanel, 1);
            Grid.SetColumnSpan(buttonPanel, 2);

            var insertButton = new Button
            {
                Content = "Insert",
                MinWidth = 120,
                Margin = new Thickness(0, 0, 8, 0),
                Style = (Style)FindResource("SesNativePrimaryButtonStyle"),
            };
            insertButton.Click += (_, _) => dialog.DialogResult = true;

            var cancelButton = new Button
            {
                Content = "Cancel",
                MinWidth = 120,
                Style = (Style)FindResource("SesNativeSecondaryButtonStyle"),
            };
            cancelButton.Click += (_, _) => dialog.DialogResult = false;

            buttonPanel.Children.Add(insertButton);
            buttonPanel.Children.Add(cancelButton);
            layout.Children.Add(buttonPanel);

            dialog.Content = layout;
            if (dialog.ShowDialog() == true)
            {
                if (!project.ReportMetadata.ApplyDefaultsToEmptyFields())
                    return;

                ucReportMetadata.Metadata = null;
                ucReportMetadata.Metadata = project.ReportMetadata;

                mvsDatabase.Update(project);
                InvalidateReportCache();
            }
        }

        private void tbLocation_LostFocus(object sender, RoutedEventArgs e)
        {
            tbLocation_Update(sender);
        }

        private void tbLocation_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return)
            {
                tbLocation_Update(sender);
                Keyboard.ClearFocus();
            }
        }

        private void tbLocation_Update(object sender)
        {
            if (mainWindowVM.SelectedProject != null)
            {
                mainWindowVM.SelectedProject.Location = (sender as TextBox).Text;
                mvsDatabase.Update(mainWindowVM.SelectedProject);
                InvalidateReportCache();
            }
        }

        private void SetCorrectionCheckbox(bool isChecked)
        {
            chkCorrectionApplied.Checked -= chkCorrectionApplied_Changed;
            chkCorrectionApplied.Unchecked -= chkCorrectionApplied_Changed;
            chkCorrectionApplied.IsChecked = isChecked;
            chkCorrectionApplied.Checked += chkCorrectionApplied_Changed;
            chkCorrectionApplied.Unchecked += chkCorrectionApplied_Changed;
        }

        private void chkCorrectionApplied_Changed(object sender, RoutedEventArgs e)
        {
            var project = mainWindowVM?.SelectedProject;
            if (project == null || projectVM == null)
                return;

            bool apply = chkCorrectionApplied.IsChecked == true;

            if (apply)
                projectVM.ApplyRecommendedCorrection(mvsDatabase, project);
            else
                projectVM.ResetAppliedCorrection(mvsDatabase, project);

            RefreshResultCards();
            InvalidateReportCache();
        }

        private void InitDataViewWorker()
        {
            dataViewWorker.DoWork += dataViewWorker_DoWork;
            dataViewWorker.ProgressChanged += importWorker_ProgressChanged;
            dataViewWorker.RunWorkerCompleted += dataViewWorker_RunWorkerCompleted;
            dataViewWorker.WorkerReportsProgress = true;
        }

        /// <summary>
        /// Loads the full recorded session from the database and rebuilds the review
        /// (Step 4) charts, but only the first time the review step is entered for the
        /// current project. During live capture the review charts are left untouched;
        /// they are populated on demand here so review graphs reflect the complete
        /// captured dataset only after recording is done.
        /// </summary>
        private void EnsureReviewDataLoaded()
        {
            if (_reviewDataLoaded)
                return;

            var project = mainWindowVM?.SelectedProject;
            if (project == null || !project.DataSetHasData())
                return;

            // Avoid launching a second worker while one is already running.
            if (dataViewWorker.IsBusy)
                return;

            _reviewDataLoaded = true;

            dataViewWorker.RunWorkerAsync();

            ShowAnalysisProgressDialog();
        }

        private void ShowAnalysisProgressDialog()
        {
            progressDlg = new DialogDataAnalysisProgress { Owner = App.Current.MainWindow };
            progressDlg.Start(mainWindowVM);
            progressDlg.ShowDialog();
        }

        private void dataViewWorker_DoWork(object sender, DoWorkEventArgs e)
        {
            // Sette ops mode til analyse
            mainWindowVM.OperationsMode = OperationsMode.ViewData;

            // Resetter data listene i dataCalculations
            projectVM.ResetDataCalculations();

            // Laste session data fra databasen
            mvsDatabase.LoadSessionData(mainWindowVM.SelectedProject, projectVM.projectsDataList);

            // Analysere session data
            projectVM.AnalyseProjectData(dataViewWorker.ReportProgress);
        }

        private void importWorker_ProgressChanged(object sender, ProgressChangedEventArgs e)
        {
            mainWindowVM.dataAnalysisProgress = e.ProgressPercentage;
        }

        private void dataViewWorker_RunWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            projectVM.TransferToDisplay();

            progressDlg.Close();

            // Automatically apply the recommended corrections found during capture.
            var project = mainWindowVM?.SelectedProject;
            if (project != null && projectVM != null)
                projectVM.ApplyRecommendedCorrection(mvsDatabase, project);

            // Refresh result cards with newly computed statistics.
            RefreshResultCards();

            // Keep the wizard on the setup page when loading an existing project.
            // The user can manually navigate to other steps as needed.
            UpdateWizardNavigation();
        }

        // ============================================================
        // Wizard navigation
        // ============================================================

        private int currentStep = 1;

        private void SetWizardStep(int step)
        {
            if (step < 1) step = 1;
            if (step > 5) step = 5;
            currentStep = step;

            panelStep1.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
            panelStep2.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
            panelStep3.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
            panelStep4.Visibility = step == 4 ? Visibility.Visible : Visibility.Collapsed;
            panelStep5.Visibility = step == 5 ? Visibility.Visible : Visibility.Collapsed;

            MenuStateVM.Instance.lidarPageActive = (step == 2);

            UpdateStepProgressBar(step);

            if (projectVM != null)
                projectVM.CurrentWizardStep = step;

            UpdateWizardNavigation();

            // On entering the review step, (re)build the review charts from the full
            // database session so they reflect the complete captured dataset rather than
            // the live rolling window. This is done only once per project session; the
            // review graphs therefore update only after capture is complete.
            if (step == 4)
            {
                EnsureReviewDataLoaded();
            }

            // On entering the report step, show the cached report if one is already
            // available for this project; otherwise prompt the user to generate it.
            // Generation itself is triggered explicitly via the Generate Report button.
            if (step == 5)
            {
                RefreshReportPreviewState();
            }
        }

        private void UpdateWizardNavigation()
        {
            var project = mainWindowVM?.SelectedProject;
            bool hasData = project != null && project.DataSetHasData();
            bool lidarApplied = _livoxVM?.Correction != null && _livoxVM.Correction.IsActive;

            // Evaluate the minimum requirements for the current step. The user may only
            // proceed to the next step once these are met.
            bool canProceed;
            string requirementsText;
            bool requirementsMet;

            switch (currentStep)
            {
                case 1:
                    // Step 1 — Setup: project selected, named, and input MRUs chosen.
                    bool hasProject = project != null;
                    bool hasName = project != null && !string.IsNullOrWhiteSpace(project.Name);
                    bool hasInputMRUs = project != null && project.InputMRUs != InputMRUType.None;
                    bool hasOperator = project != null && !string.IsNullOrWhiteSpace(project.Operator);
                    bool hasVesselName = project != null && !string.IsNullOrWhiteSpace(project.VesselName);
                    bool hasLocation = project != null && !string.IsNullOrWhiteSpace(project.Location);
                    canProceed = hasProject && hasName && hasInputMRUs && hasOperator && hasVesselName && hasLocation;
                    requirementsMet = canProceed;
                    requirementsText = canProceed
                        ? "Step 1 complete — project setup is ready. Select LiDAR in the step bar to continue."
                        : "To continue you must:  " +
                          (hasProject ? "\u2713 Select a project" : "\u2717 Select a project") + "    " +
                          (hasName ? "\u2713 Enter a project name" : "\u2717 Enter a project name") + "    " +
                          (hasInputMRUs ? "\u2713 Choose the Input MRUs" : "\u2717 Choose the Input MRUs") + "    " +
                          (hasOperator ? "\u2713 Enter operator" : "\u2717 Enter operator") + "    " +
                          (hasVesselName ? "\u2713 Enter vessel name" : "\u2717 Enter vessel name") + "    " +
                          (hasLocation ? "\u2713 Enter location" : "\u2717 Enter location");
                    if (hasData)
                    {
                        requirementsText = $"Project '{project.Name}' has recorded motion data. Select Review to view the results or Report to prepare a report." +
                            (canProceed ? string.Empty : " Missing setup fields: " +
                                string.Join(", ", new[]
                                {
                                    hasName ? null : "project name",
                                    hasInputMRUs ? null : "input MRUs",
                                    hasOperator ? null : "operator",
                                    hasVesselName ? null : "vessel name",
                                    hasLocation ? null : "location"
                                }.Where(field => field != null)) + ".");
                    }
                    break;

                case 2:
                    // Step 2 — LiDAR correction: work through all four sub-steps then apply.
                    // Also satisfied when the project already has captured data (correction was applied during the original capture session).
                    bool lidarSetup    = _livoxVM != null && (_livoxVM.CanDisconnect || _livoxVM.CanFit);
                    bool lidarScanned  = _livoxVM?.CanFit == true;
                    bool lidarAnalysed = _livoxVM?.HasFitResult == true;
                    canProceed = lidarApplied || hasData;
                    requirementsMet = canProceed;
                    requirementsText = lidarApplied
                        ? "Step 2 complete — the LiDAR correction is applied to the Reference MRU. Select Capture in the step bar to continue."
                        : hasData
                            ? "Step 2 — project already has captured data. Select Capture in the step bar to continue."
                            : "To continue you must:  " +
                              (lidarSetup    ? "\u2713 1: Set up the LiDAR"    : "\u2717 1: Set up the LiDAR")    + "    " +
                              (lidarScanned  ? "\u2713 2: Perform a scan"       : "\u2717 2: Perform a scan")       + "    " +
                              (lidarAnalysed ? "\u2713 3: Analyse"              : "\u2717 3: Analyse")              + "    " +
                              (lidarApplied  ? "\u2713 4: Apply the correction" : "\u2717 4: Apply the correction");
                    break;

                case 3:
                    // Step 3 — Capture: the project must contain recorded data.
                    canProceed = hasData;
                    requirementsMet = canProceed;
                    requirementsText = canProceed
                        ? "Step 3 complete — motion data captured. Select Review in the step bar to see the results."
                        : "To continue you must:  \u2717 Record live motion data for this project.";
                    break;

                case 4:
                    // Step 4 — Review: informational only; the user may always continue to reporting.
                    canProceed = true;
                    requirementsMet = true;
                    requirementsText = "Step 4 — review the results if needed, then select Report in the step bar to continue.";
                    break;

                default:
                    // Step 5 — Apply & Report: final step, no further navigation.
                    canProceed = false;
                    requirementsMet = CanGenerateReport();
                    requirementsText = GetReportRequirementsText();
                    break;
            }

            // Update the requirements banner
            if (string.IsNullOrEmpty(requirementsText))
            {
                requirementsBanner.Visibility = Visibility.Collapsed;
            }
            else
            {
                requirementsBanner.Visibility = Visibility.Visible;
                tbRequirements.Text = requirementsText;

                if (requirementsMet)
                {
                    // Green — requirements met.
                    requirementsBanner.Background = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(0xD1, 0xE7, 0xDD));
                    requirementsBanner.BorderBrush = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(0xA3, 0xCF, 0xBB));
                    tbRequirements.Foreground = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(0x0A, 0x36, 0x22));
                }
                else
                {
                    // Amber — requirements outstanding.
                    requirementsBanner.Background = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(0xFF, 0xF3, 0xCD));
                    requirementsBanner.BorderBrush = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(0xFF, 0xE6, 0x9C));
                    tbRequirements.Foreground = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(0x66, 0x4D, 0x03));
                }
            }

            // Keep the selected project visible throughout the wizard.
            if (project != null)
            {
                tbWizardProjectName.Text = project.Name;
                tbWizardProjectName.Visibility = Visibility.Visible;
            }
            else
            {
                tbWizardProjectName.Visibility = Visibility.Collapsed;
            }

            if (currentStep == 2)
            {
                tbAnalysisStatus.Text = lidarApplied
                    ? "LiDAR correction applied to the Reference MRU."
                    : "Apply the LiDAR-derived correction to the Reference MRU before capturing data.";
            }
            else if (currentStep == 3)
            {
                tbAnalysisStatus.Text = hasData
                    ? "Data captured. Continue to review."
                    : "No data captured yet. Record or import HMS data.";
            }
            else if (currentStep == 4)
            {
                tbAnalysisStatus.Text = hasData
                    ? "Showing per-axis statistics for the selected project."
                    : "Capture data before reviewing.";
            }
            else if (currentStep == 5)
            {
                tbAnalysisStatus.Text = project != null && project.HasCorrectionApplied
                    ? "Corrections applied for this project."
                    : "No corrections applied yet.";
            }
            else
            {
                tbAnalysisStatus.Text = hasData
                    ? "Recorded project selected. Select Review to view the results."
                    : project != null
                        ? CanProceedFromStep(1)
                            ? "Project selected. Continue to LiDAR correction."
                            : "Project selected. Complete the missing setup fields to continue."
                        : "Select or create a project to begin.";
            }

            UpdateWizardStepHeaders();
        }

        /// <summary>
        /// Evaluates whether the wizard may advance from the given step to the next one.
        /// Used to determine which step items in the native indicator the user is
        /// allowed to jump to directly.
        /// </summary>
        private bool CanProceedFromStep(int step)
        {
            var project = mainWindowVM?.SelectedProject;
            bool hasData = project != null && project.DataSetHasData();
            bool lidarApplied = _livoxVM?.Correction != null && _livoxVM.Correction.IsActive;

            switch (step)
            {
                case 1:
                    bool hasProject = project != null;
                    bool hasName = project != null && !string.IsNullOrWhiteSpace(project.Name);
                    bool hasInputMRUs = project != null && project.InputMRUs != InputMRUType.None;
                    bool hasOperator = project != null && !string.IsNullOrWhiteSpace(project.Operator);
                    bool hasVesselName = project != null && !string.IsNullOrWhiteSpace(project.VesselName);
                    bool hasLocation = project != null && !string.IsNullOrWhiteSpace(project.Location);
                    return hasProject && hasName && hasInputMRUs && hasOperator && hasVesselName && hasLocation;
                case 2:
                    return lidarApplied || hasData;
                case 3:
                    return hasData;
                case 4:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Returns the furthest wizard step the user is currently allowed to reach,
        /// walking forward from step 1 while each step's requirements are satisfied.
        /// Any step less than or equal to this value is navigable (backward navigation
        /// is always permitted).
        /// </summary>
        private int MaxReachableStep()
        {
            // Missing legacy setup metadata must not block access to recorded results.
            if (mainWindowVM?.SelectedProject?.DataSetHasData() == true)
                return 5;

            int reachable = 1;
            while (reachable < 5 && CanProceedFromStep(reachable))
                reachable++;
            return reachable;
        }

        /// <summary>
        /// Updates the native step indicator so reachable step items are enabled
        /// and unreachable ones are disabled.
        /// </summary>
        private void UpdateWizardStepHeaders()
        {
            UpdateStepProgressBar(currentStep);
        }

        /// <summary>
        /// Updates the native step indicator so item statuses reflect the current step
        /// (Completed / Active / Upcoming) and only reachable steps are clickable.
        /// </summary>
        private void UpdateStepProgressBar(int step)
        {
            int maxReachable = MaxReachableStep();
            bool hasData = mainWindowVM?.SelectedProject?.DataSetHasData() == true;
            for (int i = 0; i < wizardStepBar.Children.Count; i++)
            {
                var item = wizardStepBar.Children[i] as Button;
                if (item == null)
                    continue;

                item.Tag = i + 1 == step
                    ? (CanProceedFromStep(step) ? "CurrentReady" : "Current")
                    : i + 1 < step || (hasData && (i == 1 || i == 2))
                        ? "Completed"
                        : "Upcoming";
                item.IsEnabled = (i + 1) <= maxReachable;
            }
        }

        /// <summary>
        /// Handles a click on a step item, jumping directly to that step
        /// when it is currently reachable.
        /// </summary>
        private void WizardStepButton_Click(object sender, RoutedEventArgs e)
        {
            var item = sender as Button;
            if (item != null &&
                int.TryParse(item.CommandParameter as string, out int step) &&
                step >= 1 &&
                step <= MaxReachableStep())
            {
                SetWizardStep(step);
            }
        }

        // ============================================================
        // Result-card refresh and event handlers
        // ============================================================

        private void RefreshResultCards()
        {
            if (projectVM == null)
                return;

            var project = mainWindowVM?.SelectedProject;
            bool hasCorrection = project != null && project.HasCorrectionApplied;

            ucDataAnalysis.SetResults(projectVM, project, hasCorrection);

            // Push actual verification values into the acceptance criteria display.
            int sampleCount = projectVM.DevPitchStats?.SampleCount ?? 0;

            double durationMinutes = 0;
            var sqlMin = System.Data.SqlTypes.SqlDateTime.MinValue.Value;
            if (project != null &&
                project.StartTime != sqlMin &&
                project.EndTime != sqlMin)
            {
                durationMinutes = (project.EndTime - project.StartTime).TotalMinutes;
            }

            double worstOutlier = double.NaN;
            foreach (var s in new[]
            {
                projectVM.RefPitchStats, projectVM.TestPitchStats,
                projectVM.RefRollStats,  projectVM.TestRollStats,
                projectVM.RefHeaveStats, projectVM.TestHeaveStats,
            })
            {
                if (s != null && s.SampleCount > 0 && !double.IsNaN(s.OutlierPercent))
                    worstOutlier = double.IsNaN(worstOutlier) ? s.OutlierPercent : Math.Max(worstOutlier, s.OutlierPercent);
            }

            ucReportMetadata.UpdateVerificationData(sampleCount, durationMinutes, worstOutlier);
        }

        // ============================================================
        // Report generation & preview (Step 5)
        // ============================================================

        /// <summary>
        /// Updates the report action buttons when entering Step 5 without triggering
        /// generation. If a valid report is already cached for the current project the
        /// preview/save/open actions are enabled; otherwise the user is prompted to
        /// click Generate Report.
        /// </summary>
        private void RefreshReportPreviewState()
        {
            var project = mainWindowVM?.SelectedProject;

            if (project == null || projectVM == null)
            {
                btnGenerateReport.IsEnabled = false;
                btnUpdateReport.IsEnabled = false;
                btnUpdateReport.Visibility = Visibility.Collapsed;
                MarkReportUnavailable();
                return;
            }

            UpdateReportButtonState();

            if (_reportPdfBytes != null && _reportProjectId == project.Id)
            {
                MarkReportAvailable();
            }
            else
            {
                MarkReportUnavailable();
            }
        }

        /// <summary>
        /// Ensures a report exists for the current project. Generation runs on a
        /// background thread behind a modal progress dialog. A cached report for the
        /// same project is reused so the (potentially slow) generation only happens
        /// once per project/data change unless explicit regeneration is requested.
        /// Returns true when a report is available.
        /// </summary>
        private async Task<bool> EnsureReportAsync(bool forceRegenerate = false)
        {
            var project = mainWindowVM?.SelectedProject;
            if (project == null || projectVM == null)
            {
                MarkReportUnavailable();
                return false;
            }

            if (!CanGenerateReport())
            {
                UpdateReportButtonState();
                UpdateWizardNavigation();
                DialogHandler.Alert(GetReportRequirementsText());
                return false;
            }

            // Reuse a valid cached report for this project unless the user explicitly
            // asked to rebuild it via Generate/Update Report.
            if (!forceRegenerate && _reportPdfBytes != null && _reportProjectId == project.Id)
            {
                MarkReportAvailable();
                return true;
            }

            // Guard against re-entrancy (e.g. rapid step navigation).
            if (_reportGenerating)
                return false;

            _reportGenerating = true;
            btnGenerateReport.IsEnabled = false;
            btnSaveReportToDisc.IsEnabled = false;
            btnOpenPdfReport.IsEnabled = false;

            var progress = new DialogReportProgress();

            try
            {
                // Build the report model on the UI thread — it reads view-model state.
                projectVM.ComputeExtendedStatistics();
                var model = Services.Reporting.VerificationReportModel.FromProject(project, projectVM);

                // Auto-fill the discussion field when the operator has not written one yet,
                // or when it still holds the stale no-data placeholder from a previous run
                // (persisted before data was available). Regenerate whenever we now have data
                // and the field is blank or contains only the old sentinel text.
                string existingDiscussion = model.Metadata?.AcceptanceCriteriaDiscussion ?? string.Empty;
                bool isStaleNoDataText = existingDiscussion.StartsWith(
                    "No verification data was captured", StringComparison.Ordinal) ||
                    existingDiscussion.StartsWith(
                    "Verification data has not yet been captured", StringComparison.Ordinal);
                bool shouldGenerate = string.IsNullOrWhiteSpace(existingDiscussion) ||
                                      (model.HasData && isStaleNoDataText);

                if (shouldGenerate)
                {
                    string generated = model.GenerateDefaultDiscussion();
                    if (model.Metadata != null)
                        model.Metadata.AcceptanceCriteriaDiscussion = generated;
                    ucReportMetadata.Metadata = model.Metadata;
                }

                // Load the company logo from the embedded WPF resource on the UI thread
                // before handing off to the background worker.
                model.LogoPng = LoadEmbeddedResourceBytes(
                    "pack://application:,,,/MVS;component/Resources/DocTemplate/ses-logo.png");

                progress.Show();

                // The heavy work (chart rendering + PDF build) only touches the model
                // POCO and document objects, so it is safe off the UI thread.
                byte[] bytes = await Task.Run(() => GenerateReportBytes(model));

                _reportPdfBytes = bytes;
                _reportProjectId = project.Id;
                _reportGenerated = true;
                _reportNeedsUpdate = false;

                MarkReportAvailable();
                return true;
            }
            catch (Exception ex)
            {
                _reportPdfBytes = null;
                _reportProjectId = null;
                MarkReportUnavailable();
                DialogHandler.Alert("Failed to generate the report:\n" + ex.Message);
                return false;
            }
            finally
            {
                progress.CloseProgress();
                _reportGenerating = false;
                UpdateReportButtonState();
            }
        }

        private async void btnGenerateReport_Click(object sender, RoutedEventArgs e)
        {
            await EnsureReportAsync(forceRegenerate: true);
        }



        /// <summary>
        /// Renders the result charts and exports the report to PDF bytes.
        /// Runs on a background thread; must not touch WPF UI objects.
        /// </summary>
        /// <summary>
        /// Reads an embedded WPF pack-URI resource into a byte array.
        /// Returns null if the resource is unavailable (e.g. in unit-test hosts).
        /// Must be called on the UI thread.
        /// </summary>
        private static byte[] LoadEmbeddedResourceBytes(string packUri)
        {
            try
            {
                var info = System.Windows.Application.GetResourceStream(new Uri(packUri));
                if (info == null) return null;
                using var ms = new MemoryStream();
                info.Stream.CopyTo(ms);
                return ms.ToArray();
            }
            catch
            {
                return null;
            }
        }

        private static byte[] GenerateReportBytes(Services.Reporting.VerificationReportModel model)
        {
            if (model.HasData)
            {
                model.CoverBannerPng        = Services.Reporting.ReportChartRenderer.RenderCoverBanner(model);
                model.ExecutiveDashboardPng = Services.Reporting.ReportChartRenderer.RenderExecutiveDashboard(model);
                model.SessionOverviewPng    = Services.Reporting.ReportChartRenderer.RenderSessionOverviewPanel(model);
                model.BulletChartsPng       = Services.Reporting.ReportChartRenderer.RenderBulletChartsPanel(model);
                model.CorrectionCardsPng    = Services.Reporting.ReportChartRenderer.RenderCorrectionCards(model);
                model.CorrelationBarsPng    = Services.Reporting.ReportChartRenderer.RenderCorrelationBars(model);
                model.ConfidencePanelPng          = Services.Reporting.ReportChartRenderer.RenderConfidencePanel(model);
                model.ComplianceScorecardsPng      = Services.Reporting.ReportChartRenderer.RenderComplianceScorecards(model);
                model.ComplianceSummaryBannerPng   = Services.Reporting.ReportChartRenderer.RenderComplianceSummaryBanner(model);
                model.PitchAxisSummaryPng   = Services.Reporting.ReportChartRenderer.RenderAxisSummaryCard(model, Services.VerificationAxisKind.Pitch);
                model.RollAxisSummaryPng    = Services.Reporting.ReportChartRenderer.RenderAxisSummaryCard(model, Services.VerificationAxisKind.Roll);
                model.HeaveAxisSummaryPng   = Services.Reporting.ReportChartRenderer.RenderAxisSummaryCard(model, Services.VerificationAxisKind.Heave);
                model.DeviationChartPng     = Services.Reporting.ReportChartRenderer.RenderDeviationChart(model);
                model.MeansChartPng         = Services.Reporting.ReportChartRenderer.RenderMeansChart(model);
            }

            using (var ms = new MemoryStream())
            {
                Services.Reporting.VerificationPdfReportExporter.Export(ms, model);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Enables the actions that require a generated report (preview/save/open).
        /// </summary>
        private void MarkReportAvailable()
        {
            btnSaveReportToDisc.IsEnabled = true;
            btnOpenPdfReport.IsEnabled = true;
            if (_reportPdfBytes != null)
                LoadInlineReport(_reportPdfBytes);
        }

        /// <summary>
        /// Disables the actions that require a generated report (preview/save/open).
        /// </summary>
        private void MarkReportUnavailable()
        {
            btnSaveReportToDisc.IsEnabled = false;
            btnOpenPdfReport.IsEnabled = false;
            ClearInlineReport();
        }

        /// <summary>
        /// Loads the given PDF bytes into the inline viewer and hides the placeholder.
        /// </summary>
        private void LoadInlineReport(byte[] pdfBytes)
        {
            try
            {
                inlinePdfViewer.LoadPdf(pdfBytes);
                reportViewerPlaceholder.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
            {
                ClearInlineReport();
                reportViewerPlaceholderTitle.Text = "PDF preview unavailable";
                reportViewerPlaceholderDetail.Text = "The report was generated, but its preview could not be created: " + ex.Message;
            }
        }

        /// <summary>
        /// Clears the inline viewer and shows the placeholder.
        /// </summary>
        private void ClearInlineReport()
        {
            inlinePdfViewer.Clear();
            reportViewerPlaceholderTitle.Text = "No report generated yet";
            reportViewerPlaceholderDetail.Text = "Fill in the report details and click 'Generate Report' to preview here.";
            reportViewerPlaceholder.Visibility = Visibility.Visible;
        }

        public void DisposeReportPreview()
        {
            inlinePdfViewer.Dispose();
        }

        /// <summary>
        /// Clears the AcceptanceCriteriaDiscussion field when it still holds a
        /// previously persisted no-data placeholder so that EnsureReportAsync
        /// regenerates a correct assessment from the actual captured numbers.
        /// </summary>
        private static void ScrubStaleAssessmentText(MruReportMetadata metadata)
        {
            if (metadata == null) return;
            string text = metadata.AcceptanceCriteriaDiscussion;
            if (string.IsNullOrWhiteSpace(text)) return;
            if (text.StartsWith("No verification data was captured", StringComparison.Ordinal) ||
                text.StartsWith("Verification data has not yet been captured", StringComparison.Ordinal))
            {
                metadata.AcceptanceCriteriaDiscussion = string.Empty;
            }
        }

        /// <summary>
        /// Discards any cached report so the next visit to Step 5 regenerates it.
        /// Call when the selected project or its corrections change.
        /// </summary>
        private void InvalidateReportCache()
        {
            _reportPdfBytes = null;
            _reportProjectId = null;

            if (_reportGenerated)
                _reportNeedsUpdate = true;

            UpdateReportButtonState();
        }

        private void UpdateReportButtonState()
        {
            bool valid = CanGenerateReport();
            btnGenerateReport.IsEnabled = valid;
            btnUpdateReport.IsEnabled = valid;
            btnUpdateReport.Visibility = (_reportGenerated && _reportNeedsUpdate)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void tbReportField_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_loadingDetails) return;
            InvalidateReportCache();
        }

        // ============================================================
        // Export
        // ============================================================

        private void btnSaveReportToDisc_Click(object sender, RoutedEventArgs e)
        {
            var project = mainWindowVM?.SelectedProject;
            if (project == null || projectVM == null) return;

            // The report is generated on entering Step 5; if for some reason it is
            // not available, fall back to generating it synchronously here.
            if (_reportPdfBytes == null || _reportProjectId != project.Id)
            {
                try
                {
                    projectVM.ComputeExtendedStatistics();
                    var model = Services.Reporting.VerificationReportModel.FromProject(project, projectVM);
                    _reportPdfBytes = GenerateReportBytes(model);
                    _reportProjectId = project.Id;
                }
                catch (Exception ex)
                {
                    DialogHandler.Alert("Failed to generate the report:\n" + ex.Message);
                    return;
                }
            }

            var dlg = new SaveFileDialog
            {
                Filter = "PDF file (*.pdf)|*.pdf",
                FileName = string.Format("verification_{0}_{1:yyyyMMdd_HHmmss}.pdf",
                    string.IsNullOrEmpty(project.Name) ? "project" : project.Name,
                    DateTime.UtcNow)
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    File.WriteAllBytes(dlg.FileName, _reportPdfBytes);
                    ShowPdfSavedDialog();
                }
                catch (Exception ex)
                {
                    DialogHandler.Alert("Failed to save PDF report:\n" + ex.Message);
                }
            }
        }

        private void ShowPdfSavedDialog()
        {
            bool allowClose = false;
            var dialog = new Window
            {
                Width = 400,
                Height = 180,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                Title = "PDF Saved"
            };
            dialog.Closing += (_, e) => e.Cancel = !allowClose;

            var layout = new Grid
            {
                Margin = new Thickness(16)
            };
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var icon = new Grid
            {
                Width = 36,
                Height = 36,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var iconBackground = new System.Windows.Shapes.Ellipse();
            iconBackground.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "SesEnergyGreenBrush");

            var iconText = new TextBlock
            {
                Text = "i",
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            iconText.SetResourceReference(Control.ForegroundProperty, "SesWhiteBrush");

            icon.Children.Add(iconBackground);
            icon.Children.Add(iconText);
            Grid.SetRow(icon, 0);
            Grid.SetColumn(icon, 0);

            var message = new TextBlock
            {
                Text = "PDF report saved successfully.",
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(message, 0);
            Grid.SetColumn(message, 1);

            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 12, 0, 0)
            };
            Grid.SetRow(buttonPanel, 1);
            Grid.SetColumnSpan(buttonPanel, 2);

            var okButton = new Button
            {
                Content = "OK",
                MinWidth = 100,
                IsDefault = true,
                Style = (Style)FindResource("SesNativePrimaryButtonStyle")
            };
            okButton.Click += (_, _) =>
            {
                allowClose = true;
                dialog.Close();
            };

            buttonPanel.Children.Add(okButton);
            layout.Children.Add(icon);
            layout.Children.Add(message);
            layout.Children.Add(buttonPanel);

            dialog.Content = layout;
            dialog.ShowDialog();
        }

        private void btnOpenPdfReport_Click(object sender, RoutedEventArgs e)
        {
            var project = mainWindowVM?.SelectedProject;
            if (project == null || projectVM == null) return;

            // The report is generated on entering Step 5; if for some reason it is
            // not available, fall back to generating it synchronously here.
            if (_reportPdfBytes == null || _reportProjectId != project.Id)
            {
                try
                {
                    projectVM.ComputeExtendedStatistics();
                    var model = Services.Reporting.VerificationReportModel.FromProject(project, projectVM);
                    _reportPdfBytes = GenerateReportBytes(model);
                    _reportProjectId = project.Id;
                }
                catch (Exception ex)
                {
                    DialogHandler.Alert("Failed to generate the report:\n" + ex.Message);
                    return;
                }
            }

            try
            {
                // Write the report to a temp file and open it with the system's
                // default PDF viewer.
                string fileName = string.Format("verification_{0}_{1:yyyyMMdd_HHmmss}.pdf",
                    string.IsNullOrEmpty(project.Name) ? "project" : project.Name,
                    DateTime.UtcNow);
                string path = Path.Combine(Path.GetTempPath(), fileName);
                File.WriteAllBytes(path, _reportPdfBytes);

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                DialogHandler.Alert("Failed to open PDF report:\n" + ex.Message);
            }
        }
    }
}
