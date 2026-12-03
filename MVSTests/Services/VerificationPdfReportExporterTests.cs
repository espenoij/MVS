using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MVS;
using MVS.Models;
using MVS.Services;
using MVS.Services.Reporting;
using MVSTests.TestInfrastructure;
using PdfSharp.Pdf;

namespace MVSTests.Services
{
    /// <summary>
    /// Tests for the verification reporting layer: the report model accessors,
    /// deterministic chart bitmaps, and the PDFsharp PDF export.
    /// PDF/chart building touches WPF/GDI+ objects, so those tests run on an
    /// STA thread via <see cref="StaTestHelper"/>.
    /// </summary>
    [TestClass]
    public class VerificationPdfReportExporterTests
    {
        private static VerificationReportModel SampleModel(bool withData = true)
        {
            var model = new VerificationReportModel
            {
                ProjectName = "Test Vessel",
                Comments = "Sea trial off Bergen.",
                InputSetup = "Reference + Vessel MRU",
                StartTime = "2025-01-01 08:00:00",
                EndTime = "2025-01-01 09:00:00",
                Duration = "01:00:00",
                HasCorrectionApplied = true,
                CorrectionAppliedAt = "2025-01-01 09:05:00",
                RecommendedCorrectionPitch = 0.42,
                RecommendedCorrectionRoll = -0.15,
                RecommendedCorrectionHeave = 0.03,
                AppliedCorrectionPitch = 0.42,
                AppliedCorrectionRoll = -0.15,
                AppliedCorrectionHeave = 0.03,
                Metadata = new MruReportMetadata
                {
                    TestObjective = "Verify vessel MRU against calibrated reference.",
                    DutManufacturer = "Acme",
                    DutModel = "MRU-100",
                    ReferenceManufacturer = "Ref Co",
                    ReferenceModel = "GoldStd-9",
                    ReferenceCalibrationDate = new DateTime(2024, 12, 1),
                    SampleRateHz = 10.0,
                    AcceptanceCriteriaDiscussion = "Data quality was good throughout the capture window.",
                    Observations = "Calm conditions throughout.",
                },
                PitchPair = new PairedSeriesStatistics { SampleCount = 400, Correlation = 0.98, EstimatedLatencySeconds = 0.10 },
                RollPair = new PairedSeriesStatistics { SampleCount = 400, Correlation = 0.95, EstimatedLatencySeconds = 0.0 },
                HeavePair = new PairedSeriesStatistics { SampleCount = 400, Correlation = 0.90, EstimatedLatencySeconds = -0.05 },
            };

            if (withData)
            {
                model.RefPitch = Stat(400, 1.0, 0.2);
                model.TestPitch = Stat(400, 1.4, 0.25);
                model.DevPitch = Stat(400, 0.42, 0.1);
                model.RefRoll = Stat(400, 0.5, 0.2);
                model.TestRoll = Stat(400, 0.35, 0.22);
                model.DevRoll = Stat(400, -0.15, 0.09);
                model.RefHeave = Stat(400, 0.10, 0.05);
                model.TestHeave = Stat(400, 0.13, 0.06);
                model.DevHeave = Stat(400, 0.03, 0.02);
            }

            return model;
        }

        private static AxisStatistics Stat(int count, double mean, double std)
        {
            return new AxisStatistics
            {
                SampleCount = count,
                Mean = mean,
                StdDev = std,
                Min = mean - std,
                Max = mean + std,
                Rms = Math.Abs(mean),
                OutlierPercent = 1.0,
            };
        }

        // ── Model ──

        [TestMethod]
        public void Model_PerAxisAccessors_MapToCorrectAxis()
        {
            var model = SampleModel();

            Assert.AreEqual(model.DevPitch, model.DevStats(VerificationAxisKind.Pitch));
            Assert.AreEqual(model.DevRoll, model.DevStats(VerificationAxisKind.Roll));
            Assert.AreEqual(model.DevHeave, model.DevStats(VerificationAxisKind.Heave));

            Assert.AreEqual(model.RefPitch, model.RefStats(VerificationAxisKind.Pitch));
            Assert.AreEqual(model.TestHeave, model.TestStats(VerificationAxisKind.Heave));

            Assert.AreEqual(0.42, model.RecommendedCorrection(VerificationAxisKind.Pitch), 1e-9);
            Assert.AreEqual(-0.15, model.AppliedCorrection(VerificationAxisKind.Roll), 1e-9);
        }

