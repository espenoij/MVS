using System;
using MVS.Models;

namespace MVS.Services.Reporting
{
    /// <summary>
    /// Plain, UI-independent snapshot of everything a verification report needs:
    /// project/session metadata, the per-axis statistics that were calculated,
    /// the recommended and applied corrections, and (optionally) pre-rendered
    /// chart graphics.
    ///
    /// Keeping this a simple POCO lets the PDF builder be unit-tested without a
    /// running WPF application, a database, or a live <see cref="ProjectVM"/>.
    /// </summary>
    public class VerificationReportModel
    {
        // ----- Project / session metadata (already formatted for display) -----
        public string ProjectName { get; set; }
        public string Comments { get; set; }
        public string Operator { get; set; }
        public string VesselName { get; set; }
        public string Location { get; set; }
        public string InputSetup { get; set; }
        public string StartTime { get; set; }
        public string EndTime { get; set; }
        public string Duration { get; set; }
        public bool HasCorrectionApplied { get; set; }
        public string CorrectionAppliedAt { get; set; }
        public DateTime GeneratedUtc { get; set; } = DateTime.UtcNow;

        // ----- Per-axis statistics (reference, vessel/test and deviation) -----
        public AxisStatistics RefPitch { get; set; } = AxisStatistics.Empty;
        public AxisStatistics TestPitch { get; set; } = AxisStatistics.Empty;
        public AxisStatistics DevPitch { get; set; } = AxisStatistics.Empty;

        public AxisStatistics RefRoll { get; set; } = AxisStatistics.Empty;
        public AxisStatistics TestRoll { get; set; } = AxisStatistics.Empty;
        public AxisStatistics DevRoll { get; set; } = AxisStatistics.Empty;

        public AxisStatistics RefHeave { get; set; } = AxisStatistics.Empty;
        public AxisStatistics TestHeave { get; set; } = AxisStatistics.Empty;
        public AxisStatistics DevHeave { get; set; } = AxisStatistics.Empty;

        // ----- Final results: recommended vs applied corrections -----
        public double RecommendedCorrectionPitch { get; set; }
        public double RecommendedCorrectionRoll { get; set; }
        public double RecommendedCorrectionHeave { get; set; }

        public double AppliedCorrectionPitch { get; set; }
        public double AppliedCorrectionRoll { get; set; }
        public double AppliedCorrectionHeave { get; set; }

        // ----- Operator-supplied report metadata (equipment, setup, conditions,
        //       acceptance criteria, observations, appendix notes) -----
        public MruReportMetadata Metadata { get; set; } = new MruReportMetadata();

        // ----- Pairwise correlation and estimated latency per axis -----
        public PairedSeriesStatistics PitchPair { get; set; } = PairedSeriesStatistics.Empty;
        public PairedSeriesStatistics RollPair { get; set; } = PairedSeriesStatistics.Empty;
        public PairedSeriesStatistics HeavePair { get; set; } = PairedSeriesStatistics.Empty;

        // ----- Optional graphics (PNG bytes). Rendered on the UI thread. -----
        public byte[] DeviationChartPng { get; set; }
        public byte[] MeansChartPng { get; set; }
        public byte[] LogoPng { get; set; }

        // ----- Modern report design graphics (GDI+ rendered, embedded as full-width panels) -----
        /// <summary>Cover page: premium SES-branded full-page panel (900x760 GDI).</summary>
        public byte[] CoverBannerPng { get; set; }
        /// <summary>Executive dashboard panel: KPI cards, per-axis status cards, data-quality metrics.</summary>
        public byte[] ExecutiveDashboardPng { get; set; }
        /// <summary>Bullet chart panel: three-row horizontal deviation vs. scale chart.</summary>
        public byte[] BulletChartsPng { get; set; }
        /// <summary>Correction cards panel: three large Pitch/Roll/Heave correction summary cards.</summary>
        public byte[] CorrectionCardsPng { get; set; }
        /// <summary>Correlation bars panel: color-coded horizontal bars for each axis correlation and latency.</summary>
        public byte[] CorrelationBarsPng { get; set; }
        /// <summary>Data quality confidence panel: overall verification confidence score with progress bars.</summary>
        public byte[] ConfidencePanelPng { get; set; }
        /// <summary>Session overview panel: four info cards (Project, Vessel, Session, Operator).</summary>
        public byte[] SessionOverviewPng { get; set; }
        /// <summary>Compliance scorecards panel: one card per criterion plus overall verdict.</summary>
        public byte[] ComplianceScorecardsPng { get; set; }
        /// <summary>Compliance summary banner: large full-width "VERIFICATION QUALITY / EXCELLENT" verdict panel shown at the top of Section 4.</summary>
        public byte[] ComplianceSummaryBannerPng { get; set; }

