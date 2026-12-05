using System;
using System.Collections.Generic;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Geometry
{
    public struct TrackingRay
    {
        public Point2D OriginWorld;
        public double AngleDegrees;
        public Point2D? ReferenceSnapPoint;
    }

    /// <summary>
    /// AutoCAD Polar Tracking (F10 — 45° katları) ve Object Snap Tracking (F11 — yakalanan köşe hizalama) motoru.
    /// </summary>
    public class TrackingEngine
    {
        private readonly List<Point2D> _trackedOsnapPoints = new List<Point2D>();

        private readonly SKPaint _rayPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.2f,
            Color = new SKColor(0x22, 0xC5, 0x5E, 0xD0),
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0f),
            IsAntialias = true
        };

        private readonly SKPaint _refCrossPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.8f,
            Color = new SKColor(0x22, 0xC5, 0x5E),
            IsAntialias = true
        };

        public bool IsPolarEnabled { get; set; } = false;
        public bool IsOsnapTrackEnabled { get; set; } = false;
        public double PolarStepDegrees { get; set; } = 45.0;
        public List<TrackingRay> ActiveRays { get; } = new List<TrackingRay>();

        public void ClearTrackedPoints()
        {
            _trackedOsnapPoints.Clear();
            ActiveRays.Clear();
        }

        public void RegisterHoveredSnap(Point2D snapPt)
        {
            if (!IsOsnapTrackEnabled) return;

            for (int i = 0; i < _trackedOsnapPoints.Count; i++)
            {
                if (_trackedOsnapPoints[i].DistanceTo(snapPt) <= 1e-5)
                    return;
            }

            _trackedOsnapPoints.Add(snapPt);
            if (_trackedOsnapPoints.Count > 2)
                _trackedOsnapPoints.RemoveAt(0);
        }

        public Point2D ApplyTracking(
            Point2D rawWorld,
            Point2D? basePoint,
            double zoomScale,
            bool isOrthoEnabled,
            bool hasDirectSnap,
            out bool tracked)
        {
            ActiveRays.Clear();
            tracked = false;

            if (hasDirectSnap)
            {
                RegisterHoveredSnap(rawWorld);
                return rawWorld;
            }

            Point2D result = rawWorld;
            double pixelTolWorld = 8.0 / Math.Max(zoomScale, 1e-6);

            // 1. Object Snap Tracking (F11): son referans noktalarının yatay/dikey hizası
            bool snappedX = false;
            bool snappedY = false;
            if (IsOsnapTrackEnabled && _trackedOsnapPoints.Count > 0)
            {
                for (int i = _trackedOsnapPoints.Count - 1; i >= 0; i--)
                {
                    Point2D refPt = _trackedOsnapPoints[i];
                    if (!snappedX && Math.Abs(result.X - refPt.X) <= pixelTolWorld)
                    {
                        result = new Point2D(refPt.X, result.Y);
                        snappedX = true;
                        tracked = true;
                        ActiveRays.Add(new TrackingRay
                        {
                            OriginWorld = refPt,
                            AngleDegrees = result.Y >= refPt.Y ? 90.0 : 270.0,
                            ReferenceSnapPoint = refPt
                        });
                    }

                    if (!snappedY && Math.Abs(result.Y - refPt.Y) <= pixelTolWorld)
                    {
                        result = new Point2D(result.X, refPt.Y);
                        snappedY = true;
                        tracked = true;
                        ActiveRays.Add(new TrackingRay
                        {
                            OriginWorld = refPt,
                            AngleDegrees = result.X >= refPt.X ? 0.0 : 180.0,
                            ReferenceSnapPoint = refPt
                        });
                    }
                }
            }

            // 2. Polar Tracking (F10): 0°, 45°, 90°, 135°, 180°, 225°, 270°, 315° mıknatıslanma
            if (IsPolarEnabled && !isOrthoEnabled && basePoint.HasValue && !(snappedX && snappedY))
            {
                Point2D bp = basePoint.Value;
                double dist = bp.DistanceTo(result);
                if (dist > pixelTolWorld * 0.5)
                {
                    double curAng = bp.AngleToDegrees(result);
                    double nearestPolar = Math.Round(curAng / PolarStepDegrees) * PolarStepDegrees;
                    nearestPolar = GeometryMath.NormalizeAngleDegrees(nearestPolar);

                    double angDiff = Math.Abs(((curAng - nearestPolar + 540.0) % 360.0) - 180.0);
                    if (angDiff <= 4.0)
                    {
                        result = Point2D.Polar(bp, dist, nearestPolar);
                        tracked = true;
                        ActiveRays.Add(new TrackingRay
                        {
                            OriginWorld = bp,
                            AngleDegrees = nearestPolar,
                            ReferenceSnapPoint = null
                        });
                    }
                }
            }

            return result;
        }

        public void Render(SKCanvas canvas, ViewportCamera camera)
        {
            if (ActiveRays.Count == 0) return;

            double diagWorld = Math.Max(camera.ViewportWidth, camera.ViewportHeight) * 3.0 / Math.Max(camera.ZoomScale, 1e-6);

            for (int i = 0; i < ActiveRays.Count; i++)
            {
                var ray = ActiveRays[i];
                Point2D farPos = Point2D.Polar(ray.OriginWorld, diagWorld, ray.AngleDegrees);
                Point2D farNeg = Point2D.Polar(ray.OriginWorld, diagWorld, ray.AngleDegrees + 180.0);
                SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, farNeg, farPos, _rayPaint);

                if (ray.ReferenceSnapPoint.HasValue)
                {
                    camera.WorldToScreenDouble(ray.ReferenceSnapPoint.Value.X, ray.ReferenceSnapPoint.Value.Y, out double sx, out double sy);
                    if (sx >= -20 && sx <= camera.ViewportWidth + 20 && sy >= -20 && sy <= camera.ViewportHeight + 20)
                    {
                        float fx = (float)sx;
                        float fy = (float)sy;
                        canvas.DrawLine(fx - 5f, fy, fx + 5f, fy, _refCrossPaint);
                        canvas.DrawLine(fx, fy - 5f, fx, fy + 5f, _refCrossPaint);
                    }
                }
            }
        }
    }
}