        [TestMethod]
        public void Model_PairStats_MapToCorrectAxis()
        {
            var model = SampleModel();

            Assert.AreEqual(model.PitchPair, model.PairStats(VerificationAxisKind.Pitch));
            Assert.AreEqual(model.RollPair, model.PairStats(VerificationAxisKind.Roll));
            Assert.AreEqual(model.HeavePair, model.PairStats(VerificationAxisKind.Heave));
        }

        [TestMethod]
        public void Model_AcceptanceThreshold_AlwaysReturnsNull()
        {
            // Per-axis deviation thresholds are no longer user-configured.
            var model = SampleModel();
            Assert.IsNull(model.AcceptanceThreshold(VerificationAxisKind.Pitch));
            Assert.IsNull(model.AcceptanceThreshold(VerificationAxisKind.Roll));
            Assert.IsNull(model.AcceptanceThreshold(VerificationAxisKind.Heave));
        }

        [TestMethod]
        public void Model_Compliance_AlwaysNotAssessed()
        {
            // Compliance is NotAssessed for all axes because no per-axis thresholds are configured.
            var model = SampleModel();
            Assert.AreEqual(ComplianceResult.NotAssessed, model.Compliance(VerificationAxisKind.Pitch));
            Assert.AreEqual(ComplianceResult.NotAssessed, model.Compliance(VerificationAxisKind.Roll));
            Assert.AreEqual(ComplianceResult.NotAssessed, model.Compliance(VerificationAxisKind.Heave));
        }

        [TestMethod]
        public void Model_Units_AreDegreesForAnglesMetresForHeave()
        {
            var model = SampleModel();

            Assert.AreEqual("\u00B0", model.Unit(VerificationAxisKind.Pitch));
            Assert.AreEqual("\u00B0", model.Unit(VerificationAxisKind.Roll));
            Assert.AreEqual("m", model.Unit(VerificationAxisKind.Heave));
        }

        [TestMethod]
        public void Model_HasData_ReflectsSampleCount()
        {
            Assert.IsTrue(SampleModel(withData: true).HasData);
            Assert.IsFalse(SampleModel(withData: false).HasData);
        }

        // ── Charts ──

        [TestMethod]
        [DataRow(0.0, 1.0)]
        [DataRow(0.001, 1.0)]
        [DataRow(0.5, 1.0)]
        [DataRow(1.0, 1.0)]
        [DataRow(1.001, 2.0)]
        [DataRow(2.5, 5.0)]
        public void ChartRenderer_BarScale_CoversReferenceLimitsAndLargerMeasurements(double maximum, double expected)
        {
            var model = SampleModel();

            double scale = ReportChartRenderer.HorizontalBarScale(model, maximum);

            Assert.AreEqual(expected, scale);
            Assert.IsTrue(scale >= model.MagnitudeScale(VerificationAxisKind.Pitch));
            Assert.IsTrue(scale >= model.MagnitudeScale(VerificationAxisKind.Roll));
            Assert.IsTrue(scale >= model.MagnitudeScale(VerificationAxisKind.Heave));
            Assert.IsTrue(scale >= maximum);
        }

        [TestMethod]
        [DataRow(0.000373, true, "0.000")]
        [DataRow(0.000495, true, "0.000")]
        [DataRow(-0.000495, true, "0.000")]
        [DataRow(0.0005, true, "+0.001")]
        [DataRow(-0.0005, true, "-0.001")]
        [DataRow(-0.001385, true, "-0.001")]
        [DataRow(0.0, true, "0.000")]
        [DataRow(0.42, true, "+0.420")]
        [DataRow(-0.15, true, "-0.150")]
        [DataRow(0.0005, false, "0.001")]
        [DataRow(0.001, false, "0.001")]
        [DataRow(0.0015, false, "0.002")]
        [DataRow(0.002, false, "0.002")]
        public void ChartRenderer_BarNumberFormatting_LimitsValuesToThreeDecimals(
            double value, bool signed, string expected)
        {
            string localizedExpected = expected.Replace(".",
                System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator);

            Assert.AreEqual(localizedExpected, ReportChartRenderer.FormatHorizontalBarNumber(value, signed));
        }

