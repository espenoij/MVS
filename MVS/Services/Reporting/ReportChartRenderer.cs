using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using MVS.Models;
using MVS.Services;

namespace MVS.Services.Reporting
{
    /// <summary>
    /// Renders verification result charts and designed panels to PNG byte arrays
    /// using GDI+ (System.Drawing). Plain bitmaps are embedded directly into the
    /// PDF so rendering is deterministic and runs without a visual tree.
    ///
    /// Palette follows the modern MRU report design specification:
    ///   Primary (Deep Navy)   #0D1F3C â€” authoritative backgrounds, cover
    ///   Secondary (Steel Blue) #1B4F8A â€” section headers, card borders
    ///   Accent (Teal)          #00A8A8 â€” highlights, icons, accent bars
    ///   Success                #2DB87A â€” good / verified indicators
    ///   Warning (Amber)        #F5A623 â€” near-threshold, acceptable
    ///   Failure (Red)          #E03A3A â€” poor quality, attention needed
    ///   Reference MRU          #1A6EBF â€” steel blue (existing on-screen token)
    ///   Vessel MRU             #E07B10 â€” burnt orange (existing on-screen token)
    /// </summary>
    public static class ReportChartRenderer
    {
        private static readonly CultureInfo Ci = CultureInfo.CurrentCulture;

        // SES Energy Brand Toolkit — Primary palette
        private static readonly Color ColorPrimary      = Color.FromArgb(0x33, 0x4A, 0x5C); // SES Dark Blue Grey
        private static readonly Color ColorSecondary    = Color.FromArgb(0x26, 0x37, 0x46); // SES Dark Blue Grey deep
        private static readonly Color ColorAccent       = Color.FromArgb(0x3D, 0xE6, 0xA9); // SES Energy Green
        private static readonly Color ColorSuccess      = Color.FromArgb(0x3D, 0xE6, 0xA9); // SES Energy Green (success)
        private static readonly Color ColorWarning      = Color.FromArgb(0xF5, 0xA6, 0x23); // Amber (functional)
        private static readonly Color ColorFailure      = Color.FromArgb(0xE0, 0x3A, 0x3A); // Signal Red (functional)
        private static readonly Color ColorNeutralLight = Color.FromArgb(0xF2, 0xF5, 0xF7); // Light surface
        private static readonly Color ColorNeutralMid   = Color.FromArgb(0x7F, 0x94, 0xA5); // Mid-tone grey
        private static readonly Color ColorNeutralDark  = Color.FromArgb(0x1A, 0x27, 0x32); // Near-black text
        private static readonly Color ColorDivider      = Color.FromArgb(0xD6, 0xDF, 0xE6); // Subtle divider
        private static readonly Color ColorWhite        = Color.White;
        private static readonly Color ColorBlack        = Color.FromArgb(0x0A, 0x0A, 0x0A); // Near-black

        // Signal colors — exact match to SesColors.xaml graph line palette
        private static readonly Color ColorReference = Color.FromArgb(0x1A, 0x6E, 0xBF); // Steel blue   (#1A6EBF)
        private static readonly Color ColorVessel    = Color.FromArgb(0xE0, 0x7B, 0x10); // Burnt orange (#E07B10)
        private static readonly Color ColorDeviation = Color.FromArgb(0x80, 0x40, 0xB0); // Violet       (#8040B0)
        // â”€â”€ Chart background / grid â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
        private static readonly Color ColorBackground = ColorWhite;
        private static readonly Color ColorAxis       = Color.FromArgb(100, 120, 135);
        private static readonly Color ColorGrid       = Color.FromArgb(225, 232, 237);
        private static readonly Color ColorText       = ColorNeutralDark;

        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•
        // PUBLIC API
        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•

