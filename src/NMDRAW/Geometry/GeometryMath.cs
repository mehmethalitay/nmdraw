using System;

namespace NMDRAW.Geometry
{
    public static class GeometryMath
    {
        public const double Epsilon = 1e-6;

        public static double NormalizeAngleDegrees(double angleDeg)
        {
            double a = angleDeg % 360.0;
            if (a < 0.0) a += 360.0;
            return a;
        }

        /// <summary>
        /// CAD/DXF yay yönü saatin tersi (CCW) olarak StartAngle -> EndAngle aralığındadır.
        /// </summary>
        public static double GetSweepDegreesCCW(double startDeg, double endDeg)
        {
            double s = NormalizeAngleDegrees(startDeg);
            double e = NormalizeAngleDegrees(endDeg);
            double sweep = e - s;
            if (sweep <= Epsilon)
                sweep += 360.0;
            return sweep;
        }

        public static bool IsAngleInSweepCCW(double testDeg, double startDeg, double endDeg, double toleranceDeg = 1e-4)
        {
            double s = NormalizeAngleDegrees(startDeg);
            double t = NormalizeAngleDegrees(testDeg);
            double sweep = GetSweepDegreesCCW(startDeg, endDeg);

            double delta = t - s;
            if (delta < -toleranceDeg)
                delta += 360.0;

            return delta >= -toleranceDeg && delta <= sweep + toleranceDeg;
        }

        public static Point2D ApplyOrtho(Point2D basePoint, Point2D cursorPoint)
        {
            double dx = cursorPoint.X - basePoint.X;
            double dy = cursorPoint.Y - basePoint.Y;
            if (Math.Abs(dx) >= Math.Abs(dy))
                return new Point2D(cursorPoint.X, basePoint.Y);
            return new Point2D(basePoint.X, cursorPoint.Y);
        }

        public static double DistancePointToSegment(Point2D p, Point2D a, Point2D b, out Point2D closest)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-12)
            {
                closest = a;
                return p.DistanceTo(a);
            }

            double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;