        [TestMethod]
        public void ChartRenderer_DeviationBars_MatchThreeDecimalValues()
        {
            StaTestHelper.Run(() =>
            {
                var actual = SampleModel();
                actual.DevPitch = Stat(400, 0.000373, 0.1);
                actual.DevRoll = Stat(400, -0.000495, 0.1);
                actual.DevHeave = Stat(400, -0.001385, 0.1);

                var rounded = SampleModel();
                rounded.DevPitch = Stat(400, 0, 0.1);
                rounded.DevRoll = Stat(400, 0, 0.1);
                rounded.DevHeave = Stat(400, -0.001, 0.1);

                CollectionAssert.AreEqual(
                    ReportChartRenderer.RenderDeviationChart(rounded),
                    ReportChartRenderer.RenderDeviationChart(actual));
            });
        }

        [TestMethod]
        [DataRow(VerificationAxisKind.Pitch)]
        [DataRow(VerificationAxisKind.Roll)]
        [DataRow(VerificationAxisKind.Heave)]
        public void ChartRenderer_AxisSummary_HasSeparatedTextLines(VerificationAxisKind axis)
        {
            StaTestHelper.Run(() =>
            {
                byte[] png = ReportChartRenderer.RenderAxisSummaryCard(SampleModel(), axis);
                using var stream = new MemoryStream(png);
                using var bitmap = new System.Drawing.Bitmap(stream);

                int CountTextBands(int top, int bottom)
                {
                    int bands = 0;
                    int blankRows = 4;
                    for (int y = top; y < bottom; y++)
                    {
                        bool hasText = false;
                        for (int x = 22; x < bitmap.Width - 16; x++)
                        {
                            var pixel = bitmap.GetPixel(x, y);
                            if (pixel.R > 120 || pixel.G > 140 || pixel.B > 160)
                            {
                                hasText = true;
                                break;
                            }
                        }

                        if (hasText)
                        {
                            if (blankRows >= 4) bands++;
                            blankRows = 0;
                        }
                        else
                        {
                            blankRows++;
                        }
                    }
                    return bands;
                }

                Assert.AreEqual(5, CountTextBands(0, 189),
                    "Title, correction caption, value, quality caption and status need separate lines with at least four blank pixel rows.");
                Assert.AreEqual(2, CountTextBands(200, 268),
                    "Metric captions and values need separate lines with at least four blank pixel rows.");
            });
        }

        [TestMethod]
        public void ChartRenderer_ProducesValidPngBytes()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel();
                byte[] deviation = ReportChartRenderer.RenderDeviationChart(model);
                byte[] means     = ReportChartRenderer.RenderMeansChart(model);

