using NMDRAW.Geometry;
using SkiaSharp;

namespace NMDRAW.Rendering
{
    public class SnapOverlayRenderer
    {
        private readonly SKPath _reusablePath = new SKPath();

        private readonly SKPaint _markerPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            Color = new SKColor(0x32, 0xD7, 0x4B), // AutoCAD parlak OSNAP yeşili
            IsAntialias = true
        };

        private readonly SKPaint _markerFillPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x32, 0xD7, 0x4B),
            IsAntialias = true
        };

        private readonly SKPaint _haloPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 4.2f,
            Color = new SKColor(0x00, 0x00, 0x00, 0xB8),
            IsAntialias = true
        };

        private readonly SKPaint _guideLinePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.25f,
            Color = new SKColor(0x32, 0xD7, 0x4B, 0xCC),
            PathEffect = SKPathEffect.CreateDash(new[] { 5f, 4f }, 0f),
            IsAntialias = true
        };

        private readonly SKPaint _labelBgPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x14, 0x16, 0x1B, 0xDC),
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

            var sv = snap.Value;

            // Uzantı (Extension / Extended Perpendicular) varsa kaynak uçtan yakalanan noktaya kesikli kılavuz çiz
            if (sv.GuideOrigin.HasValue)
            {
                SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, sv.GuideOrigin.Value, sv.Point, _guideLinePaint);
            }

            camera.WorldToScreenDouble(sv.Point.X, sv.Point.Y, out double sx, out double sy);
            if (sx < -40.0 || sx > camera.ViewportWidth + 40.0 ||
                sy < -40.0 || sy > camera.ViewportHeight + 40.0)
            {
                return;
            }

            SKPoint sp = new SKPoint((float)sx, (float)sy);
            const float half = 6.5f;
            string tag = "";

            switch (sv.Type)
            {
                case SnapMode.Endpoint:
                {
                    var rect = new SKRect(sp.X - half, sp.Y - half, sp.X + half, sp.Y + half);
                    canvas.DrawRect(rect, _haloPaint);
                    canvas.DrawRect(rect, _markerPaint);
                    tag = "END";
                    break;
                }

                case SnapMode.Midpoint:
                {
                    _reusablePath.Reset();
                    _reusablePath.MoveTo(sp.X, sp.Y - half - 1f);
                    _reusablePath.LineTo(sp.X - half - 1f, sp.Y + half);
                    _reusablePath.LineTo(sp.X + half + 1f, sp.Y + half);
                    _reusablePath.Close();
                    canvas.DrawPath(_reusablePath, _haloPaint);
                    canvas.DrawPath(_reusablePath, _markerPaint);
                    tag = "MID";
                    break;
                }

                case SnapMode.Center:
                {
                    canvas.DrawCircle(sp, half + 0.5f, _haloPaint);
                    canvas.DrawCircle(sp, half + 0.5f, _markerPaint);
                    canvas.DrawLine(sp.X - 2.5f, sp.Y, sp.X + 2.5f, sp.Y, _markerPaint);
                    canvas.DrawLine(sp.X, sp.Y - 2.5f, sp.X, sp.Y + 2.5f, _markerPaint);
                    tag = "CEN";
                    break;
                }

                case SnapMode.GeometricCenter:
                {
                    canvas.DrawCircle(sp, half + 0.8f, _haloPaint);
                    canvas.DrawCircle(sp, half + 0.8f, _markerPaint);
                    canvas.DrawLine(sp.X - 4.2f, sp.Y, sp.X + 4.2f, sp.Y, _markerPaint);
                    canvas.DrawLine(sp.X, sp.Y - 4.2f, sp.X, sp.Y + 4.2f, _markerPaint);
                    canvas.DrawLine(sp.X - 3.0f, sp.Y - 3.0f, sp.X + 3.0f, sp.Y + 3.0f, _markerPaint);
                    canvas.DrawLine(sp.X - 3.0f, sp.Y + 3.0f, sp.X + 3.0f, sp.Y - 3.0f, _markerPaint);
                    tag = "GCEN";
                    break;
                }

                case SnapMode.Quadrant:
                {
                    float q = half + 1.2f;
                    _reusablePath.Reset();
                    _reusablePath.MoveTo(sp.X, sp.Y - q);
                    _reusablePath.LineTo(sp.X + q, sp.Y);
                    _reusablePath.LineTo(sp.X, sp.Y + q);
                    _reusablePath.LineTo(sp.X - q, sp.Y);
                    _reusablePath.Close();
                    canvas.DrawPath(_reusablePath, _haloPaint);
                    canvas.DrawPath(_reusablePath, _markerPaint);
                    tag = "QUA";
                    break;
                }

                case SnapMode.Node:
                {
                    canvas.DrawCircle(sp, half, _haloPaint);
                    canvas.DrawLine(sp.X - half, sp.Y - half, sp.X + half, sp.Y + half, _haloPaint);
                    canvas.DrawLine(sp.X - half, sp.Y + half, sp.X + half, sp.Y - half, _haloPaint);

                    canvas.DrawCircle(sp, half, _markerPaint);
                    canvas.DrawLine(sp.X - half, sp.Y - half, sp.X + half, sp.Y + half, _markerPaint);
                    canvas.DrawLine(sp.X - half, sp.Y + half, sp.X + half, sp.Y - half, _markerPaint);
                    tag = "NOD";
                    break;
                }

                case SnapMode.Intersection:
                {
                    canvas.DrawLine(sp.X - half, sp.Y - half, sp.X + half, sp.Y + half, _haloPaint);
                    canvas.DrawLine(sp.X - half, sp.Y + half, sp.X + half, sp.Y - half, _haloPaint);
                    canvas.DrawLine(sp.X - half, sp.Y - half, sp.X + half, sp.Y + half, _markerPaint);
                    canvas.DrawLine(sp.X - half, sp.Y + half, sp.X + half, sp.Y - half, _markerPaint);
                    tag = "INT";
                    break;
                }

                case SnapMode.Extension:
                {
                    canvas.DrawCircle(new SKPoint(sp.X - 5.5f, sp.Y), 2.1f, _haloPaint);
                    canvas.DrawCircle(sp, 2.1f, _haloPaint);
                    canvas.DrawCircle(new SKPoint(sp.X + 5.5f, sp.Y), 2.1f, _haloPaint);

                    canvas.DrawCircle(new SKPoint(sp.X - 5.5f, sp.Y), 2.0f, _markerFillPaint);
                    canvas.DrawCircle(sp, 2.0f, _markerFillPaint);
                    canvas.DrawCircle(new SKPoint(sp.X + 5.5f, sp.Y), 2.0f, _markerFillPaint);
                    tag = "EXT";
                    break;
                }

                case SnapMode.Insertion:
                {
                    var r1 = new SKRect(sp.X - half, sp.Y - half, sp.X + 1.5f, sp.Y + 1.5f);
                    var r2 = new SKRect(sp.X - 1.5f, sp.Y - 1.5f, sp.X + half, sp.Y + half);
                    canvas.DrawRect(r1, _haloPaint);
                    canvas.DrawRect(r2, _haloPaint);
                    canvas.DrawRect(r1, _markerPaint);
                    canvas.DrawRect(r2, _markerPaint);
                    tag = "INS";
                    break;
                }

                case SnapMode.Perpendicular:
                {
                    // AutoCAD Diklik (⊥) ikonu: dikey sol kenar, yatay alt kenar ve iç dik açı karesi
                    _reusablePath.Reset();
                    _reusablePath.MoveTo(sp.X - half, sp.Y - half);
                    _reusablePath.LineTo(sp.X - half, sp.Y + half);
                    _reusablePath.LineTo(sp.X + half, sp.Y + half);
                    _reusablePath.MoveTo(sp.X - half, sp.Y + 0.5f);
                    _reusablePath.LineTo(sp.X - 0.5f, sp.Y + 0.5f);
                    _reusablePath.LineTo(sp.X - 0.5f, sp.Y + half);
                    canvas.DrawPath(_reusablePath, _haloPaint);
                    canvas.DrawPath(_reusablePath, _markerPaint);
                    tag = "PER";
                    break;
                }

                case SnapMode.Tangent:
                {
                    // AutoCAD Teğet ikonu: daire + üst teğet doğrusu
                    var cPt = new SKPoint(sp.X, sp.Y + 1.5f);
                    float rTan = half - 1.0f;
                    float topY = cPt.Y - rTan;
                    canvas.DrawCircle(cPt, rTan, _haloPaint);
                    canvas.DrawLine(sp.X - half - 1f, topY, sp.X + half + 1f, topY, _haloPaint);

                    canvas.DrawCircle(cPt, rTan, _markerPaint);
                    canvas.DrawLine(sp.X - half - 1f, topY, sp.X + half + 1f, topY, _markerPaint);
                    tag = "TAN";
                    break;
                }

                case SnapMode.Nearest:
                {
                    // AutoCAD Kum Saati (Nearest) ikonu
                    _reusablePath.Reset();
                    _reusablePath.MoveTo(sp.X - half, sp.Y - half);
                    _reusablePath.LineTo(sp.X + half, sp.Y - half);
                    _reusablePath.LineTo(sp.X - half, sp.Y + half);
                    _reusablePath.LineTo(sp.X + half, sp.Y + half);
                    _reusablePath.Close();
                    canvas.DrawPath(_reusablePath, _haloPaint);
                    canvas.DrawPath(_reusablePath, _markerPaint);
                    tag = "NEA";
                    break;
                }
            }

            if (!string.IsNullOrEmpty(tag))
            {
                float tw = _labelPaint.MeasureText(tag);
                float lx = sp.X + half + 6f;
                float ly = sp.Y - half;
                var pill = new SKRect(lx - 3f, ly - 10.5f, lx + tw + 3f, ly + 2.5f);
                canvas.DrawRoundRect(pill, 2f, 2f, _labelBgPaint);
                canvas.DrawText(tag, lx, ly, _labelPaint);
            }
        }
    }
}