		/// <summary>
		/// Renders a premium full-page SES Energy branded cover panel.
		/// Dark Blue Grey gradient background, geometric motif, large typography,
		/// project metadata, and Energy Green accents.
		/// Width=900; Height=760 fills the A4 content area below the logo.
		/// </summary>
		public static byte[] RenderCoverBanner(VerificationReportModel model, int width = 900, int height = 760)
		{
			if (model == null) throw new ArgumentNullException(nameof(model));

			using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
			using (var g   = Graphics.FromImage(bmp))
			{
				g.SmoothingMode     = SmoothingMode.AntiAlias;
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

				// ── Background ───────────────────────────────────────────────────
				using (var bgBrush = new LinearGradientBrush(
					new Rectangle(0, 0, width, height),
					ColorPrimary, ColorSecondary,
					LinearGradientMode.Vertical))
				{
					g.FillRectangle(bgBrush, 0, 0, width, height);
				}

				// Geometric offshore motif: concentric circles (bottom-right corner)
				using (var motifPen = new Pen(Color.FromArgb(18, 255, 255, 255), 1.5f))
				{
					g.DrawEllipse(motifPen, width - 380, height - 280, 520, 520);
					g.DrawEllipse(motifPen, width - 310, height - 210, 400, 400);
					g.DrawEllipse(motifPen, width - 240, height - 140, 280, 280);
				}

				// Subtle diagonal grid
				using (var gridPen = new Pen(Color.FromArgb(8, 255, 255, 255), 1f))
				{
					for (int x = -height; x < width + height; x += 80)
						g.DrawLine(gridPen, x, 0, x + height, height);
				}

				// SES Energy Green accent bars (top edge + left edge)
				using (var ab = new SolidBrush(ColorAccent))
				{
					g.FillRectangle(ab, 0, 0, width, 5);
					g.FillRectangle(ab, 0, 0, 5, height);
				}

				int lp = 32; // left padding

				// ── Brand strip ──────────────────────────────────────────────────
				using (var tagFont = new Font("Segoe UI", 9f, FontStyle.Bold))
				using (var greenBr = new SolidBrush(ColorAccent))
				using (var sf      = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
					g.DrawString("SES ENERGY  |  MOTION VERIFICATION SYSTEM", tagFont, greenBr,
						new RectangleF(lp, 14, width - lp * 2, 22), sf);

				// ── Title block ──────────────────────────────────────────────────
				using (var t1Font  = new Font("Segoe UI", 36f, FontStyle.Bold))
				using (var t2Font  = new Font("Segoe UI", 28f, FontStyle.Regular))
				using (var whiteBr = new SolidBrush(ColorWhite))
				{
					g.DrawString("MOTION REFERENCE UNIT", t1Font, whiteBr, lp, 50);
					g.DrawString("VERIFICATION REPORT",   t2Font, whiteBr, lp, 100);
				}

				// Energy Green rule under title
				using (var rulePen = new Pen(ColorAccent, 3f))
					g.DrawLine(rulePen, lp, 148, lp + 480, 148);

				// ── Status banner ────────────────────────────────────────────────
				const int statusBannerY = 165;
				const int statusBannerH = 68;

				VerificationStatus vstatus = OverallStatus(model);
				Color statusColor = vstatus == VerificationStatus.Good           ? ColorSuccess
								  : vstatus == VerificationStatus.Acceptable     ? ColorWarning
								  : vstatus == VerificationStatus.NeedsAttention ? ColorFailure
								  : ColorNeutralMid;

				using (var statusBg = new SolidBrush(Color.FromArgb(210, statusColor.R, statusColor.G, statusColor.B)))
					g.FillRectangle(statusBg, lp, statusBannerY, width - lp * 2, statusBannerH);

				string statusHeadline = !model.HasData
					? "NO DATA CAPTURED"
					: vstatus == VerificationStatus.Good           ? "\u2713  VERIFICATION COMPLETED"
					: vstatus == VerificationStatus.Acceptable     ? "\u2713  VERIFICATION COMPLETED \u2014 REVIEW RECOMMENDED"
					: vstatus == VerificationStatus.NeedsAttention ? "\u26A0  VERIFICATION REQUIRES ATTENTION"
					: "PENDING \u2014 NO DATA CAPTURED";

				string statusSub = !model.HasData ? string.Empty
					: model.HasCorrectionApplied
						? "Corrections applied to vessel unit"
						: "Corrections ready \u2014 pending application to vessel unit";

				Color statusTextColor = ContrastText(statusColor);
				using (var headFont = new Font("Segoe UI", 17f, FontStyle.Bold))
				using (var subFont  = new Font("Segoe UI", 9f, FontStyle.Bold))
				using (var textBr   = new SolidBrush(statusTextColor))
				using (var sf       = new StringFormat { LineAlignment = StringAlignment.Near })
				{
					g.DrawString(statusHeadline, headFont, textBr,
						new RectangleF(lp + 14, statusBannerY + 7, width - lp * 2 - 28, 36), sf);
					if (!string.IsNullOrEmpty(statusSub))
						g.DrawString(statusSub, subFont, textBr,
							new RectangleF(lp + 14, statusBannerY + 44, width - lp * 2 - 28, 20), sf);
				}

				// ── Applied / Recommended Corrections ───────────────────────────
				int y = statusBannerY + statusBannerH + 18;

				string corrSectionLabel = model.HasData && model.HasCorrectionApplied
					? "APPLIED CORRECTIONS"
					: "RECOMMENDED CORRECTIONS";

				using (var secLblFont = new Font("Segoe UI", 8.5f, FontStyle.Bold))
				using (var greenBr    = new SolidBrush(ColorAccent))
					g.DrawString(corrSectionLabel, secLblFont, greenBr, lp, y);

				y += 20;

				// Three correction value cards: PITCH | ROLL | HEAVE
				int cardGap = 8;
				int cardW   = (width - lp * 2 - cardGap * 2) / 3;
				const int cardH = 90;

				void DrawCorrCard(int cx, int cy, string axisLabel, double corrValue, string unit)
				{
					// Frosted card background
					using (var cardBg = new SolidBrush(Color.FromArgb(38, 255, 255, 255)))
						g.FillRectangle(cardBg, cx, cy, cardW, cardH);

					// Left accent bar
					using (var accentBr = new SolidBrush(ColorAccent))
						g.FillRectangle(accentBr, cx, cy, 4, cardH);

					// Axis label
					using (var axFont  = new Font("Segoe UI", 8f, FontStyle.Bold))
					using (var greenBr2 = new SolidBrush(ColorAccent))
						g.DrawString(axisLabel, axFont, greenBr2, cx + 12, cy + 8);

					// Large correction value
					string valText = !model.HasData || double.IsNaN(corrValue)
						? "\u2014"
						: string.Format(Ci, "{0:+0.000;-0.000;0.000}", corrValue);

					using (var valFont  = new Font("Segoe UI", 26f, FontStyle.Bold))
					using (var whiteBr2 = new SolidBrush(ColorWhite))
						g.DrawString(valText, valFont, whiteBr2, cx + 12, cy + 24);

					// Unit
					using (var unitFont = new Font("Segoe UI", 9f, FontStyle.Regular))
					using (var mutedBr  = new SolidBrush(Color.FromArgb(170, 255, 255, 255)))
						g.DrawString(unit, unitFont, mutedBr, cx + 12, cy + 68);
				}

				double pitchCorr = model.HasCorrectionApplied
					? model.AppliedCorrectionPitch : model.RecommendedCorrectionPitch;
				double rollCorr  = model.HasCorrectionApplied
					? model.AppliedCorrectionRoll  : model.RecommendedCorrectionRoll;
				double heaveCorr = model.HasCorrectionApplied
					? model.AppliedCorrectionHeave : model.RecommendedCorrectionHeave;

				DrawCorrCard(lp,                            y, "PITCH", pitchCorr, "degrees");
				DrawCorrCard(lp + cardW + cardGap,          y, "ROLL",  rollCorr,  "degrees");
				DrawCorrCard(lp + (cardW + cardGap) * 2,   y, "HEAVE", heaveCorr, "metres");

				y += cardH + 18;

				// ── Quality Indicators ───────────────────────────────────────────
				using (var secLblFont = new Font("Segoe UI", 8.5f, FontStyle.Bold))
				using (var greenBr    = new SolidBrush(ColorAccent))
					g.DrawString("DATA QUALITY", secLblFont, greenBr, lp, y);

				y += 20;

				int qualW   = (width - lp * 2 - cardGap * 2) / 3;
				const int qualH = 54;

				void DrawQualCard(int cx, int cy, string value, string label)
				{
					using (var cardBg = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
						g.FillRectangle(cardBg, cx, cy, qualW, qualH);

					using (var valFont  = new Font("Segoe UI", 16f, FontStyle.Bold))
					using (var whiteBr2 = new SolidBrush(ColorWhite))
						g.DrawString(value, valFont, whiteBr2, cx + 10, cy + 6);

					using (var lblFont2 = new Font("Segoe UI", 8f, FontStyle.Regular))
					using (var mutedBr  = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
						g.DrawString(label, lblFont2, mutedBr, cx + 10, cy + 32);
				}

				string sampleVal = model.HasData
					? string.Format(Ci, "{0:N0}", model.SampleCount)
					: "\u2014";

				string durationVal = "\u2014";
				if (!string.IsNullOrWhiteSpace(model.Duration) &&
					TimeSpan.TryParse(model.Duration, out TimeSpan durSpan))
					durationVal = string.Format(Ci, "{0:F1} min", durSpan.TotalMinutes);

				string outlierVal = "\u2014";
				double worstOutlier = model.WorstOutlierPercent;
				if (!double.IsNaN(worstOutlier))
					outlierVal = string.Format(Ci, "{0:F1}%", worstOutlier);

				DrawQualCard(lp,                          y, sampleVal,   "SAMPLES AVERAGED");
				DrawQualCard(lp + qualW + cardGap,        y, durationVal, "CAPTURE DURATION");
				DrawQualCard(lp + (qualW + cardGap) * 2,  y, outlierVal,  "MAXIMUM OUTLIERS");

				y += qualH + 18;

				// ── Thin divider ─────────────────────────────────────────────────
				using (var divPen = new Pen(Color.FromArgb(55, 255, 255, 255), 0.8f))
					g.DrawLine(divPen, lp, y, width - lp, y);

				y += 14;

				// ── Project metadata ─────────────────────────────────────────────
				using (var secLblFont = new Font("Segoe UI", 8.5f, FontStyle.Bold))
				using (var greenBr    = new SolidBrush(ColorAccent))
					g.DrawString("PROJECT INFORMATION", secLblFont, greenBr, lp, y);

				y += 18;

				int metaColW = (width - lp * 2) / 2;

				// Parse test date (date only — no time)
				string testDateVal = "\u2014";
				if (!string.IsNullOrWhiteSpace(model.StartTime))
				{
					testDateVal = DateTime.TryParse(model.StartTime, out DateTime testDt)
						? testDt.ToString("yyyy-MM-dd")
						: (model.StartTime.Length >= 10 ? model.StartTime[..10] : model.StartTime);
				}

				string[] mLabels = { "PROJECT", "VESSEL", "OPERATOR", "LOCATION", "TEST DATE", "REPORT DATE" };
				string[] mValues =
				{
					string.IsNullOrWhiteSpace(model.ProjectName) ? "\u2014" : model.ProjectName,
					string.IsNullOrWhiteSpace(model.VesselName)  ? "\u2014" : model.VesselName,
					string.IsNullOrWhiteSpace(model.Operator)    ? "\u2014" : model.Operator,
					string.IsNullOrWhiteSpace(model.Location)    ? "\u2014" : model.Location,
					testDateVal,
					model.GeneratedUtc.ToString("yyyy-MM-dd"),
				};

				using (var labelFont = new Font("Segoe UI", 7.5f, FontStyle.Bold))
				using (var valueFont = new Font("Segoe UI", 9.5f, FontStyle.Regular))
				using (var greenBr2  = new SolidBrush(ColorAccent))
				using (var whiteBr   = new SolidBrush(ColorWhite))
				using (var divPen    = new Pen(Color.FromArgb(40, 255, 255, 255), 0.8f))
				{
					for (int i = 0; i < mLabels.Length; i++)
					{
						int col = i % 2;
						int row = i / 2;
						int cx  = lp + col * metaColW;
						int cy  = y + row * 50;
						g.DrawLine(divPen, cx, cy, cx + metaColW - 12, cy);
						g.DrawString(mLabels[i], labelFont, greenBr2, cx, cy + 4);
						g.DrawString(TruncateStr(mValues[i], 42), valueFont, whiteBr, cx, cy + 18);
					}
				}

				y += 3 * 50;

				// ── Bottom classification band ───────────────────────────────────
				const int bandH = 48;
				using (var bandBrush = new SolidBrush(ColorAccent))
					g.FillRectangle(bandBrush, 0, height - bandH, width, bandH);

				using (var docFont = new Font("Segoe UI", 8.5f, FontStyle.Bold))
				using (var darkBr  = new SolidBrush(ColorSecondary))
				using (var sf      = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
					g.DrawString(
						"MOTION VERIFICATION SYSTEM  \u00B7  MRU VERIFICATION REPORT  \u00B7  CONFIDENTIAL",
						docFont, darkBr,
						new RectangleF(lp, height - bandH, width - lp * 2, bandH), sf);

				return ToPng(bmp);
			}
		}

		/// <summary>
		/// Renders the executive dashboard panel: two rows of three KPI cards showing
		/// Verification Status, Samples Averaged, Capture Duration (row 1) and
		/// Maximum Outlier, Corrections Applied, Verification Confidence (row 2).
		/// </summary>
		/// <summary>
		/// Renders the executive dashboard panel: a single row of four large KPI cards giving
		/// an instant status read: Verification Status | Samples Averaged | Capture Duration |
		/// Corrections Applied. Data quality detail lives in the dedicated Data Quality section.
		/// </summary>
        /// <summary>
        /// Renders the Executive Dashboard: 6 KPI cards in a 2x3 grid.
        /// Row 1: Verification Status | Samples | Capture Duration
        /// Row 2: Max Outlier Rate | Corrections | Confidence Score
        /// Width=900; Height=300 for A4 content area.
        /// </summary>
        public static byte[] RenderExecutiveDashboard(VerificationReportModel model, int width = 900, int height = 420)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));

            using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            using (var g   = Graphics.FromImage(bmp))
            {
                g.SmoothingMode     = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(ColorNeutralLight);

                const int cols  = 3;
                const int rows  = 3;
                int gap         = 10;
				int headerH     = 8;
                int rowH        = (height - headerH - gap * (rows + 1)) / rows;
                int cardW       = (width  - gap * (cols + 1)) / cols;

                // ── Derive card data (calculations unchanged) ────────────────────────────
                VerificationStatus vstatus = OverallStatus(model);
                Color  statusColor = StatusBadgeColor(vstatus);
                string statusValue = !model.HasData ? "NO DATA" :
                    vstatus == VerificationStatus.Good       ? "\u2713 VERIFIED" :
                    vstatus == VerificationStatus.Acceptable ? "ACCEPTABLE" : "\u26A0 ATTENTION";

                string samplesValue = model.HasData ? model.SampleCount.ToString("N0") : "\u2014";
                Color  samplesColor = model.HasData ? SamplesColor(model.SampleCount) : ColorNeutralMid;

                double durationMin = 0;
                if (!string.IsNullOrWhiteSpace(model.Duration) &&
                    TimeSpan.TryParse(model.Duration, out TimeSpan ts))
                    durationMin = ts.TotalMinutes;
                string durValue = durationMin > 0
                    ? string.Format(Ci, "{0:F1} MIN", durationMin) : "\u2014";
                Color durColor = durationMin >= VerificationAssessment.MinDurationRecommendedMinutes ? ColorSuccess
                              : durationMin >= VerificationAssessment.MinDurationAcceptableMinutes  ? ColorWarning
                              : durationMin > 0 ? ColorFailure : ColorNeutralMid;

                double worst        = model.WorstOutlierPercent;
                string outlierValue = (double.IsNaN(worst) || !model.HasData)
                    ? "\u2014" : string.Format(Ci, "{0:F1} %", worst);
                Color outlierColor  = (double.IsNaN(worst) || !model.HasData) ? ColorNeutralMid
                    : worst <= VerificationAssessment.OutlierAcceptablePercent ? ColorSuccess
                    : worst <= VerificationAssessment.OutlierAttentionPercent  ? ColorWarning : ColorFailure;

                string corrValue = model.HasCorrectionApplied ? "\u2713 APPLIED"
                                 : model.HasData ? "PENDING" : "\u2014";
                Color corrColor  = model.HasCorrectionApplied ? ColorSuccess
                                 : model.HasData ? ColorWarning : ColorNeutralMid;

                // Confidence score (algorithm unchanged)
                double sampleScore  = model.HasData ? Math.Min(1.0, (double)model.SampleCount / VerificationAssessment.MinSamplesGood) : 0;
                double outlierScore = (double.IsNaN(worst) || worst <= 0) ? 1.0 : Math.Max(0, 1.0 - worst / 10.0);
                double durScore     = Math.Min(1.0, durationMin / Math.Max(1, VerificationAssessment.MinDurationRecommendedMinutes));
                int    confScore    = model.HasData ? (int)Math.Round((sampleScore * 0.4 + durScore * 0.35 + outlierScore * 0.25) * 100) : 0;
                string confValue    = model.HasData ? confScore + " / 100" : "\u2014";
                Color  confColor    = confScore >= 80 ? ColorSuccess : confScore >= 60 ? ColorWarning : ColorFailure;

                // Correction values per axis
                double pitchCorr = model.RecommendedCorrection(VerificationAxisKind.Pitch);
                double rollCorr  = model.RecommendedCorrection(VerificationAxisKind.Roll);
                double heaveCorr = model.RecommendedCorrection(VerificationAxisKind.Heave);
                string pitchUnit = model.Unit(VerificationAxisKind.Pitch);
                string rollUnit  = model.Unit(VerificationAxisKind.Roll);
                string heaveUnit = model.Unit(VerificationAxisKind.Heave);

                string FmtCorr(double v, string unit) =>
                    (model.HasData && !double.IsNaN(v))
                        ? string.Format(Ci, "{0:+0.000;-0.000;0.000} {1}", v, unit)
                        : "\u2014";

                // Row 0: Status | Samples | Duration
                // Row 1: Outliers | Corrections | Confidence
                // Row 2: Pitch Correction | Roll Correction | Heave Correction
                var cards = new[]
                {
                    (row: 0, col: 0, label: "VERIFICATION STATUS", value: statusValue,          color: statusColor),
                    (row: 0, col: 1, label: "SAMPLES",             value: samplesValue,          color: samplesColor),
                    (row: 0, col: 2, label: "CAPTURE DURATION",    value: durValue,              color: durColor),
                    (row: 1, col: 0, label: "MAX OUTLIER RATE",    value: outlierValue,          color: outlierColor),
                    (row: 1, col: 1, label: "CORRECTIONS",         value: corrValue,             color: corrColor),
                    (row: 1, col: 2, label: "CONFIDENCE",          value: confValue,             color: confColor),
                    (row: 2, col: 0, label: "PITCH CORRECTION",    value: FmtCorr(pitchCorr, pitchUnit),  color: ColorAccent),
                    (row: 2, col: 1, label: "ROLL CORRECTION",     value: FmtCorr(rollCorr,  rollUnit),   color: ColorAccent),
                    (row: 2, col: 2, label: "HEAVE CORRECTION",    value: FmtCorr(heaveCorr, heaveUnit),  color: ColorAccent),
                };

                foreach (var card in cards)
                {
                    int cx = gap + card.col * (cardW + gap);
                    int cy = headerH + gap + card.row * (rowH + gap);

                    // Card body + border
                    using (var bg = new SolidBrush(ColorWhite))
                        g.FillRectangle(bg, cx, cy, cardW, rowH);
                    using (var borderPen = new Pen(ColorDivider, 1f))
                        g.DrawRectangle(borderPen, cx, cy, cardW - 1, rowH - 1);

                    // Thick colored top accent bar
                    using (var accentBr = new SolidBrush(card.color))
                        g.FillRectangle(accentBr, cx, cy, cardW, 8);

                    // Primary value — scaled font, slightly tighter than before
                    float fs = card.value.Length <= 5  ? 26f
                             : card.value.Length <= 9  ? 21f
                             : card.value.Length <= 13 ? 17f : 13f;
                    using (var valFont  = new Font("Segoe UI", fs, FontStyle.Bold))
                    using (var valBrush = new SolidBrush(ColorNeutralDark))
                    using (var sf       = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(card.value, valFont, valBrush,
                            new RectangleF(cx + 4, cy + 10, cardW - 8, rowH - 30), sf);

                    // Label pinned to bottom — ALL CAPS, muted
                    using (var lFont  = new Font("Segoe UI", 7.5f, FontStyle.Bold))
                    using (var lBrush = new SolidBrush(ColorNeutralMid))
                    using (var sf     = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(card.label, lFont, lBrush,
                            new RectangleF(cx, cy + rowH - 20, cardW, 17), sf);
                }

                return ToPng(bmp);
            }
        }

		/// <summary>
		/// Renders a three-row horizontal bullet chart panel (Pitch, Roll, Heave)
		/// showing the deviation magnitude relative to the reference scale, with
		/// green / amber / red zone bands and a clear threshold marker.
		/// </summary>
        public static byte[] RenderBulletChartsPanel(VerificationReportModel model, int width = 900, int height = 210)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));

            using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            using (var g   = Graphics.FromImage(bmp))
            {
                g.SmoothingMode     = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(ColorWhite);

                DrawSectionHeader(g, "DEVIATION vs. REFERENCE SCALE", 0, 0, width, 32);

                int y = 36;
                int rowH = (height - 40) / 3;

                var rows = new[]
                {
                    ("Pitch",  VerificationAssessment.Unit(VerificationAxisKind.Pitch),
                     model.DevPitch?.Mean  ?? double.NaN,
                     model.MagnitudeScale(VerificationAxisKind.Pitch)),
                    ("Roll",   VerificationAssessment.Unit(VerificationAxisKind.Roll),
                     model.DevRoll?.Mean   ?? double.NaN,
                     model.MagnitudeScale(VerificationAxisKind.Roll)),
                    ("Heave",  VerificationAssessment.Unit(VerificationAxisKind.Heave),
                     model.DevHeave?.Mean  ?? double.NaN,
                     model.MagnitudeScale(VerificationAxisKind.Heave)),
                };

                foreach (var (label, unit, value, scale) in rows)
                {
                    DrawBulletRow(g, 0, y, width, rowH, label, unit, value, scale);
                    y += rowH;
                }

                return ToPng(bmp);
            }
        }