                AssertIsPng(deviation);
                AssertIsPng(means);
            });
        }

        [TestMethod]
        public void ChartRenderer_CoverBanner_ProducesValidPng()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel();
                byte[] png = ReportChartRenderer.RenderCoverBanner(model);
                AssertIsPng(png);
            });
        }

        [TestMethod]
        public void ChartRenderer_CoverBanner_WithoutData_ProducesValidPng()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel(withData: false);
                byte[] png = ReportChartRenderer.RenderCoverBanner(model);
                AssertIsPng(png);
            });
        }

        [TestMethod]
        public void ChartRenderer_ExecutiveDashboard_ProducesValidPng()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel();
                byte[] png = ReportChartRenderer.RenderExecutiveDashboard(model);
                AssertIsPng(png);
            });
        }

        [TestMethod]
        public void ChartRenderer_ExecutiveDashboard_WithoutData_ProducesValidPng()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel(withData: false);
                byte[] png = ReportChartRenderer.RenderExecutiveDashboard(model);
                AssertIsPng(png);
            });
        }

        [TestMethod]
        public void ChartRenderer_BulletChartsPanel_ProducesValidPng()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel();
                byte[] png = ReportChartRenderer.RenderBulletChartsPanel(model);
                AssertIsPng(png);
            });
        }

        [TestMethod]
        public void ChartRenderer_BulletChartsPanel_WithoutData_ProducesValidPng()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel(withData: false);
                byte[] png = ReportChartRenderer.RenderBulletChartsPanel(model);
                AssertIsPng(png);
            });
        }

        // ── PDF ──

        [TestMethod]
        public void Build_WithData_ProducesAtLeastOnePage()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel();
                model.CoverBannerPng          = ReportChartRenderer.RenderCoverBanner(model);
                model.ExecutiveDashboardPng   = ReportChartRenderer.RenderExecutiveDashboard(model);
                model.SessionOverviewPng      = ReportChartRenderer.RenderSessionOverviewPanel(model);
                model.BulletChartsPng         = ReportChartRenderer.RenderBulletChartsPanel(model);
                model.CorrectionCardsPng      = ReportChartRenderer.RenderCorrectionCards(model);
                model.CorrelationBarsPng      = ReportChartRenderer.RenderCorrelationBars(model);
                model.ConfidencePanelPng      = ReportChartRenderer.RenderConfidencePanel(model);
                model.ComplianceScorecardsPng    = ReportChartRenderer.RenderComplianceScorecards(model);
                model.ComplianceSummaryBannerPng = ReportChartRenderer.RenderComplianceSummaryBanner(model);
                model.DeviationChartPng       = ReportChartRenderer.RenderDeviationChart(model);
                model.MeansChartPng           = ReportChartRenderer.RenderMeansChart(model);

                var document = VerificationPdfReportExporter.Build(model);

                Assert.IsNotNull(document);
                Assert.IsTrue(document.Pages.Count >= 12,
                    "Expected the report to include its cover, contents and verification sections.");
            });
        }

        [TestMethod]
        public void Export_WritesPdfSignatureToStream()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel();

                using (var ms = new MemoryStream())
                {
                    VerificationPdfReportExporter.Export(ms, model);
                    byte[] bytes = ms.ToArray();

                    Assert.IsTrue(bytes.Length > 0, "PDF stream should not be empty.");
                    // Every PDF file starts with the "%PDF" magic number.
                    Assert.AreEqual((byte)'%', bytes[0]);
                    Assert.AreEqual((byte)'P', bytes[1]);
                    Assert.AreEqual((byte)'D', bytes[2]);
                    Assert.AreEqual((byte)'F', bytes[3]);
                }
            });
        }

        [TestMethod]
        public void Export_WithoutData_StillProducesValidPdf()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel(withData: false);

                using (var ms = new MemoryStream())
                {
                    VerificationPdfReportExporter.Export(ms, model);
                    Assert.IsTrue(ms.Length > 0, "Empty-data report should still export a PDF.");
                }
            });
        }

        [TestMethod]
        public void Build_WithLongAppendixNotes_PaginatesTheReport()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel(withData: false);
                model.Metadata.AppendixNotes = new string('A', 5000);
                using (var document = VerificationPdfReportExporter.Build(model))
                {
                    Assert.IsTrue(document.Pages.Count > 15,
                        "A long appendix should flow onto additional pages without truncating the report.");
                }
            });
        }

        [TestMethod]
        [DataRow(45)]
        [DataRow(46)]
        public void DrawKeyValues_NearPageBottom_KeepsLabelWithFirstValueLine(int precedingLines)
        {
            StaTestHelper.Run(() =>
            {
                using var document = new PdfDocument();
                using var canvas = new VerificationPdfReportExporter.ReportCanvas(document);
                canvas.StartPage();
                canvas.DrawParagraph(string.Join("\n", Enumerable.Repeat("Filler", precedingLines)), 10);

                canvas.DrawKeyValues(new[]
                {
                    new KeyValuePair<string, string>("Equipment", "Reference MRU")
                });

                canvas.Complete();
                Assert.AreEqual(2, document.Pages.Count);
                Assert.AreEqual(126.5, canvas.Y, 0.01,
                    "The label and first value line must both be drawn on the new page.");
                Assert.IsFalse(PageContent(document, 0).Contains("(Equipment) Tj"));
                StringAssert.Contains(PageContent(document, 1), "(Equipment) Tj");
                StringAssert.Contains(PageContent(document, 1), "(Reference MRU) Tj");
            });
        }

        [TestMethod]
        public void DrawSubheadingAndImage_NearPageBottom_KeepsHeadingWithImage()
        {
            StaTestHelper.Run(() =>
            {
                var model = SampleModel();
                byte[] summary = ReportChartRenderer.RenderAxisSummaryCard(
                    model, VerificationAxisKind.Pitch);

                using var document = new PdfDocument();
                using var canvas = new VerificationPdfReportExporter.ReportCanvas(document);
                canvas.StartPage();
                canvas.DrawParagraph(string.Join("\n", Enumerable.Repeat("Filler", 32)), 10.5);

                canvas.DrawSubheadingAndImage(
                    "PITCH", summary, VerificationPdfReportExporter.ReportCanvas.ContentWidth, 170);

                canvas.Complete();
                Assert.AreEqual(2, document.Pages.Count);
                Assert.IsFalse(PageContent(document, 0).Contains("(PITCH) Tj"),
                    "The heading should move with its summary image to the next page.");
                StringAssert.Contains(PageContent(document, 1), "(PITCH) Tj");
                Assert.IsTrue(canvas.Y > 250,
                    "The summary image should be drawn beneath the heading on the new page.");
            });
        }

        [TestMethod]
        public void DrawKeyValues_LongMetadata_PreservesAllLinesAcrossPages()
        {
            StaTestHelper.Run(() =>
            {
                using var document = new PdfDocument();
                using var canvas = new VerificationPdfReportExporter.ReportCanvas(document);
                canvas.StartPage();
                canvas.DrawParagraph(string.Join("\n", Enumerable.Repeat("Filler", 45)), 10);

                canvas.DrawKeyValues(new[]
                {
                    new KeyValuePair<string, string>("Installation",
                        string.Join("\n", Enumerable.Range(0, 100).Select(i => $"Metadata {i:D3}"))),
                    new KeyValuePair<string, string>("Next field", "Next value")
                });

                canvas.Complete();
                Assert.AreEqual(4, document.Pages.Count);
                Assert.AreEqual(264.0, canvas.Y, 0.01,
                    "All 100 metadata lines and the following label/value must be laid out.");
                string firstValuePage = PageContent(document, 1);
                StringAssert.Contains(firstValuePage, "(Installation) Tj");
                StringAssert.Contains(firstValuePage, "(Metadata 000) Tj");
                string allPages = string.Concat(Enumerable.Range(0, document.Pages.Count)
                    .Select(i => PageContent(document, i)));
                for (int i = 0; i < 100; i++)
                    StringAssert.Contains(allPages, $"(Metadata {i:D3}) Tj");
                StringAssert.Contains(PageContent(document, 3), "(Next field) Tj");
                StringAssert.Contains(PageContent(document, 3), "(Next value) Tj");
            });
        }

        private static string PageContent(PdfDocument document, int pageIndex) =>
            Encoding.Latin1.GetString(document.Pages[pageIndex].Contents.CreateSingleContent().Stream.UnfilteredValue);

        private static void AssertIsPng(byte[] bytes)
        {
            Assert.IsNotNull(bytes);
            Assert.IsTrue(bytes.Length > 8, "PNG output should not be empty.");
            // PNG signature: 89 50 4E 47 0D 0A 1A 0A
            Assert.AreEqual(0x89, bytes[0]);
            Assert.AreEqual(0x50, bytes[1]);
            Assert.AreEqual(0x4E, bytes[2]);
            Assert.AreEqual(0x47, bytes[3]);
        }
    }
}