        /// <summary>Pitch axis summary banner (full-width, 900x280 GDI). Shows key metrics above the detail table.</summary>
        public byte[] PitchAxisSummaryPng  { get; set; }
        /// <summary>Roll axis summary banner (full-width, 900x280 GDI). Shows key metrics above the detail table.</summary>
        public byte[] RollAxisSummaryPng   { get; set; }
        /// <summary>Heave axis summary banner (full-width, 900x280 GDI). Shows key metrics above the detail table.</summary>
        public byte[] HeaveAxisSummaryPng  { get; set; }

        /// <summary>Returns the pre-rendered axis summary PNG for the given axis, or null.</summary>
        public byte[] AxisSummaryPng(VerificationAxisKind axis)
        {
            switch (axis)
            {
                case VerificationAxisKind.Pitch: return PitchAxisSummaryPng;
                case VerificationAxisKind.Roll:  return RollAxisSummaryPng;
                default:                         return HeaveAxisSummaryPng;
            }
        }

        /// <summary>Number of averaged samples backing the deviation result.</summary>
        public int SampleCount
        {
            get { return DevPitch?.SampleCount ?? 0; }
        }

        /// <summary>
        /// Worst (highest) outlier percentage observed across all reference and
        /// test axes. Used by the PDF compliance section to compare against the
        /// operator's max-outlier acceptance criterion.
        /// </summary>
        public double WorstOutlierPercent
        {
            get
            {
                double worst = double.NaN;
                foreach (var s in new[] { RefPitch, TestPitch, RefRoll, TestRoll, RefHeave, TestHeave })
                {
                    if (s == null || s.SampleCount == 0 || double.IsNaN(s.OutlierPercent))
                        continue;
                    worst = double.IsNaN(worst) ? s.OutlierPercent : Math.Max(worst, s.OutlierPercent);
                }
                return worst;
            }
        }

        /// <summary>True when there is captured data to report on.</summary>
        public bool HasData
        {
            get { return SampleCount > 0; }
        }

        /// <summary>
        /// Generates a plain-language default assessment text for the Acceptance
        /// Criteria discussion field, based on the captured numbers.  Only call
        /// this when the operator has not yet written their own narrative.
        /// </summary>
        public string GenerateDefaultDiscussion()
        {
            double actualMin = 0;
            if (!string.IsNullOrWhiteSpace(Duration) && TimeSpan.TryParse(Duration, out TimeSpan ts))
                actualMin = ts.TotalMinutes;

            return VerificationAssessment.GenerateAssessmentText(SampleCount, actualMin, WorstOutlierPercent);
        }

        // Duration thresholds - kept for backward compatibility; canonical values now live on VerificationAssessment.
        private const double MinDurationAcceptableMinutes  = VerificationAssessment.MinDurationAcceptableMinutes;
        private const double MinDurationRecommendedMinutes = VerificationAssessment.MinDurationRecommendedMinutes;

        /// <summary>
        /// Builds a report model from the live project and its view model. Run
        /// this after <see cref="ProjectVM.ComputeExtendedStatistics"/> so the
        /// statistics are current.
        /// </summary>
        public static VerificationReportModel FromProject(Project project, ProjectVM vm)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (vm == null) throw new ArgumentNullException(nameof(vm));

