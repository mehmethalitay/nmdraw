using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.IO;
using NMDRAW.Tools;
using SkiaSharp;
using SkiaSharp.Views.Desktop;

namespace NMDRAW.UI
{
    public partial class ImageImportDialog : Window
    {
        private readonly SharedImageResource _resource;
        private readonly bool _isUiReady;
        private VectorizeResult _latestVectorResult;

        public List<CadEntity> ProducedEntities { get; } = new List<CadEntity>();
        public bool WasSavedDirectlyToDxf { get; private set; }
        public string DirectSavedDxfPath { get; private set; }

        public ImageImportDialog(SharedImageResource resource, bool defaultVectorizeMode = true, double initialWidthMm = 200.0)
        {
            _resource = resource ?? throw new ArgumentNullException(nameof(resource));
            InitializeComponent();

            SKBitmap bmp = _resource.GetBitmap();
            int pw = bmp != null ? bmp.Width : _resource.PixelWidth;
            int ph = bmp != null ? bmp.Height : _resource.PixelHeight;
            TxtImageDimensionsInfo.Text = string.Format(CultureInfo.InvariantCulture, "({0} × {1} px)", pw, ph);

            TxtTargetWidthMm.Text = Math.Max(1.0, initialWidthMm).ToString("0.##", CultureInfo.InvariantCulture);
            RbModeVectorize.IsChecked = defaultVectorizeMode;
            RbModeUnderlay.IsChecked = !defaultVectorizeMode;

            _isUiReady = true;
            UpdateUiVisibility();
            RecomputePreview();
        }

        private double GetTargetWidthMm()
        {
            if (CommandInputParser.TryParseDouble(TxtTargetWidthMm?.Text, out double w) && w >= 0.5 && w <= 100000.0)
                return w;
            return 200.0;
        }

        private double GetTargetHeightMm(double widthMm)
        {
            int pw = Math.Max(1, _resource.PixelWidth);
            int ph = Math.Max(1, _resource.PixelHeight);
            return widthMm * ((double)ph / pw);
        }

        private void UpdateUiVisibility()
        {
            if (!_isUiReady) return;
            bool isVec = RbModeVectorize.IsChecked == true;
            PanelVectorSettings.IsEnabled = isVec;
            PanelVectorSettings.Opacity = isVec ? 1.0 : 0.45;
            BtnExportDirectDxf.Visibility = isVec ? Visibility.Visible : Visibility.Collapsed;
            SldThreshold.IsEnabled = isVec && ChkAutoThreshold.IsChecked != true;

            double wMm = GetTargetWidthMm();
            double hMm = GetTargetHeightMm(wMm);
            TxtComputedHeightMm.Text = string.Format(CultureInfo.InvariantCulture, "{0:F2} mm", hMm);
        }

        private void RecomputePreview()
        {
            if (!_isUiReady) return;

            UpdateUiVisibility();
            double wMm = GetTargetWidthMm();
            double hMm = GetTargetHeightMm(wMm);

            if (RbModeVectorize.IsChecked == true)
            {
                var preset = VectorizeDetailPreset.BalancedExact;
                if (CmbDetailPreset.SelectedIndex == 0) preset = VectorizeDetailPreset.CleanMinimal;
                else if (CmbDetailPreset.SelectedIndex == 2) preset = VectorizeDetailPreset.HighDetail;

                var opts = new VectorizeOptions
                {
                    Threshold = ChkAutoThreshold.IsChecked == true ? 0 : (int)Math.Round(SldThreshold.Value),
                    InvertPolarity = ChkInvert.IsChecked == true,
                    TargetWidthMm = wMm,
                    OriginWorld = Point2D.Zero,
                    DetailPreset = preset
                };

                _latestVectorResult = RasterToVectorService.VectorizeBitmap(_resource.GetBitmap(), opts);
                if (ChkAutoThreshold.IsChecked == true && _latestVectorResult != null)
                {
                    TxtThresholdVal.Text = _latestVectorResult.UsedThreshold.ToString(CultureInfo.InvariantCulture);
                }

                int entCount = _latestVectorResult != null ? _latestVectorResult.Entities.Count : 0;
                int circCount = _latestVectorResult != null ? _latestVectorResult.DetectedCircleCount : 0;
                int segCount = _latestVectorResult != null ? _latestVectorResult.TotalSegmentCount : 0;
                TxtPreviewStats.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Vektör Önizleme: {0} kontur ({1} tam çember, toplam {2} yay/doğru segmenti)",
                    entCount,
                    circCount,
                    segCount);
            }
            else
            {
                _latestVectorResult = null;
                TxtPreviewStats.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Altlık Görsel: {0:F1} × {1:F1} mm | Saydamlık: %{2:F0} (Üzerinden çizime hazır)",
                    wMm,
                    hMm,
                    SldOpacity.Value);
            }

