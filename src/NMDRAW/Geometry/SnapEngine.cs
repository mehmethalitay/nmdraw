using System;
using System.Collections.Generic;
using NMDRAW.Core;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    [Flags]
    public enum SnapMode
    {
        None         = 0,
        Endpoint     = 1 << 0,
        Midpoint     = 1 << 1,
        Center       = 1 << 2,
        Intersection = 1 << 3,
        All          = Endpoint | Midpoint | Center | Intersection
    }

    public readonly struct SnapResult
    {
        public Point2D Point { get; }
        public SnapMode Type { get; }
        public double DistanceWorld { get; }

        public SnapResult(Point2D point, SnapMode type, double distanceWorld)
        {
            Point = point;
            Type = type;
            DistanceWorld = distanceWorld;
        }
    }

    public class SnapEngine
    {
        private readonly List<CadEntity> _spatialCandidates = new List<CadEntity>(64);
        private readonly List<CadEntity> _nearbyEntities = new List<CadEntity>(16);

        public bool IsEnabled { get; set; } = true;
        public SnapMode ActiveModes { get; set; } = SnapMode.All;
        public double AperturePixels { get; set; } = 14.0;

        public SnapResult? FindSnap(
            CadDocument document,
            Point2D cursorWorld,
            double zoom,
            IEnumerable<Point2D> extraEndpoints = null)
        {
            if (!IsEnabled || ActiveModes == SnapMode.None || document == null)
                return null;

            double maxWorldDist = AperturePixels / Math.Max(zoom, 1e-6);
            SnapResult? best = null;
            double bestPriorityScore = double.PositiveInfinity;

            void Consider(Point2D pt, SnapMode mode, double actualDist, double priorityWeight = 1.0)
            {
                if ((ActiveModes & mode) == 0) return;
                if (actualDist > maxWorldDist) return;

                double score = actualDist * priorityWeight;
                if (score < bestPriorityScore)
                {
                    bestPriorityScore = score;
                    best = new SnapResult(pt, mode, actualDist);
                }
            }

            if (extraEndpoints != null && (ActiveModes & SnapMode.Endpoint) != 0)
            {
                foreach (var pt in extraEndpoints)
                {
                    Consider(pt, SnapMode.Endpoint, cursorWorld.DistanceTo(pt), 0.78);
                }
            }

            IReadOnlyList<CadEntity> entitiesToScan;
            double searchMargin = maxWorldDist * 2.2;
            var searchBox = new BoundingBox2D(
                cursorWorld.X - searchMargin,
                cursorWorld.Y - searchMargin,
                cursorWorld.X + searchMargin,
                cursorWorld.Y + searchMargin);

            if (document.Entities.Count > 80)
            {
                document.QuerySpatial(searchBox, _spatialCandidates);
                entitiesToScan = _spatialCandidates;
            }
            else
            {
                entitiesToScan = document.Entities;
            }

            bool checkIntersections = (ActiveModes & SnapMode.Intersection) != 0;
            _nearbyEntities.Clear();

            for (int i = 0; i < entitiesToScan.Count; i++)
            {
                var entity = entitiesToScan[i];
                if (!document.IsLayerVisible(entity.Layer))
                    continue;

                if (checkIntersections && !(entity is CadText) && !(entity is CadDimension))
                {
                    if (entity.GetBounds().Intersects(searchBox) &&
                        entity.DistanceTo(cursorWorld, out _) <= maxWorldDist * 2.0)
                    {
                        _nearbyEntities.Add(entity);
                    }
                }

                switch (entity)
                {
                    case CadLine line:
                        Consider(line.Start, SnapMode.Endpoint, cursorWorld.DistanceTo(line.Start), 0.80);
                        Consider(line.End, SnapMode.Endpoint, cursorWorld.DistanceTo(line.End), 0.80);
                        Consider(line.Midpoint, SnapMode.Midpoint, cursorWorld.DistanceTo(line.Midpoint), 1.0);
                        break;

                    case CadPolyline poly:
                        int vCount = poly.Vertices.Count;
                        for (int v = 0; v < vCount; v++)
                        {
                            var vp = poly.Vertices[v].Position;
                            if (Math.Abs(vp.X - cursorWorld.X) <= maxWorldDist && Math.Abs(vp.Y - cursorWorld.Y) <= maxWorldDist)
                                Consider(vp, SnapMode.Endpoint, cursorWorld.DistanceTo(vp), 0.80);
                        }

                        int segCount = poly.SegmentCount;
                        for (int s = 0; s < segCount; s++)
                        {
                            poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                            if (Math.Abs(bulge) > 1e-6 &&
                                GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                            {
                                double sweep = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                                Point2D arcMid = Point2D.Polar(c, r, sDeg + sweep * 0.5);
                                Consider(arcMid, SnapMode.Midpoint, cursorWorld.DistanceTo(arcMid), 1.0);
                                Consider(c, SnapMode.Center, cursorWorld.DistanceTo(c), 1.05);
                            }
                            else
                            {
                                Point2D mid = Point2D.Midpoint(p1, p2);
                                if (Math.Abs(mid.X - cursorWorld.X) <= maxWorldDist && Math.Abs(mid.Y - cursorWorld.Y) <= maxWorldDist)
                                    Consider(mid, SnapMode.Midpoint, cursorWorld.DistanceTo(mid), 1.0);
                            }
                        }
                        break;

                    case CadCircle circle:
                        double distToCircleCenter = cursorWorld.DistanceTo(circle.Center);
                        Consider(circle.Center, SnapMode.Center, distToCircleCenter, 1.0);
                        double distToRim = Math.Abs(distToCircleCenter - circle.Radius);
                        if (distToRim <= maxWorldDist)
                        {
                            Consider(circle.Center, SnapMode.Center, distToRim, 1.15);
                        }
                        break;

                    case CadArc arc:
                        Consider(arc.StartPoint, SnapMode.Endpoint, cursorWorld.DistanceTo(arc.StartPoint), 0.80);
                        Consider(arc.EndPoint, SnapMode.Endpoint, cursorWorld.DistanceTo(arc.EndPoint), 0.80);
                        Consider(arc.MidPoint, SnapMode.Midpoint, cursorWorld.DistanceTo(arc.MidPoint), 1.0);
                        Consider(arc.Center, SnapMode.Center, cursorWorld.DistanceTo(arc.Center), 1.0);

                        double distToArc = arc.DistanceTo(cursorWorld, out _);
                        if (distToArc <= maxWorldDist)
                        {
                            Consider(arc.Center, SnapMode.Center, distToArc, 1.2);
                        }
                        break;

                    case CadText text:
                        Consider(text.Position, SnapMode.Endpoint, cursorWorld.DistanceTo(text.Position), 1.0);
                        break;

                    case CadDimension dim:
                        Consider(dim.FirstPoint, SnapMode.Endpoint, cursorWorld.DistanceTo(dim.FirstPoint), 0.85);
                        Consider(dim.SecondPoint, SnapMode.Endpoint, cursorWorld.DistanceTo(dim.SecondPoint), 0.85);
                        break;
                }
            }

            // İmleç yakınındaki aday nesne çiftlerinin analitik kesişimlerini kontrol et (en fazla 24 en yakın aday)
            if (checkIntersections && _nearbyEntities.Count >= 2)
            {
                int limit = Math.Min(_nearbyEntities.Count, 24);
                for (int i = 0; i < limit - 1; i++)
                {
                    for (int j = i + 1; j < limit; j++)
                    {
                        var ips = IntersectionSolver.FindEntityIntersections(_nearbyEntities[i], _nearbyEntities[j]);
                        for (int k = 0; k < ips.Count; k++)
                        {
                            Consider(ips[k], SnapMode.Intersection, cursorWorld.DistanceTo(ips[k]), 0.95);
                        }
                    }
                }
            }

            return best;
        }
    }
}
