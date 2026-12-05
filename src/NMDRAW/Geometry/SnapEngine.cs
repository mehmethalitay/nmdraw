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

            var entities = document.Entities;
            var nearbyEntities = (ActiveModes & SnapMode.Intersection) != 0
                ? new List<CadEntity>()
                : null;

            for (int i = 0; i < entities.Count; i++)
            {
                var entity = entities[i];

                if (nearbyEntities != null && !(entity is CadText) && !(entity is CadDimension))
                {
                    double distToEnt = entity.DistanceTo(cursorWorld, out _);
                    if (distToEnt <= maxWorldDist * 2.0)
                        nearbyEntities.Add(entity);
                }

                switch (entity)
                {
                    case CadLine line:
                        Consider(line.Start, SnapMode.Endpoint, cursorWorld.DistanceTo(line.Start), 0.80);
                        Consider(line.End, SnapMode.Endpoint, cursorWorld.DistanceTo(line.End), 0.80);
                        Consider(line.Midpoint, SnapMode.Midpoint, cursorWorld.DistanceTo(line.Midpoint), 1.0);
                        break;

                    case CadPolyline poly:
                        for (int v = 0; v < poly.Vertices.Count; v++)
                        {
                            var vp = poly.Vertices[v].Position;
                            Consider(vp, SnapMode.Endpoint, cursorWorld.DistanceTo(vp), 0.80);
                        }

                        int segCount = poly.SegmentCount;
                        for (int s = 0; s < segCount; s++)
                        {
                            poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                            if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                            {
                                double sweep = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                                Point2D arcMid = Point2D.Polar(c, r, sDeg + sweep * 0.5);
                                Consider(arcMid, SnapMode.Midpoint, cursorWorld.DistanceTo(arcMid), 1.0);
                                Consider(c, SnapMode.Center, cursorWorld.DistanceTo(c), 1.05);
                            }
                            else
                            {
                                Point2D mid = Point2D.Midpoint(p1, p2);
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

            // İmleç yakınındaki tüm nesne çiftlerinin analitik kesişimlerini kontrol et (Line, Arc, Circle, Polyline)
            if (nearbyEntities != null && nearbyEntities.Count >= 2)
            {
                for (int i = 0; i < nearbyEntities.Count - 1; i++)
                {
                    for (int j = i + 1; j < nearbyEntities.Count; j++)
                    {
                        var ips = IntersectionSolver.FindEntityIntersections(nearbyEntities[i], nearbyEntities[j]);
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