        /// <summary>
        /// Horizontal bar chart of the calculated mean deviation per axis.
        /// </summary>
        public static byte[] RenderDeviationChart(VerificationReportModel model, int width = 900, int height = 320)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));

            var rows = new[]
            {
				new BarRow("Pitch deviation",  model.DevPitch?.Mean  ?? 0, "\u00B0", ColorDeviation, "Deviation"),
				new BarRow("Roll deviation",   model.DevRoll?.Mean   ?? 0, "\u00B0", ColorDeviation, "Deviation"),
				new BarRow("Heave deviation",  model.DevHeave?.Mean  ?? 0, "m",      ColorDeviation, "Deviation"),
            };

            return RenderHorizontalBars(model, "Calculated deviation  (Vessel \u2212 Reference)", rows, width, height, signed: true);
        }

        /// <summary>
        /// Grouped horizontal bars comparing reference and vessel mean per axis.
        /// </summary>
        public static byte[] RenderMeansChart(VerificationReportModel model, int width = 900, int height = 380)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));

            var rows = new[]
            {
				new BarRow("Pitch \u2014 Reference", model.RefPitch?.Mean  ?? 0, "\u00B0", ColorReference, "Reference"),
				new BarRow("Pitch \u2014 Vessel",    model.TestPitch?.Mean ?? 0, "\u00B0", ColorVessel, "Vessel"),
				new BarRow("Roll \u2014 Reference",  model.RefRoll?.Mean   ?? 0, "\u00B0", ColorReference, "Reference"),
				new BarRow("Roll \u2014 Vessel",     model.TestRoll?.Mean  ?? 0, "\u00B0", ColorVessel, "Vessel"),
				new BarRow("Heave \u2014 Reference", model.RefHeave?.Mean  ?? 0, "m",      ColorReference, "Reference"),
				new BarRow("Heave \u2014 Vessel",    model.TestHeave?.Mean ?? 0, "m",      ColorVessel, "Vessel"),
            };

			return RenderHorizontalBars(model, "Reference vs. Vessel mean", rows, width, height, signed: true);
		}

		/// <summary>
		/// Three premium hero cards showing the recommended correction value for each axis.
		/// Corrections are the dominant visual element (large type, dark card, accent bar).
		/// </summary>
		public static byte[] RenderCorrectionCards(VerificationReportModel model, int width = 900, int height = 420)
		{
			if (model == null) throw new ArgumentNullException(nameof(model));

			using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
			using (var g   = Graphics.FromImage(bmp))
			{
				g.SmoothingMode     = SmoothingMode.AntiAlias;
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
				g.Clear(ColorNeutralLight);

				int gap   = 12;
				int cardW = (width - gap * 4) / 3;
				int cardY = 8;
				int cardH = height - cardY - 8;

				var axes = new[]
				{
					("PITCH",
					 model.RecommendedCorrection(VerificationAxisKind.Pitch),
					 model.AppliedCorrection(VerificationAxisKind.Pitch),
					 model.Unit(VerificationAxisKind.Pitch)),
					("ROLL",
					 model.RecommendedCorrection(VerificationAxisKind.Roll),
					 model.AppliedCorrection(VerificationAxisKind.Roll),
					 model.Unit(VerificationAxisKind.Roll)),
					("HEAVE",
					 model.RecommendedCorrection(VerificationAxisKind.Heave),
					 model.AppliedCorrection(VerificationAxisKind.Heave),
					 model.Unit(VerificationAxisKind.Heave)),
				};

				for (int i = 0; i < axes.Length; i++)
				{
					var (label, recommended, applied, unit) = axes[i];
					int cx = gap + i * (cardW + gap);

					// Dark card body
					using (var cardBg = new SolidBrush(ColorPrimary))
						g.FillRectangle(cardBg, cx, cardY, cardW, cardH);

					// Energy Green top accent bar (6 px — slightly heavier for prominence)
					using (var accentBrush = new SolidBrush(ColorAccent))
						g.FillRectangle(accentBrush, cx, cardY, cardW, 6);

					// Axis label — "PITCH CORRECTION", "ROLL CORRECTION", "HEAVE CORRECTION"
					using (var labelFont = new Font("Segoe UI", 11f, FontStyle.Bold))
					using (var greenBr   = new SolidBrush(ColorAccent))
					using (var sf        = new StringFormat { Alignment = StringAlignment.Center })
						g.DrawString(label + " CORRECTION", labelFont, greenBr,
							new RectangleF(cx, cardY + 14, cardW, 26), sf);

					// Hero value — applied correction is the focal point when available
					bool   hasData  = model.HasData && !double.IsNaN(recommended);
					double heroVal  = (model.HasCorrectionApplied && hasData) ? applied : recommended;
					string valStr   = hasData
						? string.Format(Ci, "{0:+0.000;-0.000;0.000} {1}", heroVal, unit)
						: "\u2014";

					using (var valFont = new Font("Segoe UI", 30f, FontStyle.Bold))
					using (var whiteBr = new SolidBrush(ColorWhite))
					using (var sf      = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
						g.DrawString(valStr, valFont, whiteBr,
							new RectangleF(cx + 4, cardY + 46, cardW - 8, cardH - 108), sf);

					// Divider
					using (var divPen = new Pen(Color.FromArgb(50, 255, 255, 255), 1f))
						g.DrawLine(divPen, cx + 20, cardY + cardH - 58, cx + cardW - 20, cardY + cardH - 58);

					// Status badge — "✓ APPLIED" in green, "PENDING" in amber
					string statusStr = model.HasCorrectionApplied ? "\u2713  APPLIED" : "PENDING";
					Color  statusCol = model.HasCorrectionApplied ? ColorAccent : ColorWarning;
					DrawTintedBadge(g, cx + 20, cardY + cardH - 50, cardW - 40, 30, statusCol, statusStr);

					// Recommended footnote when applied value differs
					if (model.HasCorrectionApplied && hasData && Math.Abs(applied - recommended) > 1e-6)
					{
						string recStr = string.Format(Ci, "Recommended: {0:+0.000;-0.000;0.000} {1}", recommended, unit);
						using (var aFont   = new Font("Segoe UI", 7.5f))
						using (var mutedBr = new SolidBrush(ColorNeutralMid))
						using (var sf      = new StringFormat { Alignment = StringAlignment.Center })
							g.DrawString(recStr, aFont, mutedBr,
								new RectangleF(cx, cardY + cardH - 18, cardW, 16), sf);
					}
				}

				return ToPng(bmp);
			}
		}

		private static void DrawPillBadge(Graphics g, int x, int y, int w, int h, string text, Color bg)
        {
            using (var brush = new SolidBrush(bg))
                g.FillRectangle(brush, x, y, w, h);
            using (var font      = new Font("Segoe UI", 7f, FontStyle.Bold))
            using (var textBrush = new SolidBrush(ContrastText(bg)))
            using (var sf        = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, font, textBrush, new RectangleF(x, y, w, h), sf);
        }

        /// <summary>
        /// Draws a tinted status badge with spec-compliant SES brand background/text colors.
        /// SUCCESS: #DFF8EE bg / #1E7A54 text  WARNING: #FFF3D6 bg / #B87C00 text
        /// FAIL: #FDE0E0 bg / #B42318 text
        /// </summary>
        private static void DrawTintedBadge(Graphics g, int x, int y, int w, int h, Color accentColor, string text)
        {
            double luma = (accentColor.R * 0.299 + accentColor.G * 0.587 + accentColor.B * 0.114) / 255.0;
            bool isGreen  = accentColor.G > 180 && accentColor.R < 100;
            bool isAmber  = accentColor.R > 200 && accentColor.G > 100 && accentColor.B < 80;
            bool isRed    = accentColor.R > 180 && accentColor.G < 80;

            Color bgColor, fgColor;
            if (isGreen)
            {
                bgColor = Color.FromArgb(0xDF, 0xF8, 0xEE);
                fgColor = Color.FromArgb(0x1E, 0x7A, 0x54);
            }
            else if (isAmber)
            {
                bgColor = Color.FromArgb(0xFF, 0xF3, 0xD6);
                fgColor = Color.FromArgb(0xB8, 0x7C, 0x00);
            }
            else if (isRed)
            {
                bgColor = Color.FromArgb(0xFD, 0xE0, 0xE0);
                fgColor = Color.FromArgb(0xB4, 0x23, 0x18);
            }
            else
            {
                bgColor = Color.FromArgb(0xF2, 0xF5, 0xF7);
                fgColor = ColorNeutralDark;
            }

            using (var bgBrush = new SolidBrush(bgColor))
                g.FillRectangle(bgBrush, x, y, w, h);
            using (var font    = new Font("Segoe UI", 7.5f, FontStyle.Bold))
            using (var fgBrush = new SolidBrush(fgColor))
            using (var sf     = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, font, fgBrush, new RectangleF(x, y, w, h), sf);
        }

		/// <summary>
		/// Renders a session overview panel: four info cards showing Project, Vessel,
		/// Session timing, and Operator in a single row.
		/// </summary>
		public static byte[] RenderSessionOverviewPanel(VerificationReportModel model, int width = 900, int height = 180)
		{
			if (model == null) throw new ArgumentNullException(nameof(model));

			using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
			using (var g   = Graphics.FromImage(bmp))
			{
				g.SmoothingMode     = SmoothingMode.AntiAlias;
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
				g.Clear(ColorNeutralLight);

				int gap   = 8;
				int cardW = (width - gap * 5) / 4;
				int cardY = 8;
				int cardH = height - cardY - 6;

				string startEnd = (string.IsNullOrWhiteSpace(model.StartTime) ? "\u2014" : model.StartTime)
								+ "\n" +
								(string.IsNullOrWhiteSpace(model.EndTime) ? "\u2014" : model.EndTime);

				var cards = new[]
				{
					("PROJECT",  string.IsNullOrWhiteSpace(model.ProjectName) ? "\u2014" : model.ProjectName),
					("VESSEL",   string.IsNullOrWhiteSpace(model.VesselName)  ? "\u2014" : model.VesselName),
					("SESSION",  startEnd),
					("OPERATOR", string.IsNullOrWhiteSpace(model.Operator)    ? "\u2014" : model.Operator),
				};

				for (int i = 0; i < cards.Length; i++)
				{
					var (title, value) = cards[i];
					int cx = gap + i * (cardW + gap);

					using (var bg = new SolidBrush(ColorWhite))
						g.FillRectangle(bg, cx, cardY, cardW, cardH);
					using (var border = new Pen(ColorDivider, 1f))
						g.DrawRectangle(border, cx, cardY, cardW - 1, cardH - 1);
					using (var accent = new SolidBrush(ColorAccent))
						g.FillRectangle(accent, cx, cardY, 4, cardH);

					using (var tFont = new Font("Segoe UI", 7.5f, FontStyle.Bold))
					using (var tBrush = new SolidBrush(ColorNeutralMid))
						g.DrawString(title, tFont, tBrush, cx + 12, cardY + 8);

					using (var vFont = new Font("Segoe UI", 10f, FontStyle.Bold))
					using (var vBrush = new SolidBrush(ColorNeutralDark))
					using (var sf    = new StringFormat { LineAlignment = StringAlignment.Near })
						g.DrawString(value, vFont, vBrush,
							new RectangleF(cx + 12, cardY + 24, cardW - 20, cardH - 30), sf);
				}

				return ToPng(bmp);
			}
		}

		/// <summary>
		/// Renders a full-width executive summary banner for Section 4.
		/// Dark SES-branded background, large verdict word, eyebrow label, two-line
		/// subtitle and a large watermark icon.  The reader understands the quality
		/// verdict at a glance before reading the KPI cards or detail table below.
		/// Width=900; Height=160 GDI -> 681x121 pt in the PDF.
		/// </summary>
		public static byte[] RenderComplianceSummaryBanner(VerificationReportModel model, int width = 900, int height = 160)
		{

			if (model == null) throw new ArgumentNullException(nameof(model));



			// â”€â”€ Derive overall quality â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

			int samples = model.SampleCount;
			double durationMin = 0;
			if (!string.IsNullOrWhiteSpace(model.Duration) &&
				TimeSpan.TryParse(model.Duration, out TimeSpan ts))
				durationMin = ts.TotalMinutes;
			double worst = model.WorstOutlierPercent;



			bool samplesGood  = samples    >= VerificationAssessment.MinSamplesGood;
			bool durationGood = durationMin >= VerificationAssessment.MinDurationRecommendedMinutes;
			bool outliersGood = double.IsNaN(worst) || worst <= VerificationAssessment.OutlierAcceptablePercent;
			bool samplesOk    = samples    >= VerificationAssessment.MinSamplesAcceptable;
			bool durationOk   = durationMin >= VerificationAssessment.MinDurationAcceptableMinutes;
			bool outliersOk   = double.IsNaN(worst) || worst <= VerificationAssessment.OutlierAttentionPercent;



			bool allGood = samplesGood && durationGood && outliersGood;
			bool anyFail = !samplesOk  || !durationOk  || !outliersOk;



			string verdict = !model.HasData ? "NO DATA"
				: allGood   ? "EXCELLENT"
				: anyFail   ? "ATTENTION REQUIRED"
				:               "ACCEPTABLE";
			string line1 = !model.HasData
				? "No verification data available."
				: allGood
				? "All data-quality criteria satisfied."
				: anyFail
				? "One or more criteria did not meet the minimum threshold."
				: "All minimum criteria met.  One or more criteria below preferred target.";
			string line2 = !model.HasData ? string.Empty
				: allGood   ? "Results are suitable for correction calculation."
				: anyFail   ? "Review the detail table below before using these results."
				:               "Review the detail table below.";



			// Verdict uses accent color â€” vivid on the dark background.

			Color accentColor = !model.HasData ? ColorNeutralMid
				: allGood   ? ColorSuccess
				: anyFail   ? ColorFailure
				:               ColorWarning;
			Color verdictColor = accentColor;



			using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))

			using (var g   = Graphics.FromImage(bmp))

			{

				g.SmoothingMode     = SmoothingMode.AntiAlias;
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;



				// â”€â”€ Background â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

				using (var bg = new SolidBrush(ColorSecondary))
					g.FillRectangle(bg, 0, 0, width, height);



				// Left accent strip (6 px)

				using (var strip = new SolidBrush(accentColor))
					g.FillRectangle(strip, 0, 0, 6, height);



				// â”€â”€ Watermark icon (behind text) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

				string wmIcon = !model.HasData ? "\u2014" : allGood ? "\u2713" : anyFail ? "\u26A0" : "\u2713";

				using (var iconFont  = new Font("Segoe UI Symbol", 96f, FontStyle.Bold))
				using (var iconBrush = new SolidBrush(Color.FromArgb(20, verdictColor)))
					g.DrawString(wmIcon, iconFont, iconBrush,
						new RectangleF(width - 180, -20, 180, height + 20),
						new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });



				int tx = 22;



				// â”€â”€ Eyebrow label â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

				using (var eyeFont  = new Font("Segoe UI", 8f, FontStyle.Bold))
				using (var eyeBrush = new SolidBrush(Color.FromArgb(140, 255, 255, 255)))
					g.DrawString("VERIFICATION QUALITY", eyeFont, eyeBrush, tx, 16);



				// â”€â”€ Thin rule below eyebrow â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

				using (var rulePen = new Pen(Color.FromArgb(55, accentColor), 1f))
					g.DrawLine(rulePen, tx, 34, tx + 240, 34);



				// â”€â”€ Large verdict word â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

				using (var vFont  = new Font("Segoe UI", 34f, FontStyle.Bold))
				using (var vBrush = new SolidBrush(verdictColor))
					g.DrawString(verdict, vFont, vBrush, tx, 40);



				// â”€â”€ Two-line subtitle â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

				using (var subFont  = new Font("Segoe UI", 8.5f, FontStyle.Regular))
				using (var subBrush = new SolidBrush(Color.FromArgb(180, 255, 255, 255)))
				{

					g.DrawString(line1, subFont, subBrush, tx, 104);
					if (!string.IsNullOrEmpty(line2))
						g.DrawString(line2, subFont, subBrush, tx, 120);
				}



				return ToPng(bmp);
			}
		}

				/// <summary>
		/// Renders a compact single-row KPI strip for Section 4.
		/// Four KPIs (Confidence | Samples | Duration | Outliers) are laid out
		/// horizontally in one light panel with thin vertical dividers.
		/// Width=900; Height=100 GDI -> 681x75 pt in the PDF.
		/// </summary>
		public static byte[] RenderComplianceScorecards(VerificationReportModel model, int width = 900, int height = 100)
		{
			if (model == null) throw new ArgumentNullException(nameof(model));

			using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
			using (var g   = Graphics.FromImage(bmp))
			{
				g.SmoothingMode     = SmoothingMode.AntiAlias;
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

				// Single white container with outer border
				using (var bg = new SolidBrush(ColorWhite))
					g.FillRectangle(bg, 0, 0, width, height);
				using (var borderPen = new Pen(ColorDivider, 1f))
					g.DrawRectangle(borderPen, 0, 0, width - 1, height - 1);

				// Samples
				int    samples       = model.SampleCount;
				string samplesVal    = samples > 0 ? samples.ToString("N0") : "\u2014";
				string samplesStatus = samples >= VerificationAssessment.MinSamplesGood       ? "GOOD" :
									   samples >= VerificationAssessment.MinSamplesAcceptable ? "ACCEPTABLE" :
									   samples >  0                                           ? "INSUFFICIENT" : "NO DATA";
				Color  samplesColor  = samples >= VerificationAssessment.MinSamplesGood       ? ColorSuccess :
									   samples >= VerificationAssessment.MinSamplesAcceptable ? ColorWarning : ColorFailure;

				// Duration
				double actualMin = 0;
				if (!string.IsNullOrWhiteSpace(model.Duration) &&
					TimeSpan.TryParse(model.Duration, out TimeSpan durTs))
					actualMin = durTs.TotalMinutes;
				string durVal    = actualMin > 0 ? string.Format(Ci, "{0:F1} min", actualMin) : "\u2014";
				string durStatus = actualMin >= VerificationAssessment.MinDurationRecommendedMinutes ? "GOOD" :
								   actualMin >= VerificationAssessment.MinDurationAcceptableMinutes  ? "ACCEPTABLE" :
								   actualMin >  0                                                    ? "INSUFFICIENT" : "NO DATA";
				Color  durColor  = actualMin >= VerificationAssessment.MinDurationRecommendedMinutes ? ColorSuccess :
								   actualMin >= VerificationAssessment.MinDurationAcceptableMinutes  ? ColorWarning : ColorFailure;

				// Outliers
				double worst         = model.WorstOutlierPercent;
				string outlierVal    = double.IsNaN(worst) || !model.HasData ? "\u2014"
									   : string.Format(Ci, "{0:F1} %", worst);
				string outlierStatus = double.IsNaN(worst) || !model.HasData ? "NO DATA" :
									   worst <= VerificationAssessment.OutlierAcceptablePercent ? "GOOD" :
									   worst <= VerificationAssessment.OutlierAttentionPercent  ? "ACCEPTABLE" : "TOO NOISY";
				Color  outlierColor  = double.IsNaN(worst) || !model.HasData ? ColorNeutralMid :
									   worst <= VerificationAssessment.OutlierAcceptablePercent ? ColorSuccess :
									   worst <= VerificationAssessment.OutlierAttentionPercent  ? ColorWarning : ColorFailure;

				// Confidence composite score
				double sampleScore   = model.HasData ? Math.Min(1.0, (double)samples / VerificationAssessment.MinSamplesGood) : 0;
				double durationScore = Math.Min(1.0, actualMin / VerificationAssessment.MinDurationRecommendedMinutes);
				double outlierScore  = double.IsNaN(worst) || worst <= 0 ? 1.0 : Math.Max(0, 1.0 - worst / 10.0);
				int    scoreInt      = model.HasData ? (int)Math.Round((sampleScore * 0.4 + durationScore * 0.35 + outlierScore * 0.25) * 100.0) : 0;
				Color  scoreColor    = model.HasData ? (scoreInt >= 80 ? ColorSuccess : scoreInt >= 60 ? ColorWarning : ColorFailure) : ColorNeutralMid;
				string confVal       = model.HasData ? scoreInt.ToString() + " / 100" : "\u2014";
				string confStatus    = !model.HasData ? "NO DATA" : scoreInt >= 80 ? "HIGH" : scoreInt >= 60 ? "ACCEPTABLE" : "LOW";

				// KPI order: Confidence (priority 1), Samples, Duration, Outliers
				var kpis = new[]
				{
					("Confidence", confVal,    confStatus,    scoreColor),
					("Samples",    samplesVal, samplesStatus, samplesColor),
					("Duration",   durVal,     durStatus,     durColor),
					("Outliers",   outlierVal, outlierStatus, outlierColor),
				};

				int cellW = width / kpis.Length;
				int padX  = 20;
				int midY  = height / 2;

				using (var labelFont  = new Font("Segoe UI", 7.5f, FontStyle.Regular))
				using (var valueFont  = new Font("Segoe UI", 13f,  FontStyle.Bold))
				using (var statusFont = new Font("Segoe UI", 7f,   FontStyle.Bold))
				using (var divPen     = new Pen(ColorDivider, 1f))
				{
					var nearSf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };

					for (int i = 0; i < kpis.Length; i++)
					{
						var (label, value, kpiStatus, accentCol) = kpis[i];
						int cx = i * cellW;

						// 3px top accent bar per KPI cell
						using (var accentBar = new SolidBrush(accentCol))
							g.FillRectangle(accentBar, cx, 0, cellW, 3);

						// Label (muted, small)
						using (var lb = new SolidBrush(ColorNeutralMid))
							g.DrawString(label, labelFont, lb,
								new RectangleF(cx + padX, midY - 34, cellW - padX * 2, 18), nearSf);

						// Value (large, bold)
						using (var vb = new SolidBrush(ColorNeutralDark))
							g.DrawString(value, valueFont, vb,
								new RectangleF(cx + padX, midY - 16, cellW - padX * 2, 28), nearSf);

						// Status (accent color, small bold)
						using (var sb2 = new SolidBrush(accentCol))
							g.DrawString(kpiStatus, statusFont, sb2,
								new RectangleF(cx + padX, midY + 14, cellW - padX * 2, 16), nearSf);

						// Vertical divider between cells
						if (i > 0)
							g.DrawLine(divPen, cx, 10, cx, height - 10);
					}

					nearSf.Dispose();
				}

				return ToPng(bmp);
			}
		}