            return new VerificationReportModel
            {
                ProjectName = string.IsNullOrWhiteSpace(project.Name) ? "(unnamed project)" : project.Name,
                Comments = project.Comments,
                Operator = project.Operator,
                VesselName = project.VesselName,
                Location = project.Location,
                InputSetup = project.InputMRUs.GetDescription(),
                StartTime = project.StartTimeString2,
                EndTime = project.EndTimeString2,
                Duration = project.DurationString,
                HasCorrectionApplied = project.HasCorrectionApplied,
                CorrectionAppliedAt = project.CorrectionAppliedAtString,
                GeneratedUtc = DateTime.UtcNow,

                RefPitch = vm.RefPitchStats ?? AxisStatistics.Empty,
                TestPitch = vm.TestPitchStats ?? AxisStatistics.Empty,
                DevPitch = vm.DevPitchStats ?? AxisStatistics.Empty,

                RefRoll = vm.RefRollStats ?? AxisStatistics.Empty,
                TestRoll = vm.TestRollStats ?? AxisStatistics.Empty,
                DevRoll = vm.DevRollStats ?? AxisStatistics.Empty,

                RefHeave = vm.RefHeaveStats ?? AxisStatistics.Empty,
                TestHeave = vm.TestHeaveStats ?? AxisStatistics.Empty,
                DevHeave = vm.DevHeaveStats ?? AxisStatistics.Empty,

                RecommendedCorrectionPitch = vm.RecommendedCorrectionPitch,
                RecommendedCorrectionRoll = vm.RecommendedCorrectionRoll,
                RecommendedCorrectionHeave = vm.RecommendedCorrectionHeave,

                AppliedCorrectionPitch = project.AppliedCorrectionPitch,
                AppliedCorrectionRoll = project.AppliedCorrectionRoll,
                AppliedCorrectionHeave = project.AppliedCorrectionHeave,

                Metadata = project.ReportMetadata ?? new MruReportMetadata(),

                PitchPair = vm.PitchPairStats ?? PairedSeriesStatistics.Empty,
                RollPair = vm.RollPairStats ?? PairedSeriesStatistics.Empty,
                HeavePair = vm.HeavePairStats ?? PairedSeriesStatistics.Empty,
            };
        }

        // ============================================================
        // Per-axis convenience accessors used by the renderer/exporter
        // ============================================================

        public string AxisTitle(VerificationAxisKind axis)
        {
            switch (axis)
            {
                case VerificationAxisKind.Pitch: return "Pitch";
                case VerificationAxisKind.Roll: return "Roll";
                default: return "Heave";
            }
        }

        public string Unit(VerificationAxisKind axis)
        {
            return VerificationAssessment.Unit(axis);
        }

        /// <summary>
        /// Reference scale used to draw the deviation magnitude bars. Mirrors the
        /// MagnitudeScale used by the review cards (1 degree, 0.5 metre).
        /// </summary>
        public double MagnitudeScale(VerificationAxisKind axis)
        {
            return axis == VerificationAxisKind.Heave ? 0.5 : 1.0;
        }

        public AxisStatistics RefStats(VerificationAxisKind axis)
        {
            switch (axis)
            {
                case VerificationAxisKind.Pitch: return RefPitch;
                case VerificationAxisKind.Roll: return RefRoll;
                default: return RefHeave;
            }
        }

        public AxisStatistics TestStats(VerificationAxisKind axis)
        {
            switch (axis)
            {
                case VerificationAxisKind.Pitch: return TestPitch;
                case VerificationAxisKind.Roll: return TestRoll;
                default: return TestHeave;
            }
        }

        public AxisStatistics DevStats(VerificationAxisKind axis)
        {
            switch (axis)
            {
                case VerificationAxisKind.Pitch: return DevPitch;
                case VerificationAxisKind.Roll: return DevRoll;
                default: return DevHeave;
            }
        }

        public double RecommendedCorrection(VerificationAxisKind axis)
        {
            switch (axis)
            {
                case VerificationAxisKind.Pitch: return RecommendedCorrectionPitch;
                case VerificationAxisKind.Roll: return RecommendedCorrectionRoll;
                default: return RecommendedCorrectionHeave;
            }
        }

        public double AppliedCorrection(VerificationAxisKind axis)
        {
            switch (axis)
            {
                case VerificationAxisKind.Pitch: return AppliedCorrectionPitch;
                case VerificationAxisKind.Roll: return AppliedCorrectionRoll;
                default: return AppliedCorrectionHeave;
            }
        }

        public PairedSeriesStatistics PairStats(VerificationAxisKind axis)
        {
            switch (axis)
            {
                case VerificationAxisKind.Pitch: return PitchPair;
                case VerificationAxisKind.Roll: return RollPair;
                default: return HeavePair;
            }
        }

        /// <summary>
        /// Per-axis deviation acceptance thresholds are no longer user-entered;
        /// always returns null. Kept for backward compatibility with
        /// <see cref="Compliance"/> and <see cref="Services.VerificationAssessment.ConclusionSentence"/>.
        /// </summary>
        public double? AcceptanceThreshold(VerificationAxisKind axis) => null;

        /// <summary>
        /// Always returns <see cref="ComplianceResult.NotAssessed"/> because
        /// per-axis deviation thresholds are no longer operator-configured.
        /// Data quality compliance is evaluated separately in the PDF exporter.
        /// </summary>
        public ComplianceResult Compliance(VerificationAxisKind axis)
        {
            double mean = DevStats(axis)?.Mean ?? double.NaN;
            return VerificationAssessment.EvaluateCompliance(mean, AcceptanceThreshold(axis));
        }
    }
}
