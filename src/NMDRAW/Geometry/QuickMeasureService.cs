using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Geometry
{
    public struct QuickMeasureResult
    {
        public Point2D PointA;
        public Point2D PointB;
        public double Distance;
    }

    /// <summary>
    /// Boşta Alt tuşu basılıyken imleç çevresindeki en yakın iki paralel doğru arasındaki dik mesafeyi (et kalınlığı / 0.001 mm boşluk) ölçer.
    /// </summary>
    public class QuickMeasureService
    {
        private readonly SKPaint _measureLinePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.8f,
            Color = new SKColor(0xFA, 0xCC, 0x15),
            IsAntialias = true
        };

        private readonly SKPaint _measureArrowFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0xFA, 0xCC, 0x15),
            IsAntialias = true
        };

        private readonly SKPaint _pillBgPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x1E, 0x1E, 0x1E, 0xEE),
            IsAntialias = true
        };

        private readonly SKPaint _pillBorderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.3f,
            Color = new SKColor(0xFA, 0xCC, 0x15),
            IsAntialias = true
        };

        private readonly SKPaint _pillTextPaint = new SKPaint
        {
            Color = new SKColor(0xFA, 0xCC, 0x15),
            TextSize = 12f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
        };

        public QuickMeasureResult? MeasureAt(CadDocument document, Point2D cursorWorld)
        {
            if (document == null || document.Entities.Count == 0) return null;

            var segments = new List<(Point2D A, Point2D B)>(64);

            if (document.Entities.Count > 120)
            {
                BoundingBox2D ext = document.GetExtents();
                double baseRadius = ext.IsEmpty ? 500.0 : Math.Max(20.0, Math.Max(ext.Width, ext.Height) * 0.08);
                var candidates = new List<CadEntity>(64);

                // Önce yerel komşulukta ara; yeterli segment yoksa arama yarıçapını büyüt
                double[] radii = { baseRadius, baseRadius * 4.0, Math.Max(baseRadius * 16.0, 100000.0) };
                for (int rIdx = 0; rIdx < radii.Length; rIdx++)
                {
                    segments.Clear();
                    double rad = radii[rIdx];
                    var qBox = new BoundingBox2D(cursorWorld.X - rad, cursorWorld.Y - rad, cursorWorld.X + rad, cursorWorld.Y + rad);
                    document.QuerySpatial(qBox, candidates);

                    for (int i = 0; i < candidates.Count; i++)
                    {
                        var entity = candidates[i];
                        if (!document.IsLayerVisible(entity.Layer)) continue;

                        if (entity is CadLine ln && ln.Length > 1e-8)
                        {
                            segments.Add((ln.Start, ln.End));
                        }
                        else if (entity is CadPolyline poly)
                        {
                            int sc = poly.SegmentCount;
                            for (int s = 0; s < sc; s++)
                            {
                                poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                                if (Math.Abs(bulge) <= 1e-6 && p1.DistanceTo(p2) > 1e-8)
                                    segments.Add((p1, p2));
                            }
                        }
                    }

                    if (segments.Count >= 2)
                        break;
                }
            }
            else
            {
                foreach (var entity in document.Entities)
                {
                    if (!document.IsLayerVisible(entity.Layer)) continue;

                    if (entity is CadLine ln && ln.Length > 1e-8)
                    {
                        segments.Add((ln.Start, ln.End));
                    }
                    else if (entity is CadPolyline poly)
                    {
                        int sc = poly.SegmentCount;
                        for (int s = 0; s < sc; s++)
                        {
                            poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                            if (Math.Abs(bulge) <= 1e-6 && p1.DistanceTo(p2) > 1e-8)
                                segments.Add((p1, p2));
                        }
                    }
                }
            }

            if (segments.Count < 2) return null;

            // İmlece en yakın segmenti bul
            int primaryIdx = -1;
            double bestDist1 = double.PositiveInfinity;
            Point2D primaryFoot = Point2D.Zero;

            for (int i = 0; i < segments.Count; i++)
            {
                double d = GeometryMath.DistancePointToSegment(cursorWorld, segments[i].A, segments[i].B, out Point2D cp);
                if (d < bestDist1)
                {
                    bestDist1 = d;
                    primaryIdx = i;
                    primaryFoot = cp;
                }
            }

            if (primaryIdx < 0) return null;

            var seg1 = segments[primaryIdx];
            double dx1 = seg1.B.X - seg1.A.X;
            double dy1 = seg1.B.Y - seg1.A.Y;
            double len1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
            Point2D dir1 = new Point2D(dx1 / len1, dy1 / len1);

            // Karşı tarafta (veya en yakında) paralel ikinci segmenti bul
            QuickMeasureResult? bestPair = null;
            double bestScore = double.PositiveInfinity;

            for (int j = 0; j < segments.Count; j++)
            {
                if (j == primaryIdx) continue;
                var seg2 = segments[j];
                double dx2 = seg2.B.X - seg2.A.X;
                double dy2 = seg2.B.Y - seg2.A.Y;
                double len2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
                Point2D dir2 = new Point2D(dx2 / len2, dy2 / len2);

                // Paralellik şartı: |cross(dir1, dir2)| < ~2°
                double cross = Math.Abs(dir1.X * dir2.Y - dir1.Y * dir2.X);
                if (cross > 0.035) continue;

                // primaryFoot noktasından seg2'ye dik izdüşüm düşüyor mu?
                double dGap = GeometryMath.DistancePointToSegment(primaryFoot, seg2.A, seg2.B, out Point2D foot2);
                if (dGap <= 1e-8) continue;

                // İmlecin iki doğru arasında kalmasına öncelik ver
                double dCursorTo2 = GeometryMath.DistancePointToSegment(cursorWorld, seg2.A, seg2.B, out _);
                bool cursorBetween = (bestDist1 + dCursorTo2) <= dGap * 1.15 + 1e-5;
                double score = cursorBetween ? dGap : (dGap + (bestDist1 + dCursorTo2) * 3.0);

                if (score < bestScore)
                {
                    bestScore = score;
                    // Karşılıklı tam dik ayakları hesapla
                    GeometryMath.DistancePointToSegment(foot2, seg1.A, seg1.B, out Point2D exactFoot1);
                    bestPair = new QuickMeasureResult
                    {
                        PointA = exactFoot1,
                        PointB = foot2,
                        Distance = exactFoot1.DistanceTo(foot2)
                    };
                }
            }

            return bestPair;
        }

        public void Render(SKCanvas canvas, ViewportCamera camera, QuickMeasureResult? result)
        {
            if (!result.HasValue) return;
            var r = result.Value;

            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, r.PointA, r.PointB, _measureLinePaint);

            camera.WorldToScreenDouble(r.PointA.X, r.PointA.Y, out double ax, out double ay);
            camera.WorldToScreenDouble(r.PointB.X, r.PointB.Y, out double bx, out double by);

            double span = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            if (span > 12.0)
            {
                float ux = (float)((bx - ax) / span);
                float uy = (float)((by - ay) / span);
                DrawSmallArrow(canvas, new SKPoint((float)ax, (float)ay), ux, uy, 8f);
                DrawSmallArrow(canvas, new SKPoint((float)bx, (float)by), -ux, -uy, 8f);
            }

            float midX = (float)((ax + bx) * 0.5);
            float midY = (float)((ay + by) * 0.5);
            if (midX >= 0 && midX <= camera.ViewportWidth && midY >= 0 && midY <= camera.ViewportHeight)
            {
                string label = string.Format(CultureInfo.InvariantCulture, "Δ = {0:F3} mm", r.Distance);
                float tw = _pillTextPaint.MeasureText(label);
                var rect = new SKRect(midX - tw * 0.5f - 7f, midY - 12f, midX + tw * 0.5f + 7f, midY + 10f);
                canvas.DrawRoundRect(rect, 3f, 3f, _pillBgPaint);
                canvas.DrawRoundRect(rect, 3f, 3f, _pillBorderPaint);
                canvas.DrawText(label, midX - tw * 0.5f, midY + 3.5f, _pillTextPaint);
            }
        }

        private void DrawSmallArrow(SKCanvas canvas, SKPoint tip, float dx, float dy, float len)
        {
            float hw = len * 0.35f;
            float baseX = tip.X + dx * len;
            float baseY = tip.Y + dy * len;
            using (var p = new SKPath())
            {
                p.MoveTo(tip);
                p.LineTo(baseX - dy * hw, baseY + dx * hw);
                p.LineTo(baseX + dy * hw, baseY - dx * hw);
                p.Close();
                canvas.DrawPath(p, _measureArrowFill);
            }
        }
    }
}