            PreviewCanvas?.InvalidateVisual();
        }

        private void PreviewCanvas_PaintSurface(object sender, SKPaintSurfaceEventArgs e)
        {
            SKCanvas canvas = e.Surface.Canvas;
            int cw = e.Info.Width;
            int ch = e.Info.Height;
            canvas.Clear(new SKColor(0x12, 0x13, 0x17));

            SKBitmap bmp = _resource.GetBitmap();
            if (bmp == null || cw <= 10 || ch <= 10)
                return;

            double wMm = GetTargetWidthMm();
            double hMm = Math.Max(0.1, GetTargetHeightMm(wMm));

            double pad = 22.0;
            double availW = Math.Max(20.0, cw - pad * 2.0);
            double availH = Math.Max(20.0, ch - pad * 2.0 - 24.0);
            double scale = Math.Min(availW / wMm, availH / hMm);

            double drawW = wMm * scale;
            double drawH = hMm * scale;
            double ox = (cw - drawW) * 0.5;
            double oy = (ch - 24.0 - drawH) * 0.5;

            float ScreenX(double wx) => (float)(ox + wx * scale);
            float ScreenY(double wy) => (float)(oy + drawH - wy * scale);

            bool isVec = RbModeVectorize.IsChecked == true;
            bool showBmp = !isVec || ChkKeepUnderlayToo.IsChecked == true;

            if (showBmp)
            {
                byte alpha = isVec
                    ? (byte)75
                    : (byte)Math.Max(25, Math.Min(255, Math.Round(SldOpacity.Value * 2.55)));

                using (var imgPaint = new SKPaint { Color = new SKColor(255, 255, 255, alpha), FilterQuality = SKFilterQuality.Medium })
                {
                    canvas.DrawBitmap(bmp, new SKRect((float)ox, (float)oy, (float)(ox + drawW), (float)(oy + drawH)), imgPaint);
                }
            }
            else
            {
                // Çok hafif hayalet referans (%18) göster ki kullanıcı konturun şekle tam oturduğunu görsün
                using (var ghostPaint = new SKPaint { Color = new SKColor(255, 255, 255, 42), FilterQuality = SKFilterQuality.Low })
                {
                    canvas.DrawBitmap(bmp, new SKRect((float)ox, (float)oy, (float)(ox + drawW), (float)(oy + drawH)), ghostPaint);
                }
            }

            if (isVec && _latestVectorResult != null)
            {
                using (var vecPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1.8f,
                    Color = new SKColor(0x4A, 0xDE, 0x80),
                    IsAntialias = true,
                    StrokeCap = SKStrokeCap.Round,
                    StrokeJoin = SKStrokeJoin.Round
                })
                using (var cirPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 2.0f,
                    Color = new SKColor(0x38, 0xBD, 0xF8),
                    IsAntialias = true
                })
                {
                    for (int i = 0; i < _latestVectorResult.Entities.Count; i++)
                    {
                        var ent = _latestVectorResult.Entities[i];
                        switch (ent)
                        {
                            case CadCircle c:
                                canvas.DrawCircle(ScreenX(c.Center.X), ScreenY(c.Center.Y), (float)(c.Radius * scale), cirPaint);
                                break;

                            case CadLine ln:
                                canvas.DrawLine(ScreenX(ln.Start.X), ScreenY(ln.Start.Y), ScreenX(ln.End.X), ScreenY(ln.End.Y), vecPaint);
                                break;

                            case CadPolyline pl:
                                int segs = pl.SegmentCount;
                                for (int s = 0; s < segs; s++)
                                {
                                    pl.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                                    if (Math.Abs(bulge) > 1e-6 &&
                                        GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D ac, out double ar, out double sDeg, out double eDeg))
                                    {
                                        float cx = ScreenX(ac.X);
                                        float cy = ScreenY(ac.Y);
                                        float rr = (float)(ar * scale);
                                        double sw = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                                        canvas.DrawArc(new SKRect(cx - rr, cy - rr, cx + rr, cy + rr), (float)(-sDeg), (float)(-sw), false, vecPaint);
                                    }
                                    else
                                    {
                                        canvas.DrawLine(ScreenX(p1.X), ScreenY(p1.Y), ScreenX(p2.X), ScreenY(p2.Y), vecPaint);
                                    }
                                }
                                break;
                        }
                    }
                }
            }
        }

        private List<CadEntity> BuildFinalEntities()
        {
            var list = new List<CadEntity>();
            double wMm = GetTargetWidthMm();
            double hMm = GetTargetHeightMm(wMm);
            double opacity = Math.Max(0.10, Math.Min(1.0, SldOpacity.Value / 100.0));

            if (RbModeUnderlay.IsChecked == true)
            {
                list.Add(new CadRasterImage(_resource, Point2D.Zero, wMm, hMm, opacity));
                return list;
            }

            if (ChkKeepUnderlayToo.IsChecked == true)
            {
                list.Add(new CadRasterImage(_resource, Point2D.Zero, wMm, hMm, opacity));
            }

            if (_latestVectorResult == null)
                RecomputePreview();

            if (_latestVectorResult != null && _latestVectorResult.Entities.Count > 0)
            {
                foreach (var ent in _latestVectorResult.Entities)
                    list.Add(ent.Clone());
            }

            return list;
        }

        private void Mode_Changed(object sender, RoutedEventArgs e) => RecomputePreview();

        private void TxtTargetWidthMm_TextChanged(object sender, TextChangedEventArgs e) => RecomputePreview();

        private void SldOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isUiReady) return;
            TxtOpacityPct.Text = "%" + Math.Round(SldOpacity.Value).ToString(CultureInfo.InvariantCulture);
            if (RbModeUnderlay.IsChecked == true)
                RecomputePreview();
            else
                PreviewCanvas?.InvalidateVisual();
        }

        private void SldThreshold_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isUiReady) return;
            TxtThresholdVal.Text = Math.Round(SldThreshold.Value).ToString(CultureInfo.InvariantCulture);
            if (ChkAutoThreshold.IsChecked != true)
                RecomputePreview();
        }

        private void VectorOption_Changed(object sender, RoutedEventArgs e) => RecomputePreview();

        private void BtnExportDirectDxf_Click(object sender, RoutedEventArgs e)
        {
            if (_latestVectorResult == null || _latestVectorResult.Entities.Count == 0)
            {
                MessageBox.Show(this, "Kaydedilecek vektör konturu bulunamadı; eşik ayarını kontrol edin.", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string defaultName = !string.IsNullOrWhiteSpace(_resource.SourceFilePath)
                ? Path.ChangeExtension(Path.GetFileName(_resource.SourceFilePath), ".dxf")
                : "gorsel_kontur.dxf";

            var dlg = new SaveFileDialog
            {
                Title = "Vektörleştirilen Konturları DXF Olarak Kaydet",
                Filter = "AutoCAD 2007 DXF (*.dxf)|*.dxf",
                DefaultExt = ".dxf",
                FileName = defaultName
            };

            if (dlg.ShowDialog(this) == true)
            {
                var tempDoc = new CadDocument();
                tempDoc.LoadEntitiesDirect(_latestVectorResult.Entities);
                var dxfSvc = new DxfService();
                dxfSvc.SaveR2007(dlg.FileName, tempDoc);

                WasSavedDirectlyToDxf = true;
                DirectSavedDxfPath = dlg.FileName;
                ProducedEntities.Clear();
                ProducedEntities.AddRange(BuildFinalEntities());
                DialogResult = true;
                Close();
            }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            var built = BuildFinalEntities();
            if (built.Count == 0)
            {
                MessageBox.Show(this, "Görselden çıkarılabilecek kontur bulunamadı. Parlaklık eşiğini değiştirmeyi veya 'Altlık Görsel' seçeneğini kullanmayı deneyin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ProducedEntities.Clear();
            ProducedEntities.AddRange(built);
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        }
    }
}