            closest = new Point2D(a.X + t * dx, a.Y + t * dy);
            return p.DistanceTo(closest);
        }

        public static double DistancePointToArc(
            Point2D p,
            Point2D center,
            double radius,
            double startAngleDeg,
            double endAngleDeg,
            out Point2D closest)
        {
            double distToCenter = center.DistanceTo(p);
            if (distToCenter > 1e-9)
            {
                double angle = center.AngleToDegrees(p);
                if (IsAngleInSweepCCW(angle, startAngleDeg, endAngleDeg))
                {
                    closest = Point2D.Polar(center, radius, angle);
                    return Math.Abs(distToCenter - radius);
                }
            }

            Point2D startPt = Point2D.Polar(center, radius, startAngleDeg);
            Point2D endPt = Point2D.Polar(center, radius, endAngleDeg);
            double dStart = p.DistanceTo(startPt);
            double dEnd = p.DistanceTo(endPt);
            if (dStart <= dEnd)
            {
                closest = startPt;
                return dStart;
            }
            closest = endPt;
            return dEnd;
        }

        public static bool TryArcFrom3Points(
            Point2D p1,
            Point2D p2,
            Point2D p3,
            out Point2D center,
            out double radius,
            out double startAngleDeg,
            out double endAngleDeg)
        {
            center = Point2D.Zero;
            radius = 0.0;
            startAngleDeg = 0.0;
            endAngleDeg = 0.0;

            double ax = p1.X, ay = p1.Y;
            double bx = p2.X, by = p2.Y;
            double cx = p3.X, cy = p3.Y;

            double d = 2.0 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            if (Math.Abs(d) < 1e-7)
                return false;

            double aSq = ax * ax + ay * ay;
            double bSq = bx * bx + by * by;
            double cSq = cx * cx + cy * cy;

            double ux = (aSq * (by - cy) + bSq * (cy - ay) + cSq * (ay - by)) / d;
            double uy = (aSq * (cx - bx) + bSq * (ax - cx) + cSq * (bx - ax)) / d;

            center = new Point2D(ux, uy);
            radius = center.DistanceTo(p1);
            if (radius < 1e-6 || radius > 1e8)
                return false;

            double a1 = center.AngleToDegrees(p1);
            double a2 = center.AngleToDegrees(p2);
            double a3 = center.AngleToDegrees(p3);

            if (IsAngleInSweepCCW(a2, a1, a3))
            {
                startAngleDeg = a1;
                endAngleDeg = a3;
            }
            else
            {
                startAngleDeg = a3;
                endAngleDeg = a1;
            }

            return true;
        }

        /// <summary>
        /// DXF LWPOLYLINE Bulge değerini merkez/yarıçap/açı yayına dönüştürür.
        /// </summary>
        public static bool TryBulgeToArc(
            Point2D p1,
            Point2D p2,
            double bulge,
            out Point2D center,
            out double radius,
            out double startAngleDeg,
            out double endAngleDeg)
        {
            center = Point2D.Zero;
            radius = 0.0;
            startAngleDeg = 0.0;
            endAngleDeg = 0.0;

            if (Math.Abs(bulge) < 1e-7)
                return false;

            double chord = p1.DistanceTo(p2);
            if (chord < 1e-9)
                return false;

            double b = bulge;
            radius = chord * (1.0 + b * b) / (4.0 * Math.Abs(b));

            Point2D mid = Point2D.Midpoint(p1, p2);
            double dx = (p2.X - p1.X) / chord;
            double dy = (p2.Y - p1.Y) / chord;

            // Sol normal (-dy, dx)
            double nx = -dy;
            double ny = dx;

            double distToCenter = chord * (1.0 - b * b) / (4.0 * b);
            center = new Point2D(mid.X + nx * distToCenter, mid.Y + ny * distToCenter);

            double a1 = center.AngleToDegrees(p1);
            double a2 = center.AngleToDegrees(p2);

            if (b > 0)
            {
                startAngleDeg = a1;
                endAngleDeg = a2;
            }
            else
            {
                startAngleDeg = a2;
                endAngleDeg = a1;
            }

            return true;
        }

        public static BoundingBox2D GetArcBoundingBox(Point2D center, double radius, double startAngleDeg, double endAngleDeg)
        {
            Point2D pStart = Point2D.Polar(center, radius, startAngleDeg);
            Point2D pEnd = Point2D.Polar(center, radius, endAngleDeg);
            var box = new BoundingBox2D(pStart, pEnd);

            double[] cardinals = { 0.0, 90.0, 180.0, 270.0 };
            foreach (double c in cardinals)
            {
                if (IsAngleInSweepCCW(c, startAngleDeg, endAngleDeg))
                {
                    box.Include(Point2D.Polar(center, radius, c));
                }
            }
            return box;
        }

        public static bool SegmentIntersectsBox(Point2D a, Point2D b, BoundingBox2D box)
        {
            if (box.Contains(a) || box.Contains(b))
                return true;

            Point2D bl = new Point2D(box.MinX, box.MinY);
            Point2D br = new Point2D(box.MaxX, box.MinY);
            Point2D tr = new Point2D(box.MaxX, box.MaxY);
            Point2D tl = new Point2D(box.MinX, box.MaxY);

            return SegmentsIntersect(a, b, bl, br) ||
                   SegmentsIntersect(a, b, br, tr) ||
                   SegmentsIntersect(a, b, tr, tl) ||
                   SegmentsIntersect(a, b, tl, bl);
        }

        public static bool SegmentsIntersect(Point2D p1, Point2D p2, Point2D p3, Point2D p4)
        {
            double d1 = Cross(p3, p4, p1);
            double d2 = Cross(p3, p4, p2);
            double d3 = Cross(p1, p2, p3);
            double d4 = Cross(p1, p2, p4);

            if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) &&
                ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))
                return true;

            if (Math.Abs(d1) < Epsilon && OnSegment(p3, p4, p1)) return true;
            if (Math.Abs(d2) < Epsilon && OnSegment(p3, p4, p2)) return true;
            if (Math.Abs(d3) < Epsilon && OnSegment(p1, p2, p3)) return true;
            if (Math.Abs(d4) < Epsilon && OnSegment(p1, p2, p4)) return true;

            return false;
        }

        private static double Cross(Point2D a, Point2D b, Point2D c)
        {
            return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        }

        private static bool OnSegment(Point2D a, Point2D b, Point2D p)
        {
            return p.X >= Math.Min(a.X, b.X) - Epsilon && p.X <= Math.Max(a.X, b.X) + Epsilon &&
                   p.Y >= Math.Min(a.Y, b.Y) - Epsilon && p.Y <= Math.Max(a.Y, b.Y) + Epsilon;
        }

        /// <summary>
        /// Dünya koordinatlarında (+Y yukarı) işaretli poligon alanı: Negatif = Saat yönü (CW), Pozitif = Saatin tersi (CCW).
        /// </summary>
        public static double GetSignedPolygonArea(System.Collections.Generic.IReadOnlyList<Point2D> poly)
        {
            if (poly == null || poly.Count < 3) return 0.0;
            double sum = 0.0;
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                Point2D p1 = poly[i];
                Point2D p2 = poly[(i + 1) % n];
                sum += (p1.X * p2.Y - p2.X * p1.Y);
            }
            return sum * 0.5;
        }

        public static bool IsPointInPolygon(Point2D pt, System.Collections.Generic.IReadOnlyList<Point2D> poly)
        {
            if (poly == null || poly.Count < 3) return false;
            bool inside = false;
            int n = poly.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Point2D pi = poly[i];
                Point2D pj = poly[j];
                bool intersect = ((pi.Y > pt.Y) != (pj.Y > pt.Y)) &&
                                 (pt.X < (pj.X - pi.X) * (pt.Y - pi.Y) / ((pj.Y - pi.Y) + 1e-30) + pi.X);
                if (intersect)
                    inside = !inside;
            }
            return inside;
        }

        public static bool SegmentIntersectsPolygonEdges(Point2D a, Point2D b, System.Collections.Generic.IReadOnlyList<Point2D> poly)
        {
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                Point2D p1 = poly[i];
                Point2D p2 = poly[(i + 1) % n];
                if (SegmentsIntersect(a, b, p1, p2))
                    return true;
            }
            return false;
        }
    }
}
