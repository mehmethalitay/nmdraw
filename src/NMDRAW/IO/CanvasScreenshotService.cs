using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using NMDRAW.Core;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.IO
{
    /// <summary>
    /// Çizim alanındaki tüm görünür nesneleri kullanıcının canlı kamera açısından bağımsız olarak
    /// tam ekrana otomatik sığdırır (Auto-Fit Extents) ve imleç/HUD/seçim parlaması olmadan
    /// 4K UHD (3840x2160) yüksek çözünürlüklü PNG / JPEG olarak kaydedip panoya kopyalar.
    /// </summary>
    public class CanvasScreenshotService
    {
        public const int Default4KWidth = 3840;
        public const int Default4KHeight = 2160;

        public BoundingBox2D ExportAutoFitHighResImage(
            string filePath,
            CadDocument document,
            int widthPx = Default4KWidth,
            int heightPx = Default4KHeight,
            bool showGrid = true,
            bool copyToClipboard = true)
        {
            if (document == null)
                throw new ArgumentNullException(nameof(document));
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Geçerli bir dosya yolu belirtilmelidir.", nameof(filePath));

            widthPx = Math.Max(640, widthPx);
            heightPx = Math.Max(480, heightPx);

            var visibleLayerNames = new HashSet<string>(
                document.Layers.Where(l => l.IsVisible).Select(l => l.Name),
                StringComparer.OrdinalIgnoreCase);

            var visibleEntities = document.Entities
                .Where(e => e != null && (string.IsNullOrEmpty(e.Layer) || visibleLayerNames.Count == 0 || visibleLayerNames.Contains(e.Layer)))
                .ToList();

            BoundingBox2D extents = BoundingBox2D.Empty;
            for (int i = 0; i < visibleEntities.Count; i++)
                extents.Include(visibleEntities[i].GetBounds());

            if (extents.IsEmpty)
                extents = document.GetExtents();

            // 4K çözünürlüğe orantılı dengeli çerçeve boşluğu (3840x2160 için ~140 px)
            double scaleFactor = Math.Max(1.0, Math.Min(widthPx / 1920.0, heightPx / 1080.0));
            double paddingPx = Math.Round(72.0 * scaleFactor);

            var offscreenCam = new ViewportCamera();
            offscreenCam.UpdateViewportSize(widthPx, heightPx);
            if (!extents.IsEmpty)
                offscreenCam.ZoomExtents(extents, paddingPx);

            using (var bitmap = new SKBitmap(widthPx, heightPx, SKColorType.Bgra8888, SKAlphaType.Premul))
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SkiaCanvasRenderer.BackgroundColor);

                if (showGrid)
                    DrawHighResGridAndAxes(canvas, widthPx, heightPx, offscreenCam, (float)scaleFactor);

                DrawHighResEntities(canvas, offscreenCam, document, visibleEntities, (float)scaleFactor);
                DrawCornerLegend(canvas, widthPx, heightPx, extents, visibleEntities.Count, (float)scaleFactor);

                using (var image = SKImage.FromBitmap(bitmap))
                {
                    string ext = Path.GetExtension(filePath) ?? ".png";
                    bool isJpeg = ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                                  ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);

                    using (SKData encoded = image.Encode(
                        isJpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png,
                        isJpeg ? 96 : 100))
                    {
                        string dir = Path.GetDirectoryName(filePath);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                            Directory.CreateDirectory(dir);

                        using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read))
                        {
                            encoded.SaveTo(fs);
                        }
                    }

                    if (copyToClipboard)
                    {
                        using (SKData pngData = image.Encode(SKEncodedImageFormat.Png, 100))
                        {
                            TryCopyPngBytesToClipboard(pngData.ToArray());
                        }
                    }
                }
            }

            return extents;
        }

        private static void DrawHighResGridAndAxes(SKCanvas canvas, int width, int height, ViewportCamera camera, float dpiScale)
        {
            double step = camera.GetDecadeGridStep();
            Point2D topLeft = camera.ScreenToWorld(0.0, 0.0);
            Point2D bottomRight = camera.ScreenToWorld(width, height);

            double minX = Math.Min(topLeft.X, bottomRight.X);
            double maxX = Math.Max(topLeft.X, bottomRight.X);
            double minY = Math.Min(topLeft.Y, bottomRight.Y);
            double maxY = Math.Max(topLeft.Y, bottomRight.Y);

            long startIdxX = (long)Math.Floor(minX / step);
            long endIdxX = (long)Math.Ceiling(maxX / step);
            long startIdxY = (long)Math.Floor(minY / step);
            long endIdxY = (long)Math.Ceiling(maxY / step);

            using (var minorPaint = new SKPaint
            {
                Color = new SKColor(0x1C, 0x1E, 0x23),
                StrokeWidth = Math.Max(1f, 0.9f * dpiScale),
                Style = SKPaintStyle.Stroke,
                IsAntialias = false
            })
            using (var majorPaint = new SKPaint
            {
                Color = new SKColor(0x2A, 0x2E, 0x36),
                StrokeWidth = Math.Max(1f, 1.15f * dpiScale),
                Style = SKPaintStyle.Stroke,
                IsAntialias = false
            })
            using (var axisXPaint = new SKPaint
            {
                Color = new SKColor(0x7A, 0x2B, 0x2B),
                StrokeWidth = 1.4f * dpiScale,
                Style = SKPaintStyle.Stroke,
                IsAntialias = true
            })
            using (var axisYPaint = new SKPaint
            {
                Color = new SKColor(0x2B, 0x70, 0x41),
                StrokeWidth = 1.4f * dpiScale,
                Style = SKPaintStyle.Stroke,
                IsAntialias = true
            })
            {
                if (endIdxX - startIdxX <= 600)
                {
                    for (long ix = startIdxX; ix <= endIdxX; ix++)
                    {
                        if (ix == 0) continue;
                        camera.WorldToScreenDouble(ix * step, 0.0, out double sx, out _);
                        if (sx < -2.0 || sx > width + 2.0) continue;
                        canvas.DrawLine((float)sx, 0f, (float)sx, height, (ix % 10 == 0) ? majorPaint : minorPaint);
                    }
                }

                if (endIdxY - startIdxY <= 600)
                {
                    for (long iy = startIdxY; iy <= endIdxY; iy++)
                    {
                        if (iy == 0) continue;
                        camera.WorldToScreenDouble(0.0, iy * step, out _, out double sy);
                        if (sy < -2.0 || sy > height + 2.0) continue;
                        canvas.DrawLine(0f, (float)sy, width, (float)sy, (iy % 10 == 0) ? majorPaint : minorPaint);
                    }
                }

                camera.WorldToScreenDouble(0.0, 0.0, out double ox, out double oy);
                if (oy >= -2.0 && oy <= height + 2.0)
                    canvas.DrawLine(0f, (float)oy, width, (float)oy, axisXPaint);
                if (ox >= -2.0 && ox <= width + 2.0)
                    canvas.DrawLine((float)ox, 0f, (float)ox, height, axisYPaint);
            }
        }

        private static void DrawHighResEntities(
            SKCanvas canvas,
            ViewportCamera camera,
            CadDocument document,
            IReadOnlyList<NMDRAW.Core.Entities.CadEntity> entities,
            float dpiScale)
        {
            using (var dashEffect = SKPathEffect.CreateDash(new[] { 8f * dpiScale, 4f * dpiScale }, 0f))
            using (var centerEffect = SKPathEffect.CreateDash(new[] { 12f * dpiScale, 4f * dpiScale, 3f * dpiScale, 4f * dpiScale }, 0f))
            using (var dotEffect = SKPathEffect.CreateDash(new[] { 2f * dpiScale, 4f * dpiScale }, 0f))
            using (var entityPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.65f * dpiScale,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true
            })
            {
                for (int i = 0; i < entities.Count; i++)
                {
                    var ent = entities[i];
                    CadColor resolved = document.ResolveEntityColor(ent);
                    entityPaint.Color = new SKColor(resolved.R, resolved.G, resolved.B);

                    string lt = ent.LineType;
                    if (string.Equals(lt, "Dashed", StringComparison.OrdinalIgnoreCase))
                        entityPaint.PathEffect = dashEffect;
                    else if (string.Equals(lt, "Center", StringComparison.OrdinalIgnoreCase))
                        entityPaint.PathEffect = centerEffect;
                    else if (string.Equals(lt, "Dot", StringComparison.OrdinalIgnoreCase))
                        entityPaint.PathEffect = dotEffect;
                    else
                        entityPaint.PathEffect = null;

                    SkiaCanvasRenderer.DrawSingleEntity(canvas, camera, ent, entityPaint);
                }
                entityPaint.PathEffect = null;
            }
        }

        private static void DrawCornerLegend(
            SKCanvas canvas,
            int width,
            int height,
            BoundingBox2D extents,
            int entityCount,
            float dpiScale)
        {
            string stamp = extents.IsEmpty
                ? "NMDRAW"
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "NMDRAW  •  Alan: {0:0.##} x {1:0.##} mm  •  {2} Nesne",
                    extents.Width,
                    extents.Height,
                    entityCount);

            using (var typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold) ?? SKTypeface.Default)
            using (var textPaint = new SKPaint
            {
                Color = new SKColor(0xB8, 0xC0, 0xCC, 0xDC),
                TextSize = 12.5f * dpiScale,
                IsAntialias = true,
                Typeface = typeface
            })
            using (var bgPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = new SKColor(0x16, 0x18, 0x1D, 0xD8),
                IsAntialias = true
            })
            using (var borderPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.0f * dpiScale,
                Color = new SKColor(0x37, 0x41, 0x51, 0xD8),
                IsAntialias = true
            })
            {
                float padX = 12f * dpiScale;
                float boxH = 24f * dpiScale;
                float boxW = textPaint.MeasureText(stamp) + padX * 2f;
                float bx = width - boxW - 18f * dpiScale;
                float by = height - boxH - 14f * dpiScale;

                var rect = new SKRect(bx, by, bx + boxW, by + boxH);
                canvas.DrawRoundRect(rect, 4f * dpiScale, 4f * dpiScale, bgPaint);
                canvas.DrawRoundRect(rect, 4f * dpiScale, 4f * dpiScale, borderPaint);
                canvas.DrawText(stamp, bx + padX, by + boxH * 0.68f, textPaint);
            }
        }

        private static void TryCopyPngBytesToClipboard(byte[] pngBytes)
        {
            if (pngBytes == null || pngBytes.Length == 0)
                return;

            try
            {
                using (var ms = new MemoryStream(pngBytes))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    Clipboard.SetImage(bmp);
                }
            }
            catch
            {
                // Arka plan/test ortamında pano kilitliyse dosya kaydını engelleme
            }
        }
    }
}
