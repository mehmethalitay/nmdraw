using System;
using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public static class IntersectionSolver
    {
        public const double Tolerance = 1e-6;

        #region Analitik İlkel Kesişimler (Line, Circle, Arc)

        public static List<Point2D> IntersectLineLine(
            Point2D a1,
            Point2D a2,
            Point2D b1,
            Point2D b2,
            bool extendA = false,
            bool extendB = false,
            double tolerance = Tolerance)
        {
            var result = new List<Point2D>();

            double dx1 = a2.X - a1.X;
            double dy1 = a2.Y - a1.Y;
            double dx2 = b2.X - b1.X;
            double dy2 = b2.Y - b1.Y;

            double len1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
            double len2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
            if (len1 < tolerance || len2 < tolerance)
                return result;

            double denom = dx1 * dy2 - dy1 * dx2;
            // Ölçekten bağımsız paralellik kontrolü
            if (Math.Abs(denom) <= tolerance * len1 * len2 * 1e-3)
                return result;

            double rx = b1.X - a1.X;
            double ry = b1.Y - a1.Y;

            double t = (rx * dy2 - ry * dx2) / denom;
            double u = (rx * dy1 - ry * dx1) / denom;

            double tTol = tolerance / len1;
            double uTol = tolerance / len2;

            if (!extendA && (t < -tTol || t > 1.0 + tTol))
                return result;
            if (!extendB && (u < -uTol || u > 1.0 + uTol))
                return result;

            if (!extendA) t = Math.Max(0.0, Math.Min(1.0, t));
            result.Add(new Point2D(a1.X + t * dx1, a1.Y + t * dy1));
            return result;
        }

        public static List<Point2D> IntersectLineCircle(
            Point2D p1,
            Point2D p2,
            Point2D center,
            double radius,
            bool extendLine = false,
            double tolerance = Tolerance)
        {
            var result = new List<Point2D>();
            if (radius <= tolerance) return result;

            double dx = p2.X - p1.X;
            double dy = p2.Y - p1.Y;
            double lenSq = dx * dx + dy * dy;
            double len = Math.Sqrt(lenSq);
            if (len < tolerance) return result;

            double ux = dx / len;
            double uy = dy / len;

            // Merkezden doğruya dik izdüşüm
            double fx = center.X - p1.X;
            double fy = center.Y - p1.Y;
            double proj = fx * ux + fy * uy;

            Point2D closestOnInfLine = new Point2D(p1.X + proj * ux, p1.Y + proj * uy);
            double h = center.DistanceTo(closestOnInfLine);

            if (h > radius + tolerance)
                return result;

            var candidates = new List<double>();
            if (Math.Abs(h - radius) <= tolerance)
            {
                candidates.Add(proj);
            }
            else
            {
                double offset = Math.Sqrt(Math.Max(0.0, radius * radius - h * h));
                candidates.Add(proj - offset);
                candidates.Add(proj + offset);
            }

            foreach (double distAlong in candidates)
            {
                if (!extendLine && (distAlong < -tolerance || distAlong > len + tolerance))
                    continue;

                double clamped = extendLine ? distAlong : Math.Max(0.0, Math.Min(len, distAlong));
                AddUniquePoint(result, new Point2D(p1.X + clamped * ux, p1.Y + clamped * uy), tolerance);
            }

            return result;
        }

        public static List<Point2D> IntersectLineArc(
            Point2D p1,
            Point2D p2,
            Point2D center,
            double radius,
            double startAngleDeg,
            double endAngleDeg,
            bool extendLine = false,
            bool extendArc = false,
            double tolerance = Tolerance)
        {
            var circleHits = IntersectLineCircle(p1, p2, center, radius, extendLine, tolerance);
            if (extendArc || circleHits.Count == 0)
                return circleHits;

            double angTolDeg = Math.Max(1e-5, (tolerance / Math.Max(radius, tolerance)) * (180.0 / Math.PI));
            var result = new List<Point2D>();
            foreach (var pt in circleHits)
            {
                double ang = center.AngleToDegrees(pt);
                if (GeometryMath.IsAngleInSweepCCW(ang, startAngleDeg, endAngleDeg, angTolDeg))
                {
                    result.Add(pt);
                }
            }
            return result;
        }

        public static List<Point2D> IntersectCircleCircle(
            Point2D c1,
            double r1,
            Point2D c2,
            double r2,
            double tolerance = Tolerance)
        {
            var result = new List<Point2D>();
            if (r1 <= tolerance || r2 <= tolerance)
                return result;

            double dx = c2.X - c1.X;
            double dy = c2.Y - c1.Y;
            double d = Math.Sqrt(dx * dx + dy * dy);

            // Eş merkezli veya ayrık veya biri diğerinin tamamen içinde
            if (d <= tolerance)
                return result;
            if (d > r1 + r2 + tolerance)
                return result;
            if (d < Math.Abs(r1 - r2) - tolerance)
                return result;

            double ux = dx / d;
            double uy = dy / d;

            // Dıştan veya içten teğet durumları
            if (Math.Abs(d - (r1 + r2)) <= tolerance)
            {
                result.Add(new Point2D(c1.X + ux * r1, c1.Y + uy * r1));
                return result;
            }
            if (Math.Abs(d - Math.Abs(r1 - r2)) <= tolerance)
            {
                double sign = r1 >= r2 ? 1.0 : -1.0;
                result.Add(new Point2D(c1.X + sign * ux * r1, c1.Y + sign * uy * r1));
                return result;
            }

            double a = (r1 * r1 - r2 * r2 + d * d) / (2.0 * d);
            double hSq = r1 * r1 - a * a;
            double h = Math.Sqrt(Math.Max(0.0, hSq));

            double px = c1.X + a * ux;
            double py = c1.Y + a * uy;

            double nx = -uy;
            double ny = ux;

            AddUniquePoint(result, new Point2D(px + h * nx, py + h * ny), tolerance);
            AddUniquePoint(result, new Point2D(px - h * nx, py - h * ny), tolerance);
            return result;
        }

        public static List<Point2D> IntersectCircleArc(
            Point2D circleCenter,
            double circleRadius,
            Point2D arcCenter,
            double arcRadius,
            double arcStartDeg,
            double arcEndDeg,
            bool extendArc = false,
            double tolerance = Tolerance)
        {
            var hits = IntersectCircleCircle(circleCenter, circleRadius, arcCenter, arcRadius, tolerance);
            if (extendArc || hits.Count == 0)
                return hits;

            double angTolDeg = Math.Max(1e-5, (tolerance / Math.Max(arcRadius, tolerance)) * (180.0 / Math.PI));
            var result = new List<Point2D>();
            foreach (var pt in hits)
            {
                if (GeometryMath.IsAngleInSweepCCW(arcCenter.AngleToDegrees(pt), arcStartDeg, arcEndDeg, angTolDeg))
                    result.Add(pt);
            }
            return result;
        }

        public static List<Point2D> IntersectArcArc(
            Point2D c1,
            double r1,
            double s1Deg,
            double e1Deg,
            Point2D c2,
            double r2,
            double s2Deg,
            double e2Deg,
            bool extendFirst = false,
            bool extendSecond = false,
            double tolerance = Tolerance)
        {
            var hits = IntersectCircleCircle(c1, r1, c2, r2, tolerance);
            if (hits.Count == 0)
                return hits;

            double tol1 = Math.Max(1e-5, (tolerance / Math.Max(r1, tolerance)) * (180.0 / Math.PI));
            double tol2 = Math.Max(1e-5, (tolerance / Math.Max(r2, tolerance)) * (180.0 / Math.PI));

            var result = new List<Point2D>();
            foreach (var pt in hits)
            {
                bool ok1 = extendFirst || GeometryMath.IsAngleInSweepCCW(c1.AngleToDegrees(pt), s1Deg, e1Deg, tol1);
                bool ok2 = extendSecond || GeometryMath.IsAngleInSweepCCW(c2.AngleToDegrees(pt), s2Deg, e2Deg, tol2);
                if (ok1 && ok2)
                    result.Add(pt);
            }
            return result;
        }

        #endregion

        #region CadEntity Kesişim Dağıtıcısı

        public static List<Point2D> FindEntityIntersections(
            CadEntity first,
            CadEntity second,
            bool extendFirst = false,
            bool extendSecond = false,
            double tolerance = Tolerance)
        {
            var results = new List<Point2D>();
            if (first == null || second == null || ReferenceEquals(first, second))
                return results;

            var prims1 = ExtractPrimitives(first);
            var prims2 = ExtractPrimitives(second);

            for (int i = 0; i < prims1.Count; i++)
            {
                for (int j = 0; j < prims2.Count; j++)
                {
                    var pts = IntersectPrimitives(prims1[i], prims2[j], extendFirst, extendSecond, tolerance);
                    for (int k = 0; k < pts.Count; k++)
                        AddUniquePoint(results, pts[k], tolerance);
                }
            }

            return results;
        }

        private enum PrimKind { Line, Circle, Arc }

        private struct GeomPrim
        {
            public PrimKind Kind;
            public Point2D P1;
            public Point2D P2;
            public Point2D Center;
            public double Radius;
            public double StartDeg;
            public double EndDeg;
        }

        private static List<GeomPrim> ExtractPrimitives(CadEntity entity)
        {
            var list = new List<GeomPrim>();
            switch (entity)
            {
                case CadLine line:
                    list.Add(new GeomPrim { Kind = PrimKind.Line, P1 = line.Start, P2 = line.End });
                    break;

                case CadCircle circle:
                    list.Add(new GeomPrim { Kind = PrimKind.Circle, Center = circle.Center, Radius = circle.Radius });
                    break;

                case CadArc arc:
                    list.Add(new GeomPrim
                    {
                        Kind = PrimKind.Arc,
                        Center = arc.Center,
                        Radius = arc.Radius,
                        StartDeg = arc.StartAngle,
                        EndDeg = arc.EndAngle
                    });
                    break;

                case CadPolyline poly:
                    int segs = poly.SegmentCount;
                    for (int s = 0; s < segs; s++)
                    {
                        poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                        if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                        {
                            list.Add(new GeomPrim
                            {
                                Kind = PrimKind.Arc,
                                Center = c,
                                Radius = r,
                                StartDeg = sDeg,
                                EndDeg = eDeg
                            });
                        }
                        else
                        {
                            list.Add(new GeomPrim { Kind = PrimKind.Line, P1 = p1, P2 = p2 });
                        }
                    }
                    break;
            }
            return list;
        }

        private static List<Point2D> IntersectPrimitives(
            GeomPrim a,
            GeomPrim b,
            bool extendA,
            bool extendB,
            double tol)
        {
            if (a.Kind == PrimKind.Line && b.Kind == PrimKind.Line)
                return IntersectLineLine(a.P1, a.P2, b.P1, b.P2, extendA, extendB, tol);

            if (a.Kind == PrimKind.Line && b.Kind == PrimKind.Circle)
                return IntersectLineCircle(a.P1, a.P2, b.Center, b.Radius, extendA, tol);

            if (a.Kind == PrimKind.Circle && b.Kind == PrimKind.Line)
                return IntersectLineCircle(b.P1, b.P2, a.Center, a.Radius, extendB, tol);

            if (a.Kind == PrimKind.Line && b.Kind == PrimKind.Arc)
                return IntersectLineArc(a.P1, a.P2, b.Center, b.Radius, b.StartDeg, b.EndDeg, extendA, extendB, tol);

            if (a.Kind == PrimKind.Arc && b.Kind == PrimKind.Line)
                return IntersectLineArc(b.P1, b.P2, a.Center, a.Radius, a.StartDeg, a.EndDeg, extendB, extendA, tol);

            if (a.Kind == PrimKind.Circle && b.Kind == PrimKind.Circle)
                return IntersectCircleCircle(a.Center, a.Radius, b.Center, b.Radius, tol);

            if (a.Kind == PrimKind.Circle && b.Kind == PrimKind.Arc)
                return IntersectCircleArc(a.Center, a.Radius, b.Center, b.Radius, b.StartDeg, b.EndDeg, extendB, tol);

            if (a.Kind == PrimKind.Arc && b.Kind == PrimKind.Circle)
                return IntersectCircleArc(b.Center, b.Radius, a.Center, a.Radius, a.StartDeg, a.EndDeg, extendA, tol);

            if (a.Kind == PrimKind.Arc && b.Kind == PrimKind.Arc)
                return IntersectArcArc(a.Center, a.Radius, a.StartDeg, a.EndDeg, b.Center, b.Radius, b.StartDeg, b.EndDeg, extendA, extendB, tol);

            return new List<Point2D>();
        }

        #endregion

        #region SplitEntityAtPoints (Trim ve Bölme Altyapısı)

        /// <summary>
        /// Verilen kesişim noktalarının nesne üzerindeki parametrik konumunu (t veya açı) hesaplayarak
        /// nesneyi sıralı alt parçalara böler.
        /// </summary>
        public static List<CadEntity> SplitEntityAtPoints(
            CadEntity entity,
            IEnumerable<Point2D> splitPoints,
            double tolerance = Tolerance)
        {
            var result = new List<CadEntity>();
            if (entity == null) return result;
            if (splitPoints == null)
            {
                result.Add(entity.Clone());
                return result;
            }

            switch (entity)
            {
                case CadLine line:
                    return SplitLine(line, splitPoints, tolerance);

                case CadArc arc:
                    return SplitArc(arc, splitPoints, tolerance);

                case CadCircle circle:
                    return SplitCircle(circle, splitPoints, tolerance);

                case CadPolyline poly:
                    return SplitPolyline(poly, splitPoints, tolerance);

                default:
                    result.Add(entity.Clone());
                    return result;
            }
        }

        public static double GetLineParameter(CadLine line, Point2D point)
        {
            double dx = line.End.X - line.Start.X;
            double dy = line.End.Y - line.Start.Y;
            double lenSq = dx * dx + dy * dy;
            if (lenSq <= Tolerance * Tolerance) return 0.0;
            return ((point.X - line.Start.X) * dx + (point.Y - line.Start.Y) * dy) / lenSq;
        }

        private static List<CadEntity> SplitLine(CadLine line, IEnumerable<Point2D> splitPoints, double tol)
        {
            double len = line.Length;
            if (len <= tol)
                return new List<CadEntity> { line.Clone() };

            var validParams = new List<double>();
            foreach (var pt in splitPoints)
            {
                double dist = GeometryMath.DistancePointToSegment(pt, line.Start, line.End, out Point2D proj);
                if (dist > tol * 20.0) continue;
                if (proj.DistanceTo(line.Start) <= tol || proj.DistanceTo(line.End) <= tol)
                    continue;

                double t = GetLineParameter(line, proj);
                if (t > 0.0 && t < 1.0)
                    validParams.Add(t);
            }

            if (validParams.Count == 0)
                return new List<CadEntity> { line.Clone() };

            validParams.Sort();

            var orderedPts = new List<Point2D> { line.Start };
            foreach (double t in validParams)
            {
                Point2D p = new Point2D(
                    line.Start.X + t * (line.End.X - line.Start.X),
                    line.Start.Y + t * (line.End.Y - line.Start.Y));

                if (p.DistanceTo(orderedPts[orderedPts.Count - 1]) > tol && p.DistanceTo(line.End) > tol)
                    orderedPts.Add(p);
            }
            orderedPts.Add(line.End);

            var pieces = new List<CadEntity>();
            for (int i = 0; i < orderedPts.Count - 1; i++)
            {
                if (orderedPts[i].DistanceTo(orderedPts[i + 1]) <= tol) continue;
                var seg = new CadLine(orderedPts[i], orderedPts[i + 1])
                {
                    Layer = line.Layer,
                    Color = line.Color,
                    LineType = line.LineType
                };
                pieces.Add(seg);
            }
            return pieces;
        }

        private static List<CadEntity> SplitArc(CadArc arc, IEnumerable<Point2D> splitPoints, double tol)
        {
            double sweep = arc.SweepAngle;
            double startNorm = GeometryMath.NormalizeAngleDegrees(arc.StartAngle);
            double angTolDeg = Math.Max(1e-5, (tol / Math.Max(arc.Radius, tol)) * (180.0 / Math.PI));

            var sweepOffsets = new List<double>();
            foreach (var pt in splitPoints)
            {
                if (Math.Abs(arc.Center.DistanceTo(pt) - arc.Radius) > tol * 20.0)
                    continue;

                double ang = arc.Center.AngleToDegrees(pt);
                if (!GeometryMath.IsAngleInSweepCCW(ang, startNorm, arc.EndAngle, angTolDeg))
                    continue;

                Point2D onArc = Point2D.Polar(arc.Center, arc.Radius, ang);
                if (onArc.DistanceTo(arc.StartPoint) <= tol || onArc.DistanceTo(arc.EndPoint) <= tol)
                    continue;

                double delta = ang - startNorm;
                if (delta < 0.0) delta += 360.0;
                if (delta > angTolDeg && delta < sweep - angTolDeg)
                    sweepOffsets.Add(delta);
            }

            if (sweepOffsets.Count == 0)
                return new List<CadEntity> { arc.Clone() };

            sweepOffsets.Sort();

            var uniqueOffsets = new List<double> { 0.0 };
            foreach (double d in sweepOffsets)
            {
                if (Math.Abs(d - uniqueOffsets[uniqueOffsets.Count - 1]) > angTolDeg)
                    uniqueOffsets.Add(d);
            }
            uniqueOffsets.Add(sweep);

            var pieces = new List<CadEntity>();
            for (int i = 0; i < uniqueOffsets.Count - 1; i++)
            {
                double sDeg = GeometryMath.NormalizeAngleDegrees(startNorm + uniqueOffsets[i]);
                double eDeg = GeometryMath.NormalizeAngleDegrees(startNorm + uniqueOffsets[i + 1]);
                var subArc = new CadArc(arc.Center, arc.Radius, sDeg, eDeg)
                {
                    Layer = arc.Layer,
                    Color = arc.Color,
                    LineType = arc.LineType
                };
                if (subArc.ArcLength > tol)
                    pieces.Add(subArc);
            }

            return pieces;
        }

        private static List<CadEntity> SplitCircle(CadCircle circle, IEnumerable<Point2D> splitPoints, double tol)
        {
            double angTolDeg = Math.Max(1e-5, (tol / Math.Max(circle.Radius, tol)) * (180.0 / Math.PI));
            var angles = new List<double>();

            foreach (var pt in splitPoints)
            {
                if (Math.Abs(circle.Center.DistanceTo(pt) - circle.Radius) > tol * 20.0)
                    continue;

                angles.Add(circle.Center.AngleToDegrees(pt));
            }

            angles.Sort();
            var uniqueAngles = new List<double>();
            foreach (double a in angles)
            {
                if (uniqueAngles.Count == 0)
                {
                    uniqueAngles.Add(a);
                }
                else if (Math.Abs(a - uniqueAngles[uniqueAngles.Count - 1]) > angTolDeg &&
                         Math.Abs((a - 360.0) - uniqueAngles[0]) > angTolDeg)
                {
                    uniqueAngles.Add(a);
                }
            }

            // Bir çemberi bölmek için en az 2 kesişim noktası gerekir
            if (uniqueAngles.Count < 2)
                return new List<CadEntity> { circle.Clone() };

            var arcs = new List<CadEntity>();
            for (int i = 0; i < uniqueAngles.Count; i++)
            {
                double s = uniqueAngles[i];
                double e = uniqueAngles[(i + 1) % uniqueAngles.Count];
                var subArc = new CadArc(circle.Center, circle.Radius, s, e)
                {
                    Layer = circle.Layer,
                    Color = circle.Color,
                    LineType = circle.LineType
                };
                if (subArc.ArcLength > tol)
                    arcs.Add(subArc);
            }
            return arcs;
        }

        private static List<CadEntity> SplitPolyline(CadPolyline poly, IEnumerable<Point2D> splitPoints, double tol)
        {
            // Polyline'ı temel segmentlerine ayır ve kesişen segmentleri böl.
            // Çok segmentli bir Polyline dıştan kesilmese bile kendi köşe noktaları doğal sınır olduğundan
            // tüm segmentler ayrı parçalar olarak döndürülür (böylece herhangi bir kenarı tek başına trimlenebilir!).
            var allPieces = new List<CadEntity>();
            int segCount = poly.SegmentCount;
            if (segCount == 0)
                return allPieces;

            for (int s = 0; s < segCount; s++)
            {
                poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                if (p1.DistanceTo(p2) <= tol)
                    continue;

                CadEntity segEntity;
                if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                {
                    segEntity = new CadArc(c, r, sDeg, eDeg)
                    {
                        Layer = poly.Layer,
                        Color = poly.Color,
                        LineType = poly.LineType
                    };
                }
                else
                {
                    segEntity = new CadLine(p1, p2)
                    {
                        Layer = poly.Layer,
                        Color = poly.Color,
                        LineType = poly.LineType
                    };
                }

                var sub = SplitEntityAtPoints(segEntity, splitPoints, tol);
                allPieces.AddRange(sub);
            }

            return allPieces;
        }

        public static void AddUniquePoint(List<Point2D> list, Point2D candidate, double tolerance = Tolerance)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].DistanceTo(candidate) <= tolerance)
                    return;
            }
            list.Add(candidate);
        }

        #endregion
    }
}
