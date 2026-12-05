using System;
using NMDRAW.Geometry;
using SkiaSharp;

namespace NMDRAW.Rendering
{
    /// <summary>
    /// 64-bit double hassasiyetli, sıfır titremeli (zero-jitter) mikro-zoom CAD kamerası.
    /// Tüm dönüşümler CPU üzerinde double aritmetikle yapılır; 0.001 mm (1 mikron) ve altı çözünürlüğü destekler.
    /// </summary>
    public class ViewportCamera
    {
        public const double MinZoomScale = 1e-6;
        // Üst sınırda 0.00001 mm bile yüzlerce piksel görünebilecek genişlik (pratik sınırsız mikro-zoom)
        public const double MaxZoomScale = 1e9;

        /// <summary>Ekran merkezine karşılık gelen Dünya X koordinatı (mm, 64-bit double).</summary>
        public double PanX { get; set; } = 350.0;

        /// <summary>Ekran merkezine karşılık gelen Dünya Y koordinatı (mm, 64-bit double).</summary>
        public double PanY { get; set; } = 220.0;

        /// <summary>Milimetre başına ekran pikseli ölçeği (px / mm, 64-bit double).</summary>
        public double ZoomScale { get; set; } = 1.4;

        /// <summary>Geriye dönük uyumluluk için ZoomScale kısayolu.</summary>
        public double Zoom
        {
            get => ZoomScale;
            set => ZoomScale = Math.Max(MinZoomScale, Math.Min(MaxZoomScale, value));
        }

        public double ViewportWidth { get; private set; } = 1200.0;
        public double ViewportHeight { get; private set; } = 800.0;

        private bool _initialized;

        public void UpdateViewportSize(double width, double height)
        {
            if (width <= 1.0 || height <= 1.0) return;

            ViewportWidth = width;
            ViewportHeight = height;

            if (!_initialized)
            {
                ResetView();
                _initialized = true;
            }
        }

        public void ResetView()
        {
            ZoomScale = 1.4;
            // (0,0) başlangıç noktasını sol-alt çeyreğe rahat görünür şekilde yerleştir
            PanX = (ViewportWidth * 0.5 - 95.0) / ZoomScale;
            PanY = (ViewportHeight * 0.5 - 85.0) / ZoomScale;
        }

        public void WorldToScreenDouble(double wx, double wy, out double sx, out double sy)
        {
            // (wx - PanX) farkı önce 64-bit double ile hesaplandığı için büyük koordinatlarda
            // 0.001 mm mikro-zoom yapıldığında dahi basamak kaybı (catastrophic cancellation) oluşmaz.
            sx = ViewportWidth * 0.5 + (wx - PanX) * ZoomScale;
            sy = ViewportHeight * 0.5 - (wy - PanY) * ZoomScale;
        }

        public SKPoint WorldToScreen(double wx, double wy)
        {
            WorldToScreenDouble(wx, wy, out double sx, out double sy);
            return new SKPoint((float)sx, (float)sy);
        }

        public SKPoint WorldToScreen(Point2D world)
        {
            return WorldToScreen(world.X, world.Y);
        }

        public Point2D ScreenToWorld(SKPoint screen)
        {
            return ScreenToWorld(screen.X, screen.Y);
        }

        public Point2D ScreenToWorld(double screenX, double screenY)
        {
            double wx = PanX + (screenX - ViewportWidth * 0.5) / ZoomScale;
            double wy = PanY - (screenY - ViewportHeight * 0.5) / ZoomScale;
            return new Point2D(wx, wy);
        }

        public void Pan(double deltaScreenX, double deltaScreenY)
        {
            PanX -= deltaScreenX / ZoomScale;
            PanY += deltaScreenY / ZoomScale;
        }

        public void ZoomAtScreenPoint(SKPoint cursorScreen, double factor)
        {
            Point2D worldUnderCursor = ScreenToWorld(cursorScreen.X, cursorScreen.Y);
            double newZoom = Math.Max(MinZoomScale, Math.Min(MaxZoomScale, ZoomScale * factor));

            // İmleç altındaki dünya noktasını zoom sonrası aynı ekran pikselinde tut
            PanX = worldUnderCursor.X - (cursorScreen.X - ViewportWidth * 0.5) / newZoom;
            PanY = worldUnderCursor.Y + (cursorScreen.Y - ViewportHeight * 0.5) / newZoom;
            ZoomScale = newZoom;
        }

        public void ZoomExtents(BoundingBox2D extents, double paddingPixels = 64.0)
        {
            if (extents.IsEmpty)
            {
                ResetView();
                return;
            }

            // Çok küçük (ör. 0.001 mm) seçili nesnelere de odaklanabilmesi için alt sınırı 1e-4 mm tut
            double w = Math.Max(extents.Width, 1e-4);
            double h = Math.Max(extents.Height, 1e-4);

            double availW = Math.Max(60.0, ViewportWidth - paddingPixels * 2.0);
            double availH = Math.Max(60.0, ViewportHeight - paddingPixels * 2.0);

            double zoomX = availW / w;
            double zoomY = availH / h;
            ZoomScale = Math.Max(MinZoomScale, Math.Min(MaxZoomScale, Math.Min(zoomX, zoomY)));

            Point2D center = extents.Center;
            PanX = center.X;
            PanY = center.Y;
        }

        /// <summary>
        /// 10'luk alt bölümlü (100 -> 10 -> 1 -> 0.1 -> 0.01 -> 0.001 mm) dinamik ızgara adımını döndürür.
        /// </summary>
        public double GetDecadeGridStep()
        {
            const double minScreenPixels = 16.0;
            // En küçük alt ızgara 0.001 mm (10^-3); üst sınır 10^6 mm
            for (int exp = -3; exp <= 6; exp++)
            {
                double step = Math.Pow(10.0, exp);
                if (step * ZoomScale >= minScreenPixels)
                    return step;
            }
            return 1e6;
        }

        public Point2D SnapToGrid(Point2D worldPoint)
        {
            double step = GetDecadeGridStep();
            double gx = Math.Round(worldPoint.X / step) * step;
            double gy = Math.Round(worldPoint.Y / step) * step;
            return new Point2D(gx, gy);
        }
    }
}
