using NMDRAW.Geometry;
using SkiaSharp;

namespace NMDRAW.Rendering
{
    public class SnapOverlayRenderer
    {
        private readonly SKPaint _markerPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            Color = new SKColor(0x32, 0xD7, 0x4B), // AutoCAD parlak OSNAP yeşili
            IsAntialias = true
        };

        private readonly SKPaint _haloPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 4.0f,
            Color = new SKColor(0x00, 0x00, 0x00, 0xB0),
            IsAntialias = true
        };

        private readonly SKPaint _labelPaint = new SKPaint
        {
            Color = new SKColor(0x32, 0xD7, 0x4B),
            TextSize = 11f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
        };

        public void Render(SKCanvas canvas, ViewportCamera camera, SnapResult? snap)
        {
            if (!snap.HasValue) return;

            SKPoint sp = camera.WorldToScreen(snap.Value.Point);
            const float half = 6.5f;
            string tag = "";

            switch (snap.Value.Type)
            {
                case SnapMode.Endpoint:
                    var rect = new SKRect(sp.X - half, sp.Y - half, sp.X + half, sp.Y + half);
                    canvas.DrawRect(rect, _haloPaint);
                    canvas.DrawRect(rect, _markerPaint);
                    tag = "END";
                    break;

                case SnapMode.Midpoint:
                    using (var path = new SKPath())
                    {
                        path.MoveTo(sp.X, sp.Y - half - 1f);
                        path.LineTo(sp.X - half - 1f, sp.Y + half);
                        path.LineTo(sp.X + half + 1f, sp.Y + half);
                        path.Close();
                        canvas.DrawPath(path, _haloPaint);
                        canvas.DrawPath(path, _markerPaint);
                    }
                    tag = "MID";
                    break;

                case SnapMode.Center:
                    canvas.DrawCircle(sp, half + 0.5f, _haloPaint);
                    canvas.DrawCircle(sp, half + 0.5f, _markerPaint);
                    canvas.DrawLine(sp.X - 2.5f, sp.Y, sp.X + 2.5f, sp.Y, _markerPaint);
                    canvas.DrawLine(sp.X, sp.Y - 2.5f, sp.X, sp.Y + 2.5f, _markerPaint);
                    tag = "CEN";
                    break;

                case SnapMode.Intersection:
                    canvas.DrawLine(sp.X - half, sp.Y - half, sp.X + half, sp.Y + half, _haloPaint);
                    canvas.DrawLine(sp.X - half, sp.Y + half, sp.X + half, sp.Y - half, _haloPaint);
                    canvas.DrawLine(sp.X - half, sp.Y - half, sp.X + half, sp.Y + half, _markerPaint);
                    canvas.DrawLine(sp.X - half, sp.Y + half, sp.X + half, sp.Y - half, _markerPaint);
                    tag = "INT";
                    break;
            }

            if (!string.IsNullOrEmpty(tag))
            {
                canvas.DrawText(tag, sp.X + half + 5f, sp.Y - half, _labelPaint);
            }
        }
    }
}