/// <summary>
		/// Renders color-coded horizontal indicator bars for correlation and latency
		/// per axis. High correlation (>=0.95) = Energy Green; Moderate (>=0.80) = Amber;
		/// Low = Red. Latency shown on a centered timeline bar.
		/// </summary>
		public static byte[] RenderCorrelationBars(VerificationReportModel model, int width = 900, int height = 260)
		{
			if (model == null) throw new ArgumentNullException(nameof(model));

			using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
			using (var g   = Graphics.FromImage(bmp))
			{
				g.SmoothingMode     = SmoothingMode.AntiAlias;
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
				g.Clear(ColorNeutralLight);

				int y0    = 6;
				int rowH  = (height - y0 - 4) / 3;
				int labelW = 80;
				int halfW  = (width - labelW * 2 - 32) / 2;

				var pairs = new[]
				{
					("PITCH", model.PitchPair),
					("ROLL",  model.RollPair),
					("HEAVE", model.HeavePair),
				};

				using (var labelFont  = new Font("Segoe UI", 8.5f, FontStyle.Bold))
				using (var valueFont  = new Font("Consolas", 9.5f, FontStyle.Bold))
				using (var captionFont = new Font("Segoe UI", 7.5f, FontStyle.Regular))
				using (var divPen     = new Pen(ColorDivider, 0.5f))
				{
					for (int i = 0; i < pairs.Length; i++)
					{
						var (label, pair) = pairs[i];
						int cy = y0 + i * rowH;

						// Row background (alternating)
						if (i % 2 == 1)
						{
							using (var altBrush = new SolidBrush(ColorWhite))
								g.FillRectangle(altBrush, 0, cy, width, rowH);
						}

						// Axis label
						using (var lb = new SolidBrush(ColorNeutralDark))
						using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
							g.DrawString(label, labelFont, lb, new RectangleF(8, cy, labelW, rowH), sf);

						int lx = 8 + labelW;

						// ── Correlation bar ──────────────────────────────────
						double corr = pair?.Correlation ?? double.NaN;
						bool   hasCorr = !double.IsNaN(corr);
						Color  corrCol = hasCorr
							? (corr >= 0.95 ? ColorSuccess : corr >= 0.80 ? ColorWarning : ColorFailure)
							: ColorNeutralMid;

						int trackX = lx + 4;
						int trackY = cy + (rowH - 14) / 2;
						int trackW = halfW - 60;
						int trackH = 14;

						// Track background
						using (var trackBg = new SolidBrush(ColorDivider))
							g.FillRectangle(trackBg, trackX, trackY, trackW, trackH);

						// Filled bar
						if (hasCorr)
						{
							int fillW = (int)(trackW * Math.Min(1.0, Math.Max(0, corr)));
							using (var fillBr = new SolidBrush(corrCol))
								g.FillRectangle(fillBr, trackX, trackY, fillW, trackH);
						}

						// Track border
						using (var tp = new Pen(ColorNeutralMid, 0.5f))
							g.DrawRectangle(tp, trackX, trackY, trackW, trackH);

						// Correlation value label
						string corrStr = hasCorr ? string.Format("{0:0.000}", corr) : "\u2014";
						using (var vBrush = new SolidBrush(corrCol))
						using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
							g.DrawString(corrStr, valueFont, vBrush,
								new RectangleF(trackX + trackW + 6, cy, 52, rowH), sf);

						// "CORRELATION" caption + quality interpretation
						string corrQuality = !hasCorr ? "" : corr >= 0.95 ? "EXCELLENT" : corr >= 0.80 ? "GOOD" : corr >= 0.60 ? "ACCEPTABLE" : "POOR";
						using (var capBr = new SolidBrush(ColorNeutralMid))
						using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Far })
							g.DrawString("CORRELATION", captionFont, capBr,
								new RectangleF(trackX, cy + 2, trackW, (rowH - 14) / 2), sf);

						// ── Latency timeline bar ─────────────────────────────
						int lx2 = lx + halfW;
double latMs = pair != null ? pair.EstimatedLatencySeconds * 1000.0 : double.NaN;

						bool hasLat = !double.IsNaN(latMs);

						int lat_trackX = lx2;
						int lat_trackW = halfW - 60;
						int lat_centerX = lat_trackX + lat_trackW / 2;

						// Timeline base
						using (var trackBg = new SolidBrush(ColorDivider))
							g.FillRectangle(trackBg, lat_trackX, trackY, lat_trackW, trackH);

						// Center tick
						using (var cPen = new Pen(ColorNeutralDark, 1.5f))
							g.DrawLine(cPen, lat_centerX, trackY - 3, lat_centerX, trackY + trackH + 3);

						if (hasLat)
						{
							double maxMs  = 500.0;
							double frac   = Math.Min(1.0, Math.Abs(latMs) / maxMs);
							int    barW   = (int)(lat_trackW / 2 * frac);
							Color  latCol = frac < 0.25 ? ColorSuccess : frac < 0.6 ? ColorWarning : ColorFailure;

							int barX = latMs >= 0 ? lat_centerX : lat_centerX - barW;
							using (var fb = new SolidBrush(latCol))
								g.FillRectangle(fb, barX, trackY, barW, trackH);
						}

						using (var tp = new Pen(ColorNeutralMid, 0.5f))
							g.DrawRectangle(tp, lat_trackX, trackY, lat_trackW, trackH);

						// Latency value
						string latStr = hasLat ? string.Format("{0:+0;-0;0} ms", latMs) : "\u2014";
						using (var vBrush = new SolidBrush(ColorNeutralDark))
						using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
							g.DrawString(latStr, valueFont, vBrush,
								new RectangleF(lat_trackX + lat_trackW + 6, cy, 60, rowH), sf);

						using (var capBr = new SolidBrush(ColorNeutralMid))
						using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Far })
							g.DrawString("LATENCY", captionFont, capBr,
								new RectangleF(lat_trackX, cy + 2, lat_trackW, (rowH - 14) / 2), sf);

						// Row divider
						g.DrawLine(divPen, 0, cy + rowH - 1, width, cy + rowH - 1);
					}
				}

					return ToPng(bmp);
					}
				}

				/// <summary>
				/// Renders a full-width per-axis summary banner (900x280 GDI) that sits above the
				/// detailed statistics table for that axis. Dark navy background; shows axis name,
				/// data quality status, applied correction, sample count, outlier rate, and
				/// confidence for instant at-a-glance assessment per axis.
				/// </summary>
				public static byte[] RenderAxisSummaryCard(VerificationReportModel model, VerificationAxisKind axis, int width = 900, int height = 280)
				{
					if (model == null) throw new ArgumentNullException(nameof(model));

					using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
					using (var g   = Graphics.FromImage(bmp))
					{
						g.SmoothingMode     = SmoothingMode.AntiAlias;
						g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

						// Dark navy gradient background
						using (var bgBr = new LinearGradientBrush(
							new Rectangle(0, 0, width, height),
							ColorPrimary, ColorSecondary, LinearGradientMode.Horizontal))
							g.FillRectangle(bgBr, 0, 0, width, height);

						// Energy Green left accent bar
						using (var accentBr = new SolidBrush(ColorAccent))
							g.FillRectangle(accentBr, 0, 0, 8, height);

						// Derive axis statistics
						AxisStatistics     refStat  = model.RefStats(axis);
						AxisStatistics     testStat = model.TestStats(axis);
						AxisStatistics     devStat  = model.DevStats(axis);
						string unit                 = model.Unit(axis);
						VerificationStatus vstatus  = VerificationAssessment.Classify(axis, refStat, testStat, devStat);

						// Correction
						double correction = model.RecommendedCorrection(axis);
						string corrStr    = (model.HasData && !double.IsNaN(correction))
							? string.Format(Ci, "{0:+0.000;-0.000;0.000} {1}", correction, unit)
							: "\u2014";

						// Status
						Color statusColor = vstatus == VerificationStatus.Good           ? ColorSuccess
										  : vstatus == VerificationStatus.Acceptable     ? ColorWarning
										  : vstatus == VerificationStatus.NeedsAttention ? ColorFailure
										  : ColorNeutralMid;
						string statusLabel = VerificationAssessment.StatusLabel(vstatus);
						string statusLine  = vstatus == VerificationStatus.Good       ? "\u2713 " + statusLabel.ToUpper()
										   : vstatus == VerificationStatus.Acceptable ? "\u25CF " + statusLabel.ToUpper()
										   : "\u26A0 " + statusLabel.ToUpper();

						// Supporting metrics
						double outlierPct   = devStat?.OutlierPercent ?? double.NaN;
						string outlierStr   = !double.IsNaN(outlierPct) && model.HasData
							? string.Format(Ci, "{0:0.0} %", outlierPct) : "\u2014";
						Color outlierColor  = double.IsNaN(outlierPct) ? ColorNeutralMid
							: outlierPct <= VerificationAssessment.OutlierAcceptablePercent ? ColorSuccess
							: outlierPct <= VerificationAssessment.OutlierAttentionPercent  ? ColorWarning
							: ColorFailure;
						string samplesStr   = (devStat?.SampleCount ?? 0) > 0
							? devStat.SampleCount.ToString("N0", Ci) : "\u2014";
						string reliability  = vstatus == VerificationStatus.Good       ? "HIGH"
										   : vstatus == VerificationStatus.Acceptable  ? "MEDIUM" : "REVIEW";
						Color reliabilityColor = vstatus == VerificationStatus.Good       ? ColorSuccess
											   : vstatus == VerificationStatus.Acceptable ? ColorWarning : ColorFailure;

						// ── Layout constants ───────────────────────────────────────────────
						const int lx    = 22;   // left content margin (after accent bar)
						const int sepY  = 190;  // y of horizontal separator
						const int metY  = 200;  // y where supporting-metric rows start

						// Three metric columns (roughly equal thirds of usable width 892)
						const int col1X = 22;
						const int col2X = 320;
						const int col3X = 620;

						using (var whiteBr   = new SolidBrush(ColorWhite))
							using (var mutedBr   = new SolidBrush(Color.FromArgb(155, 255, 255, 255)))
							using (var accentClr = new SolidBrush(ColorAccent))
							using (var statusBr  = new SolidBrush(statusColor))
							{
								using (var titleFont = new Font("Segoe UI", 17f, FontStyle.Bold))
								using (var capFont = new Font("Segoe UI", 8f, FontStyle.Bold))
								using (var heroFont = new Font("Segoe UI", 34f, FontStyle.Bold))
								using (var statusFont = new Font("Segoe UI", 10f, FontStyle.Bold))
								{
									// Advance by the full font height so values cannot collide with the next caption.
									float y = 12;
									g.DrawString(model.AxisTitle(axis).ToUpper(), titleFont, whiteBr, lx, y);
									y += titleFont.GetHeight(g) + 6;
									g.DrawString("CORRECTION", capFont, mutedBr, lx, y);
									y += capFont.GetHeight(g) + 6;
									g.DrawString(corrStr, heroFont, accentClr, lx, y);
									y += heroFont.GetHeight(g) + 10;
									g.DrawString("DATA QUALITY", capFont, mutedBr, lx, y);
									y += capFont.GetHeight(g) + 4;
									g.DrawString(statusLine, statusFont, statusBr, lx, y);
								}

								// ── Horizontal separator ────────────────────────────────────────
								using (var sepPen = new Pen(Color.FromArgb(40, 255, 255, 255), 1f))
									g.DrawLine(sepPen, lx, sepY, width - 16, sepY);

								// ── Supporting metrics (3 columns) ─────────────────────────────
								using (var labelFont     = new Font("Segoe UI", 7.5f, FontStyle.Bold))
								using (var valFont       = new Font("Segoe UI", 15f,  FontStyle.Bold))
								using (var outlierBr     = new SolidBrush(outlierColor))
								using (var reliabilityBr = new SolidBrush(reliabilityColor))
								{
									// Vertical sub-dividers between metric columns
									using (var vDiv = new Pen(Color.FromArgb(30, 255, 255, 255), 1f))
									{
										g.DrawLine(vDiv, col2X - 10, metY, col2X - 10, height - 12);
										g.DrawLine(vDiv, col3X - 10, metY, col3X - 10, height - 12);
									}

									float metricValueY = metY + labelFont.GetHeight(g) + 6;

									// SAMPLES
									g.DrawString("SAMPLES",  labelFont, mutedBr, col1X, metY);
									g.DrawString(samplesStr, valFont,   whiteBr, col1X, metricValueY);

									// OUTLIERS
									g.DrawString("OUTLIERS", labelFont, mutedBr,   col2X, metY);
									g.DrawString(outlierStr, valFont,   outlierBr, col2X, metricValueY);

									// RELIABILITY
									g.DrawString("RELIABILITY", labelFont, mutedBr,      col3X, metY);
									g.DrawString(reliability,   valFont,   reliabilityBr, col3X, metricValueY);
								}
							}

						return ToPng(bmp);
					}
				}

				/// <summary>
				/// Renders a Data Quality Dashboard panel: overall quality verdict, confidence
				/// score, and three progress bars (samples, duration, outliers vs. targets).
				/// Height 260 gives enough room for all three bars with clear target labels.
				/// </summary>
				public static byte[] RenderConfidencePanel(VerificationReportModel model, int width = 900, int height = 260)
				{
					if (model == null) throw new ArgumentNullException(nameof(model));

			using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
			using (var g   = Graphics.FromImage(bmp))
			{
				g.SmoothingMode     = SmoothingMode.AntiAlias;
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
				g.Clear(ColorNeutralLight);

				DrawSectionHeader(g, "DATA QUALITY DASHBOARD", 0, 0, width, 38);

				// ── Derive scores ─────────────────────────────────────────────────────
				double sampleScore = model.HasData
					? Math.Min(1.0, (double)model.SampleCount / VerificationAssessment.MinSamplesGood)
					: 0;

				double durationMin = 0;
				if (!string.IsNullOrWhiteSpace(model.Duration) && TimeSpan.TryParse(model.Duration, out TimeSpan ts))
					durationMin = ts.TotalMinutes;
				double durationScore = Math.Min(1.0, durationMin / VerificationAssessment.MinDurationRecommendedMinutes);

				double outlierPct   = model.WorstOutlierPercent;
				double outlierScore = double.IsNaN(outlierPct) || outlierPct <= 0
					? 1.0 : Math.Max(0, 1.0 - outlierPct / 10.0);

				double overallScore = (sampleScore * 0.4 + durationScore * 0.35 + outlierScore * 0.25) * 100.0;
				int    scoreInt     = model.HasData ? (int)Math.Round(overallScore) : 0;
				Color  scoreColor   = scoreInt >= 80 ? ColorSuccess : scoreInt >= 60 ? ColorWarning : ColorFailure;

				string qualityVerdict = !model.HasData ? "NO DATA"
					: scoreInt >= 80 ? "EXCELLENT"
					: scoreInt >= 60 ? "ACCEPTABLE"
					: "ATTENTION";

				// ── Left column: score card (width 220) ───────────────────────────────
				int scoreCardW = 220;
				int scoreCardY = 46;
				int scoreCardH = height - scoreCardY - 8;

				using (var bg = new SolidBrush(ColorWhite))
					g.FillRectangle(bg, 8, scoreCardY, scoreCardW, scoreCardH);
				using (var borderPen = new Pen(ColorDivider, 1f))
					g.DrawRectangle(borderPen, 8, scoreCardY, scoreCardW - 1, scoreCardH - 1);
				using (var accentBr = new SolidBrush(scoreColor))
					g.FillRectangle(accentBr, 8, scoreCardY, scoreCardW, 6);

				// Center the score and its unit as one group, keeping the digits distinct.
				using (var bigFont = new Font("Segoe UI", 52f, FontStyle.Bold))
				using (var sb      = new SolidBrush(StatusTextOnWhite(scoreColor)))
				using (var sf      = (StringFormat)StringFormat.GenericTypographic.Clone())
				{
					string scoreText = model.HasData ? scoreInt.ToString() : "\u2014";
					float scoreWidth = 0;
					for (int i = 0; i < scoreText.Length; i++)
					{
						scoreWidth += g.MeasureString(scoreText[i].ToString(), bigFont, PointF.Empty, sf).Width;
						if (i < scoreText.Length - 1) scoreWidth += 4;
					}

					float unitGap = model.HasData ? 8 : 0;
					float unitWidth = 0;
					using (var unitFont = new Font("Segoe UI", 16f, FontStyle.Regular))
					{
						if (model.HasData)
							unitWidth = g.MeasureString("/ 100", unitFont).Width;

						float scoreX = 8 + (scoreCardW - scoreWidth - unitGap - unitWidth) / 2;
						foreach (char character in scoreText)
						{
							string digit = character.ToString();
						g.DrawString(digit, bigFont, sb, scoreX, scoreCardY + 10, sf);
						scoreX += g.MeasureString(digit, bigFont, PointF.Empty, sf).Width + 4;
						}

						if (model.HasData)
					{
						using (var ub = new SolidBrush(ColorNeutralMid))
							g.DrawString("/ 100", unitFont, ub, scoreX + unitGap - 4, scoreCardY + 40);
					}
					}
				}

				// Center the caption below the score group with clear vertical separation.
				using (var capFont = new Font("Segoe UI", 8f, FontStyle.Bold))
				using (var capBr   = new SolidBrush(ColorNeutralMid))
				using (var capFormat = new StringFormat { Alignment = StringAlignment.Center })
					g.DrawString("CONFIDENCE SCORE", capFont, capBr,
						new RectangleF(8, scoreCardY + 100, scoreCardW, 16), capFormat);

				// Quality verdict badge â€” tinted per SES brand spec
				int badgeY = scoreCardY + scoreCardH - 42;
				DrawTintedBadge(g, 18, badgeY, scoreCardW - 20, 32, scoreColor, "DATA QUALITY:  " + qualityVerdict);

				// ── Right column: three progress bars ─────────────────────────────────
				int barsX  = scoreCardW + 20;
				int barsW  = width - barsX - 14;
				int barH   = 20;
				int rowH   = (height - 46 - 8) / 3;
				int bar1Y  = 46;

				var bars = new[]
				{
					(
						"SAMPLES",
						sampleScore,
						model.HasData ? model.SampleCount.ToString("N0", Ci) : "\u2014",
						string.Format(Ci, "{0:N0}  target", VerificationAssessment.MinSamplesGood),
						sampleScore >= 1.0 ? ColorSuccess : sampleScore >= 0.2 ? ColorWarning : ColorFailure
					),
					(
						"CAPTURE DURATION",
						durationScore,
						durationMin > 0 ? string.Format(Ci, "{0:F1} min", durationMin) : "\u2014",
						string.Format(Ci, "{0:F0} min  target", VerificationAssessment.MinDurationRecommendedMinutes),
						durationScore >= 1.0 ? ColorSuccess : durationScore >= 0.5 ? ColorWarning : ColorFailure
					),
					(
						"WORST OUTLIER RATE",
						outlierScore,
						double.IsNaN(outlierPct) || !model.HasData ? "\u2014" : string.Format(Ci, "{0:0.0}%", outlierPct),
						string.Format(Ci, "\u2264 {0:0}%  target", VerificationAssessment.OutlierAcceptablePercent),
						!model.HasData ? ColorNeutralMid
							: outlierPct <= VerificationAssessment.OutlierAcceptablePercent ? ColorSuccess
							: outlierPct <= VerificationAssessment.OutlierAttentionPercent ? ColorWarning : ColorFailure
					),
				};

				using (var labelFont  = new Font("Segoe UI", 8.5f, FontStyle.Bold))
				using (var valueFont  = new Font("Segoe UI", 18f, FontStyle.Bold))
				using (var targetFont = new Font("Segoe UI", 8f, FontStyle.Regular))
				using (var darkBr     = new SolidBrush(ColorNeutralDark))
				using (var mutedBr    = new SolidBrush(ColorNeutralMid))
				{
					for (int i = 0; i < bars.Length; i++)
					{
						var (bLabel, bFrac, bMeasured, bTarget, bColor) = bars[i];
						int rowY = bar1Y + i * rowH;

						// Row background (alternating)
						if (i % 2 == 0)
						{
							using (var altBr = new SolidBrush(ColorWhite))
								g.FillRectangle(altBr, barsX - 4, rowY, barsW + 4, rowH);
						}

						// Label
						g.DrawString(bLabel, labelFont, mutedBr, barsX, rowY + 6);

						// Large measured value
						g.DrawString(bMeasured, valueFont, new SolidBrush(bColor),
							new PointF(barsX, rowY + 22));

						// Progress track (fills the remaining width)
						int trackX = barsX + 120;
						int trackY2 = rowY + rowH / 2 + 2;
						int trackW  = barsW - 128;
						using (var trackBg = new SolidBrush(ColorDivider))
							g.FillRectangle(trackBg, trackX, trackY2, trackW, barH);
						using (var fillBr = new SolidBrush(bColor))
							g.FillRectangle(fillBr, trackX, trackY2, (int)(trackW * Math.Min(1.0, bFrac)), barH);
						using (var tp = new Pen(ColorNeutralMid, 0.5f))
							g.DrawRectangle(tp, trackX, trackY2, trackW, barH);

						// Target label inside/below the bar
						g.DrawString(bTarget, targetFont, mutedBr, trackX, trackY2 + barH + 2);
					}
				}

				return ToPng(bmp);
			}
		}

        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•
        // DRAWING HELPERS â€” design elements
        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•

        /// <summary>Navy section header bar with white upper-case label.</summary>
        private static void DrawSectionHeader(Graphics g, string text, int x, int y, int w, int h)
        {
            using (var bg = new SolidBrush(ColorPrimary))
                g.FillRectangle(bg, x, y, w, h);
            using (var accent = new SolidBrush(ColorAccent))
                g.FillRectangle(accent, x, y, 4, h);
            using (var font  = new Font("Segoe UI", 10f, FontStyle.Bold))
            using (var brush = new SolidBrush(ColorWhite))
            using (var sf    = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                g.DrawString(text, font, brush, new RectangleF(x + 12, y, w - 12, h), sf);
        }

        /// <summary>Light sub-header with teal left accent.</summary>
        private static void DrawSubHeader(Graphics g, string text, int x, int y, int w)
        {
            using (var bg = new SolidBrush(Color.FromArgb(0xE8, 0xEF, 0xF8)))
                g.FillRectangle(bg, x, y, w, 22);
            using (var accent = new SolidBrush(ColorAccent))
                g.FillRectangle(accent, x, y, 3, 22);
            using (var font  = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var brush = new SolidBrush(ColorSecondary))
            using (var sf    = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                g.DrawString(text, font, brush, new RectangleF(x + 8, y, w - 8, 22), sf);
        }

        /// <summary>Draws a KPI card with a colored left accent, icon, title, and value.</summary>
        private static void DrawKpiCard(Graphics g, int x, int y, int w, int h,
                                        string icon, string title, string value, Color accentColor, string badge)
        {
            // Card background + border
            using (var bg = new SolidBrush(ColorWhite))
                g.FillRectangle(bg, x, y, w, h);
            using (var border = new Pen(ColorDivider, 1f))
                g.DrawRectangle(border, x, y, w - 1, h - 1);

            // Left accent bar
            using (var accent = new SolidBrush(accentColor))
                g.FillRectangle(accent, x, y, 4, h);

            // Icon
            using (var iconFont  = new Font("Segoe UI Symbol", 16f, FontStyle.Bold))
            using (var iconBrush = new SolidBrush(accentColor))
                g.DrawString(icon, iconFont, iconBrush, x + 10, y + 8);

            // Title
            using (var titleFont  = new Font("Segoe UI", 7.5f, FontStyle.Regular))
            using (var titleBrush = new SolidBrush(ColorNeutralMid))
                g.DrawString(title, titleFont, titleBrush, x + 10, y + 30);

            // Value
            using (var valFont  = new Font("Segoe UI", 17f, FontStyle.Bold))
            using (var valBrush = new SolidBrush(ColorNeutralDark))
            using (var sf       = new StringFormat { LineAlignment = StringAlignment.Near })
                g.DrawString(value, valFont, valBrush, new RectangleF(x + 10, y + 44, w - 16, 32), sf);

            // Optional badge
            if (!string.IsNullOrEmpty(badge))
                DrawPillBadge(g, x + w - 62, y + 6, 56, 18, badge, accentColor);
        }

        /// <summary>
        /// Dashboard KPI card: top accent bar (5 px, full-width), large centered value,
        /// small label at bottom. Used for the 2x3 executive dashboard grid.
        /// </summary>
        private static void DrawDashboardCard(Graphics g, int x, int y, int w, int h,
                                              string value, string label, Color accentColor)
        {
            using (var bg = new SolidBrush(ColorWhite))
                g.FillRectangle(bg, x, y, w, h);
            using (var border = new Pen(ColorDivider, 1f))
                g.DrawRectangle(border, x, y, w - 1, h - 1);
            using (var accent = new SolidBrush(accentColor))
                g.FillRectangle(accent, x, y, w, 5);
            float fontSize = value.Length <= 4 ? 34f : value.Length <= 7 ? 28f : value.Length <= 11 ? 22f : 17f;
            using (var valFont  = new Font("Segoe UI", fontSize, FontStyle.Bold))
            using (var valBrush = new SolidBrush(ColorNeutralDark))
            using (var sf       = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(value, valFont, valBrush, new RectangleF(x, y + 6, w, h - 30), sf);
            using (var dot = new SolidBrush(accentColor))
                g.FillEllipse(dot, x + 10, y + h - 20, 8, 8);
            using (var lblFont  = new Font("Segoe UI", 7.5f, FontStyle.Regular))
            using (var lblBrush = new SolidBrush(ColorNeutralMid))
            using (var sf       = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(label, lblFont, lblBrush, new RectangleF(x + 20, y + h - 22, w - 24, 18), sf);
        }
        /// <summary>Per-axis KPI card with deviation value and RMS sub-value.</summary>
        private static void DrawAxisKpiCard(Graphics g, int x, int y, int w, int h,
                                            string axisLabel, string unit, string devValue,
                                            Color statusColor, AxisStatistics stats, double scale)
        {
            // Card + accent bar
            using (var bg = new SolidBrush(ColorWhite))
                g.FillRectangle(bg, x, y, w, h);
            using (var border = new Pen(ColorDivider, 1f))
                g.DrawRectangle(border, x, y, w - 1, h - 1);
            using (var accent = new SolidBrush(statusColor))
                g.FillRectangle(accent, x, y, 4, h);

            // Axis header
            using (var hFont  = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var hBrush = new SolidBrush(ColorSecondary))
                g.DrawString(axisLabel, hFont, hBrush, x + 10, y + 8);

            // Mean deviation (primary value) — use readable color on white card background
            using (var valFont  = new Font("Segoe UI", 18f, FontStyle.Bold))
            using (var valBrush = new SolidBrush(StatusTextOnWhite(statusColor)))
            using (var sf       = new StringFormat { LineAlignment = StringAlignment.Near })
                g.DrawString(devValue, valFont, valBrush, new RectangleF(x + 10, y + 26, w - 14, 30), sf);

            // RMS sub-value
            if (stats != null && !double.IsNaN(stats.Rms))
            {
                string rmsStr = $"RMS {stats.Rms:0.000} {unit}";
                using (var rmsFont  = new Font("Segoe UI", 7.5f, FontStyle.Regular))
                using (var rmsBrush = new SolidBrush(ColorNeutralMid))
                    g.DrawString(rmsStr, rmsFont, rmsBrush, x + 10, y + 57);
            }

            // Mini progress bar (deviation / scale)
            if (stats != null && !double.IsNaN(stats.Mean) && scale > 0)
            {
                double frac = Math.Min(1.0, Math.Abs(stats.Mean) / scale);
                int barX    = x + 10;
                int barY    = y + h - 18;
                int barW    = w - 20;
                int barH    = 8;

                using (var trackBrush = new SolidBrush(ColorNeutralLight))
                    g.FillRectangle(trackBrush, barX, barY, barW, barH);
                using (var fillBrush = new SolidBrush(statusColor))
                    g.FillRectangle(fillBrush, barX, barY, (int)(barW * frac), barH);
                using (var trackPen = new Pen(ColorDivider, 0.5f))
                    g.DrawRectangle(trackPen, barX, barY, barW, barH);
            }
        }

        /// <summary>Full-width bullet chart row for a single axis.</summary>
        private static void DrawBulletRow(Graphics g, int x, int y, int w, int h,
                                          string label, string unit, double value, double scale)
        {
            const int labelW  = 80;
            const int valueW  = 100;
            const int padding = 12;

            int trackX = x + labelW + padding;
            int trackW = w - labelW - valueW - padding * 2;
            int trackY = y + h / 2 - 7;
            int trackH = 14;

            // Row background (alternate shade handled by caller)
            using (var rowBg = new SolidBrush(Color.FromArgb(0xFA, 0xFB, 0xFD)))
                g.FillRectangle(rowBg, x, y, w, h);

            // Axis label
            using (var lFont  = new Font("Segoe UI", 9f, FontStyle.Bold))
            using (var lBrush = new SolidBrush(ColorNeutralDark))
            using (var sf     = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                g.DrawString(label, lFont, lBrush,
                    new RectangleF(x + 2, y, labelW - 4, h), sf);

            if (double.IsNaN(value) || scale <= 0)
            {
                using (var naFont  = new Font("Segoe UI", 8f, FontStyle.Regular))
                using (var naBrush = new SolidBrush(ColorNeutralMid))
                    g.DrawString("No data", naFont, naBrush, trackX + 4, y + h / 2 - 8);
                return;
            }

            double absValue = Math.Abs(value);
            double frac     = Math.Min(1.2, absValue / scale); // allow slight overshoot for visibility

            // Zone bands: 0-60% green, 60-80% amber, 80-100% red
            DrawZonedTrack(g, trackX, trackY, trackW, trackH);

            // Measure bar
            Color barColor = ZoneColor(frac);
            int   barW2    = Math.Max(3, (int)(trackW * Math.Min(frac, 1.0)));
            using (var barBrush = new SolidBrush(barColor))
                g.FillRectangle(barBrush, trackX, trackY, barW2, trackH);

            // Scale marker (= 100% threshold)
            using (var markerPen = new Pen(ColorPrimary, 2f))
                g.DrawLine(markerPen, trackX + trackW, trackY - 3, trackX + trackW, trackY + trackH + 3);

            // Value label
            string valStr = $"{value:+0.000;-0.000;0.000} {unit}";
            using (var vFont  = new Font("Consolas", 9f, FontStyle.Bold))
            using (var vBrush = new SolidBrush(barColor))
            using (var sf     = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                g.DrawString(valStr, vFont, vBrush,
                    new RectangleF(trackX + trackW + padding, y, valueW, h), sf);

            // Track border
            using (var borderPen = new Pen(ColorDivider, 0.8f))
                g.DrawRectangle(borderPen, trackX, trackY, trackW, trackH);

            // Divider line between rows
            using (var divPen = new Pen(ColorDivider, 0.5f))
                g.DrawLine(divPen, x, y + h - 1, x + w, y + h - 1);
        }

        /// <summary>Compact inline bullet row used inside the executive dashboard.</summary>
        private static void DrawInlineBulletRow(Graphics g, int x, int y, int w, int h,
                                                string label, string unit, double value, double scale)
        {
            const int labelW  = 60;
            const int valueW  = 120;
            const int padding = 8;

            int trackX = x + labelW + padding;
            int trackW = w - labelW - valueW - padding * 2;
            int trackY = y + h / 2 - 6;
            int trackH = 12;

            // Label
            using (var lFont  = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var lBrush = new SolidBrush(ColorNeutralDark))
            using (var sf     = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                g.DrawString(label, lFont, lBrush, new RectangleF(x, y, labelW - 2, h), sf);

            if (double.IsNaN(value) || scale <= 0)
            {
                using (var naFont  = new Font("Segoe UI", 7.5f, FontStyle.Regular))
                using (var naBrush = new SolidBrush(ColorNeutralMid))
                    g.DrawString("â€”", naFont, naBrush, trackX, y + h / 2 - 7);
                return;
            }

            double absValue = Math.Abs(value);
            double frac     = Math.Min(1.2, absValue / scale);

            DrawZonedTrack(g, trackX, trackY, trackW, trackH);

            int   barW  = Math.Max(2, (int)(trackW * Math.Min(frac, 1.0)));
            Color barCol = ZoneColor(frac);
            using (var barBrush = new SolidBrush(barCol))
                g.FillRectangle(barBrush, trackX, trackY, barW, trackH);

            using (var markerPen = new Pen(ColorPrimary, 2f))
                g.DrawLine(markerPen, trackX + trackW, trackY - 2, trackX + trackW, trackY + trackH + 2);

            string valStr = $"{value:+0.000;-0.000;0.000} {unit}";
            using (var vFont  = new Font("Consolas", 8.5f, FontStyle.Bold))
            using (var vBrush = new SolidBrush(barCol))
            using (var sf     = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                g.DrawString(valStr, vFont, vBrush,
                    new RectangleF(trackX + trackW + padding, y, valueW, h), sf);

            using (var borderPen = new Pen(ColorDivider, 0.6f))
                g.DrawRectangle(borderPen, trackX, trackY, trackW, trackH);
        }

        /// <summary>Draws green/amber/red zone background bands for a bullet track.</summary>
        private static void DrawZonedTrack(Graphics g, int x, int y, int w, int h)
        {
            // Green zone 0-60%
            using (var b = new SolidBrush(Color.FromArgb(0xE6, 0xF7, 0xEF)))
                g.FillRectangle(b, x, y, (int)(w * 0.60), h);
            // Amber zone 60-80%
            using (var b = new SolidBrush(Color.FromArgb(0xFD, 0xF5, 0xE0)))
                g.FillRectangle(b, x + (int)(w * 0.60), y, (int)(w * 0.20), h);
            // Red zone 80-100%
            using (var b = new SolidBrush(Color.FromArgb(0xFD, 0xEC, 0xEC)))
                g.FillRectangle(b, x + (int)(w * 0.80), y, w - (int)(w * 0.80), h);
        }

        /// <summary>Draws the overall-status badge on the cover banner.</summary>
        private static void DrawStatusBadge(Graphics g, VerificationReportModel model, int x, int y, int w, int h)
        {
            VerificationStatus status = OverallStatus(model);
            Color bg  = StatusBadgeColor(status);
            string lbl = StatusBadgeLabel(status);

            // Badge background (rounded rectangle approximated with filled rect + ellipses)
            using (var brush = new SolidBrush(bg))
                g.FillRectangle(brush, x, y, w, h);

            using (var outlinePen = new Pen(Color.FromArgb(60, 255, 255, 255), 1.5f))
                g.DrawRectangle(outlinePen, x, y, w - 1, h - 1);

            // Status icon + label — text color must contrast against the badge background
            using (var iconFont  = new Font("Segoe UI Symbol", 18f, FontStyle.Bold))
            using (var lblFont   = new Font("Segoe UI",        11f, FontStyle.Bold))
            using (var textBrush = new SolidBrush(ContrastText(bg)))
            using (var sfCtr     = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                string icon = status == VerificationStatus.Good || status == VerificationStatus.Acceptable
                    ? "\u2713"   // check mark
                    : status == VerificationStatus.NeedsAttention ? "\u26A0" : "\u2014";
                g.DrawString(icon, iconFont, textBrush, new RectangleF(x, y + 4, w, 30), sfCtr);
                g.DrawString(lbl,  lblFont,  textBrush, new RectangleF(x, y + 36, w, 40), sfCtr);
            }
        }

        // 
        // ORIGINAL BAR CHART RENDERER (retained + updated palette)
        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•

        private sealed class BarRow
        {
			public BarRow(string label, double value, string unit, Color color, string? legendLabel = null)
            {
                Label = label;
                Value = double.IsNaN(value) ? 0 : Math.Round(value, 3, MidpointRounding.AwayFromZero);
                Unit  = unit;
                Color = color;
				LegendLabel = legendLabel;
            }

            public string Label { get; }
            public double Value { get; }
            public string Unit  { get; }
            public Color  Color { get; }
			public string? LegendLabel { get; }
        }

        private static byte[] RenderHorizontalBars(VerificationReportModel model, string title, BarRow[] rows, int width, int height, bool signed)
        {
            using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            using (var g   = Graphics.FromImage(bmp))
            {
                g.SmoothingMode     = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(ColorBackground);

				using (var titleFont = new Font("Segoe UI", 13f, FontStyle.Bold))
				using (var labelFont = new Font("Segoe UI",  9.5f))
				using (var legendFont = new Font("Segoe UI", 8.5f, FontStyle.Bold))
				using (var valueFont = new Font("Segoe UI",  9.5f, FontStyle.Bold))
				using (var textBrush = new SolidBrush(ColorText))
				using (var valueBrush = new SolidBrush(ColorBlack))
				using (var axisPen   = new Pen(ColorAxis, 1.2f))
				using (var gridPen   = new Pen(ColorGrid, 1f))
                {
					const int titleStripHeight = 56;

                    // Title strip
                    using (var stripBrush = new SolidBrush(ColorNeutralLight))
						g.FillRectangle(stripBrush, 0, 0, width, titleStripHeight);
                    using (var accentBrush = new SolidBrush(ColorAccent))
						g.FillRectangle(accentBrush, 0, 0, 4, titleStripHeight);
                    g.DrawString(title, titleFont, textBrush, 12, 10);
					DrawHorizontalBarLegend(g, rows, legendFont, textBrush, width - 12, 36f);

                    const int marginLeft   = 160;
                    const int marginRight  = 100;
					const int marginTop    = 68;
                    const int marginBottom = 22;

                    var plot = new RectangleF(
                        marginLeft,
                        marginTop,
                        width - marginLeft - marginRight,
                        height - marginTop - marginBottom);

                    double maxAbs = 0;
                    foreach (var r in rows)
                        maxAbs = Math.Max(maxAbs, Math.Abs(r.Value));
                    double niceMax = HorizontalBarScale(model, maxAbs);

                    float zeroX     = signed ? plot.Left + plot.Width / 2f : plot.Left;
                    float fullWidth = signed ? plot.Width / 2f : plot.Width;

                    DrawGridlines(g, gridPen, axisPen, textBrush, labelFont, plot, zeroX, fullWidth, niceMax, signed);

                    float rowHeight = plot.Height / rows.Length;
                    float barHeight = Math.Min(26f, rowHeight * 0.55f);

                    for (int i = 0; i < rows.Length; i++)
                    {
                        BarRow r       = rows[i];
                        float  centerY = plot.Top + rowHeight * i + rowHeight / 2f;

                        // Alternating row shade
                        if (i % 2 == 1)
                        {
                            using (var rowBg = new SolidBrush(ColorNeutralLight))
                                g.FillRectangle(rowBg,
                                    plot.Left - marginLeft + marginLeft, centerY - rowHeight / 2f,
                                    plot.Width, rowHeight);
                        }

                        // Row label
                        var labelRect = new RectangleF(4, centerY - rowHeight / 2f, marginLeft - 10, rowHeight);
                        using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                            g.DrawString(r.Label, labelFont, textBrush, labelRect, sf);

                        float barLen = (float)(Math.Abs(r.Value) / niceMax) * fullWidth;
                        float barTop = centerY - barHeight / 2f;
                        float barX   = r.Value >= 0 ? zeroX : zeroX - barLen;

						if (r.Value != 0)
						{
							using (var shadowBrush = new SolidBrush(Color.FromArgb(30, ColorPrimary)))
								g.FillRectangle(shadowBrush, barX + 2, barTop + 2, Math.Max(1f, barLen), barHeight);

							using (var barBrush = new SolidBrush(r.Color))
								g.FillRectangle(barBrush, barX, barTop, Math.Max(1f, barLen), barHeight);
						}

						// Value label outside the bar with a consistent gap.
						string valueText = $"{FormatHorizontalBarNumber(r.Value, true)} {r.Unit}";
						var valueRect = GetHorizontalBarValueLabelBounds(
							g,
							valueFont,
							plot,
							zeroX,
							centerY,
							barX,
							barLen,
							r.Value,
							valueText);

						using (var sf = new StringFormat
                        {
							Alignment = StringAlignment.Near,
							LineAlignment = StringAlignment.Center
						})
						{
							g.DrawString(valueText, valueFont, valueBrush, valueRect, sf);
                        }
                    }
                }

                return ToPng(bmp);
            }
        }

		private static RectangleF GetHorizontalBarValueLabelBounds(
			Graphics g,
			Font valueFont,
			RectangleF plot,
			float zeroX,
			float centerY,
			float barX,
			float barLen,
			double value,
			string valueText)
		{
			const float gap = 8f;
			const float outerPadding = 4f;

			SizeF valueSize = g.MeasureString(valueText, valueFont, int.MaxValue, StringFormat.GenericTypographic);
			float labelWidth = Math.Max(1f, valueSize.Width + 2f);
			float labelHeight = Math.Max(valueSize.Height + 2f, 16f);
			float labelX;

			if (value >= 0)
			{
				float desiredRight = zeroX - gap;
				labelX = Math.Max(plot.Left + outerPadding, desiredRight - labelWidth);
			}
			else
			{
				float desiredLeft = zeroX + gap;
				labelX = Math.Min(desiredLeft, plot.Right - labelWidth - outerPadding);
			}

			float labelTop = centerY - labelHeight / 2f;

			return new RectangleF(labelX, labelTop, labelWidth, labelHeight);
		}

		private static void DrawHorizontalBarLegend(Graphics g, BarRow[] rows, Font font, Brush textBrush, float rightX, float centerY)
		{
			var legendRows = new List<BarRow>();

			foreach (BarRow row in rows)
			{
				if (string.IsNullOrWhiteSpace(row.LegendLabel))
					continue;

				bool exists = false;

				foreach (BarRow legendRow in legendRows)
				{
					if (string.Equals(legendRow.LegendLabel, row.LegendLabel, StringComparison.Ordinal))
					{
						exists = true;
						break;
					}
				}

				if (!exists)
					legendRows.Add(row);
			}

			if (legendRows.Count == 0)
				return;

			const float swatchSize = 10f;
			const float textGap = 5f;
			const float itemGap = 16f;
			float totalWidth = 0f;

			foreach (BarRow legendRow in legendRows)
			{
				string label = legendRow.LegendLabel!;
				SizeF labelSize = g.MeasureString(label, font, int.MaxValue, StringFormat.GenericTypographic);
				totalWidth += swatchSize + textGap + labelSize.Width + itemGap;
			}

			totalWidth -= itemGap;
			float x = Math.Max(12f, rightX - totalWidth);
			float swatchTop = centerY - swatchSize / 2f;

			foreach (BarRow legendRow in legendRows)
			{
				string label = legendRow.LegendLabel!;
				SizeF labelSize = g.MeasureString(label, font, int.MaxValue, StringFormat.GenericTypographic);

				using (var swatchBrush = new SolidBrush(legendRow.Color))
				using (var swatchPen = new Pen(Color.FromArgb(110, ColorBlack), 1f))
				{
					g.FillRectangle(swatchBrush, x, swatchTop, swatchSize, swatchSize);
					g.DrawRectangle(swatchPen, x, swatchTop, swatchSize, swatchSize);
				}

				x += swatchSize + textGap;
				g.DrawString(label, font, textBrush, x, centerY - labelSize.Height / 2f);
				x += labelSize.Width + itemGap;
			}
		}

        private static void DrawGridlines(Graphics g, Pen gridPen, Pen axisPen, Brush textBrush, Font font,
                                          RectangleF plot, float zeroX, float fullWidth, double niceMax, bool signed)
        {
            int ticks = (int)Math.Max(1, Math.Min(4, Math.Floor(niceMax / 0.001)));
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near })
            {
                for (int t = 0; t <= ticks; t++)
                {
                    double frac = (double)t / ticks;
                    float  dx   = (float)(frac * fullWidth);

                    if (signed)
                    {
                        DrawTick(g, gridPen, textBrush, font, sf, plot, zeroX + dx,  niceMax * frac);
                        if (t != 0)
                            DrawTick(g, gridPen, textBrush, font, sf, plot, zeroX - dx, -niceMax * frac);
                    }
                    else
                    {
                        DrawTick(g, gridPen, textBrush, font, sf, plot, plot.Left + dx, niceMax * frac);
                    }
                }
            }

            g.DrawLine(axisPen, zeroX, plot.Top, zeroX, plot.Bottom);
        }

        /// <summary>Shared chart bounds cover every axis reference scale and expand for larger measurements.</summary>
        internal static double HorizontalBarScale(VerificationReportModel model, double maxAbs)
        {
            double minimumScale = Math.Max(model.MagnitudeScale(VerificationAxisKind.Pitch),
                Math.Max(model.MagnitudeScale(VerificationAxisKind.Roll), model.MagnitudeScale(VerificationAxisKind.Heave)));
            return NiceCeiling(Math.Max(minimumScale, maxAbs));
        }

        internal static string FormatHorizontalBarNumber(double value, bool signed)
        {
            double rounded = Math.Round(value, 3, MidpointRounding.AwayFromZero);
            if (rounded == 0) rounded = 0;
            return rounded.ToString(signed ? "+0.000;-0.000;0.000" : "0.###", Ci);
        }

        private static void DrawTick(Graphics g, Pen gridPen, Brush textBrush, Font font, StringFormat sf,
                                     RectangleF plot, float x, double value)
        {
            g.DrawLine(gridPen, x, plot.Top, x, plot.Bottom);
            string txt = FormatHorizontalBarNumber(value, false);
            g.DrawString(txt, font, textBrush, new RectangleF(x - 36, plot.Bottom + 2, 72, 16), sf);
        }

        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•
        // LOGIC HELPERS
        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•

        private static VerificationStatus OverallStatus(VerificationReportModel model)
        {
            if (!model.HasData)
                return VerificationStatus.Unknown;

            bool samplesOk  = model.SampleCount >= VerificationAssessment.MinSamplesAcceptable;
            bool samplesGood = model.SampleCount >= VerificationAssessment.MinSamplesGood;

            double outlier = model.WorstOutlierPercent;
            bool outlierOk   = double.IsNaN(outlier) || outlier <= VerificationAssessment.OutlierAttentionPercent;
            bool outlierGood = double.IsNaN(outlier) || outlier <= VerificationAssessment.OutlierAcceptablePercent;

            if (samplesGood && outlierGood)  return VerificationStatus.Good;
            if (samplesOk   && outlierOk)    return VerificationStatus.Acceptable;
            return VerificationStatus.NeedsAttention;
        }

        private static Color StatusBadgeColor(VerificationStatus status)
        {
            switch (status)
            {
                case VerificationStatus.Good:           return ColorSuccess;
                case VerificationStatus.Acceptable:     return ColorWarning;
                case VerificationStatus.NeedsAttention: return ColorFailure;
                default:                                return ColorNeutralMid;
            }
        }

        private static string StatusBadgeLabel(VerificationStatus status)
        {
            switch (status)
            {
                case VerificationStatus.Good:           return "VERIFIED";
                case VerificationStatus.Acceptable:     return "ACCEPTABLE";
                case VerificationStatus.NeedsAttention: return "REVIEW";
                default:                                return "NO DATA";
            }
        }

        private static string DataQualityLabel(VerificationReportModel model)
        {
            if (!model.HasData) return "No Data";
            return VerificationAssessment.StatusLabel(OverallStatus(model));
        }

        private static Color DataQualityColor(VerificationReportModel model)
        {
            if (!model.HasData) return ColorNeutralMid;
            return StatusBadgeColor(OverallStatus(model));
        }

        private static Color SamplesColor(int samples)
        {
            if (samples >= VerificationAssessment.MinSamplesGood)       return ColorSuccess;
            if (samples >= VerificationAssessment.MinSamplesAcceptable)  return ColorWarning;
            return ColorFailure;
        }

        private static Color AxisStatusColor(VerificationAxisKind axis, AxisStatistics dev)
        {
            if (dev == null || dev.SampleCount == 0 || double.IsNaN(dev.Mean))
                return ColorNeutralMid;
            double scale = axis == VerificationAxisKind.Heave ? 0.5 : 1.0;
            double frac  = Math.Abs(dev.Mean) / scale;
            return ZoneColor(frac);
        }

        private static Color ZoneColor(double frac)
        {
            if (frac < 0.60) return ColorSuccess;
            if (frac < 0.80) return ColorWarning;
            return ColorFailure;
        }

        private static double MaxDeviation(VerificationReportModel model)
        {
            double max = double.NaN;
            foreach (double v in new[]
            {
                model.DevPitch?.Mean  ?? double.NaN,
                model.DevRoll?.Mean   ?? double.NaN,
                model.DevHeave?.Mean  ?? double.NaN,
            })
            {
                if (double.IsNaN(v)) continue;
                double abs = Math.Abs(v);
                max = double.IsNaN(max) ? abs : Math.Max(max, abs);
            }
            return max;
        }

        private static string TruncateStr(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= maxLen ? s : s[..maxLen] + "â€¦";
        }

        private static double NiceCeiling(double value)
        {
            if (value <= 0) return 1;
            double exp      = Math.Floor(Math.Log10(value));
            double pow      = Math.Pow(10, exp);
            double frac     = value / pow;
            double niceFrac = frac <= 1 ? 1 : frac <= 2 ? 2 : frac <= 5 ? 5 : 10;
            return niceFrac * pow;
        }

        private static byte[] ToPng(Bitmap bmp)
        {
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Returns white or Dark Blue Grey text for maximum contrast against <paramref name="bg"/>.
        /// Energy Green (#3DE6A9) and other light brand colors require dark text for accessibility.
        /// </summary>
        private static Color ContrastText(Color bg)
        {
            double luma = (bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114) / 255.0;
            return luma > 0.45 ? ColorSecondary : ColorWhite;
        }

        /// <summary>
        /// Returns a readable version of a status color for text drawn on white or light-grey
        /// card backgrounds. Energy Green and Amber are too light on white; they are replaced
        /// with the dark brand color to meet minimum contrast requirements.
        /// </summary>
        private static Color StatusTextOnWhite(Color statusColor)
        {
            double luma = (statusColor.R * 0.299 + statusColor.G * 0.587 + statusColor.B * 0.114) / 255.0;
            return luma > 0.45 ? ColorSecondary : statusColor;
        }
    }
}
