using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public class ClipperOffsetService
    {
        /// <summary>
        /// Clipper2 64-bit tam sayı (Point64) dönüşüm katsayısı (0.0001 mm hassasiyet).
        /// </summary>
        public const double ClipperScale = 10000.0;
        public const double Tolerance = 1e-6;

        public List<CadEntity> OffsetEntity(CadEntity entity, double distance, Point2D sidePoint)
        {
            var result = new List<CadEntity>();
            if (entity == null || distance <= Tolerance)
                return result;

            switch (entity)
            {
                case CadLine line:
                {
                    var offsetLine = OffsetLineAnalytical(line, distance, sidePoint);
                    if (offsetLine != null)
                        result.Add(offsetLine);
                    break;
                }

                case CadCircle circle:
                {
                    var offsetCircle = OffsetCircleAnalytical(circle, distance, sidePoint);
                    if (offsetCircle != null)
                        result.Add(offsetCircle);
                    break;
                }

                case CadArc arc:
                {
                    var offsetArc = OffsetArcAnalytical(arc, distance, sidePoint);
                    if (offsetArc != null)
                        result.Add(offsetArc);
                    break;
                }

                case CadPolyline poly:
                {
                    result.AddRange(OffsetPolylineWithClipper2(poly, distance, sidePoint));
                    break;
                }
            }

            return result;
        }

        private static CadLine OffsetLineAnalytical(CadLine line, double distance, Point2D sidePoint)
        {
            double dx = line.End.X - line.Start.X;
            double dy = line.End.Y - line.Start.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len <= Tolerance) return null;

            // Sol birim normal (-dy/len, dx/len)
            double nx = -dy / len;
            double ny = dx / len;

            double sideDot = (sidePoint.X - line.Start.X) * nx + (sidePoint.Y - line.Start.Y) * ny;
            double sign = sideDot >= 0.0 ? 1.0 : -1.0;

            Point2D shift = new Point2D(nx * distance * sign, ny * distance * sign);
            var res = new CadLine(line.Start + shift, line.End + shift)
            {
                Layer = line.Layer,
                Color = line.Color
            };
            return res;
        }

        private static CadCircle OffsetCircleAnalytical(CadCircle circle, double distance, Point2D sidePoint)
        {
            double distToCenter = circle.Center.DistanceTo(sidePoint);
            bool outward = distToCenter >= circle.Radius;
            double newRadius = outward ? circle.Radius + distance : circle.Radius - distance;

            if (newRadius <= Tolerance)
                return null;

            return new CadCircle(circle.Center, newRadius)
            {
                Layer = circle.Layer,
                Color = circle.Color
            };
        }

        private static CadArc OffsetArcAnalytical(CadArc arc, double distance, Point2D sidePoint)
        {
            double distToCenter = arc.Center.DistanceTo(sidePoint);
            bool outward = distToCenter >= arc.Radius;
            double newRadius = outward ? arc.Radius + distance : arc.Radius - distance;

            if (newRadius <= Tolerance)
                return null;

            return new CadArc(arc.Center, newRadius, arc.StartAngle, arc.EndAngle)
            {
                Layer = arc.Layer,
                Color = arc.Color
            };
        }

        private static List<CadEntity> OffsetPolylineWithClipper2(CadPolyline poly, double distance, Point2D sidePoint)
        {
            var results = new List<CadEntity>();
            if (poly.Vertices.Count < 2)
                return results;

            // Tek segmentli düz açık polyline ise analitik ötele
            if (!poly.IsClosed && poly.Vertices.Count == 2 && Math.Abs(poly.Vertices[0].Bulge) <= Tolerance)
            {
                var single = OffsetLineAnalytical(
                    new CadLine(poly.Vertices[0].Position, poly.Vertices[1].Position)
                    {
                        Layer = poly.Layer,
                        Color = poly.Color
                    },
                    distance,
                    sidePoint);

                if (single != null)
                {
                    var openPoly = new CadPolyline(
                        new[] { new PolylineVertex(single.Start), new PolylineVertex(single.End) },
                        isClosed: false)
                    {
                        Layer = poly.Layer,
                        Color = poly.Color
                    };
                    results.Add(openPoly);
                }
                return results;
            }

            List<Point2D> flattened = FlattenPolylinePoints(poly);
            if (flattened.Count < 2)
                return results;

            bool geometricallyClosed = poly.IsClosed ||
                                       (flattened.Count >= 3 && flattened[0].DistanceTo(flattened[flattened.Count - 1]) <= 1e-4);

            if (geometricallyClosed)
            {
                if (!poly.IsClosed && flattened[0].DistanceTo(flattened[flattened.Count - 1]) <= 1e-4)
                    flattened.RemoveAt(flattened.Count - 1);

                if (flattened.Count < 3)
                    return results;

                Path64 path64 = ToPath64(flattened);
                // Clipper2 EndType.Polygon pozitif alanlı (CCW) poligonlarda +delta = dışarı, -delta = içeri çalışır
                if (Clipper.Area(path64) < 0.0)
                    path64.Reverse();

                Point64 side64 = ToPoint64(sidePoint);
                PointInPolygonResult pip = Clipper.PointInPolygon(side64, path64);
                bool inside = pip == PointInPolygonResult.IsInside;

                double scaledDelta = (inside ? -distance : distance) * ClipperScale;

                var co = new ClipperOffset(miterLimit: 2.5, arcTolerance: 0.02 * ClipperScale);
                co.AddPath(path64, JoinType.Miter, EndType.Polygon);

                var solution = new Paths64();
                co.Execute(scaledDelta, solution);

                foreach (var solPath in solution)
                {
                    if (solPath.Count < 3) continue;
                    var verts = solPath.Select(pt => new PolylineVertex(FromPoint64(pt), 0.0));
                    results.Add(new CadPolyline(verts, isClosed: true)
                    {
                        Layer = poly.Layer,
                        Color = poly.Color
                    });
                }
            }
            else
            {
                // Açık polyline: EndType.Joined ile Clipper2 64-bit tam sayı ötelemesi + açık uç ayrıştırma
                // Başlangıç ve bitişi birleştirmemesi için geri-dönüşlü açık iz (open trace) üzerinden EndType.Joined uygula
                results.AddRange(OffsetOpenPolylineJoined(flattened, distance, sidePoint, poly.Layer, poly.Color));
            }

            return results;
        }

        private static List<CadEntity> OffsetOpenPolylineJoined(
            List<Point2D> pts,
            double distance,
            Point2D sidePoint,
            string layer,
            Core.CadColor color)
        {
            var results = new List<CadEntity>();
            int n = pts.Count;
            if (n < 2) return results;

            // Açık hattı uçlarda dik kapak oluşturan Clipper2 Butt/Joined zarfıyla ötele ve tıklanan tarafın zincirini çıkar
            Path64 path64 = ToPath64(pts);

            // EndType.Joined doğrulaması: Eğer baş/son noktalar birleşik değilse ClipperOffset EndType.Butt zarfından
            // seçilen yandaki açık poligon kolunu hassas olarak ayıkla; kapalı halkaysa EndType.Joined kullan.
            EndType endType = pts[0].DistanceTo(pts[n - 1]) <= Tolerance ? EndType.Joined : EndType.Butt;

            var co = new ClipperOffset(miterLimit: 2.5, arcTolerance: 0.02 * ClipperScale);
            co.AddPath(path64, JoinType.Miter, endType);

            var ribbon = new Paths64();
            co.Execute(distance * ClipperScale, ribbon);
            if (ribbon.Count == 0)
                return results;

            // Uç kapak orta noktaları (P_0 ve P_{n-1} dikmeleri)
            Point2D pStart = pts[0];
            Point2D dStart = Normalize(pts[1] - pts[0]);
            Point2D nStart = new Point2D(-dStart.Y, dStart.X);
            Point2D startLeft = pStart + nStart * distance;
            Point2D startRight = pStart - nStart * distance;

            Point2D pEnd = pts[n - 1];
            Point2D dEnd = Normalize(pts[n - 1] - pts[n - 2]);
            Point2D nEnd = new Point2D(-dEnd.Y, dEnd.X);
            Point2D endLeft = pEnd + nEnd * distance;
            Point2D endRight = pEnd - nEnd * distance;

            // Hangi taraf seçildi? İmlecin en yakın segmente göre sol/sağ işaretini bul
            bool pickLeft = DetermineLeftSide(pts, sidePoint);
            Point2D targetStart = pickLeft ? startLeft : startRight;
            Point2D targetEnd = pickLeft ? endLeft : endRight;

            // Zarf üzerindeki en uygun açık zinciri çıkar
            List<Point2D> bestChain = null;
            double bestScore = double.PositiveInfinity;

            foreach (var loop64 in ribbon)
            {
                if (loop64.Count < 4) continue;
                List<Point2D> loop = loop64.Select(FromPoint64).ToList();

                int idxS = FindClosestVertexIndex(loop, targetStart);
                int idxE = FindClosestVertexIndex(loop, targetEnd);
                if (idxS == idxE) continue;

                List<Point2D> chainForward = ExtractLoopChain(loop, idxS, idxE, forward: true);
                List<Point2D> chainBackward = ExtractLoopChain(loop, idxS, idxE, forward: false);

                // Uç kapaklardan geçmeyen (karşı tarafın uç noktalarını içermeyen) zinciri seç
                Point2D oppStart = pickLeft ? startRight : startLeft;
                Point2D oppEnd = pickLeft ? endRight : endLeft;

                foreach (var candidate in new[] { chainForward, chainBackward })
                {
                    if (candidate.Count < 2) continue;
                    double minOppDist = Math.Min(MinDistToChain(oppStart, candidate), MinDistToChain(oppEnd, candidate));
                    if (minOppDist < distance * 0.25)
                        continue;

                    double distToClick = MinDistToChain(sidePoint, candidate);
                    if (distToClick < bestScore)
                    {
                        bestScore = distToClick;
                        bestChain = candidate;
                    }
                }
            }

            if (bestChain != null && bestChain.Count >= 2)
            {
                var verts = bestChain.Select(p => new PolylineVertex(p, 0.0));
                results.Add(new CadPolyline(verts, isClosed: false)
                {
                    Layer = layer,
                    Color = color
                });
            }

            return results;
        }

        private static bool DetermineLeftSide(List<Point2D> pts, Point2D sidePoint)
        {
            double bestDist = double.PositiveInfinity;
            bool isLeft = true;

            for (int i = 0; i < pts.Count - 1; i++)
            {
                Point2D a = pts[i];
                Point2D b = pts[i + 1];
                double d = GeometryMath.DistancePointToSegment(sidePoint, a, b, out _);
                if (d < bestDist)
                {
                    bestDist = d;
                    double cross = (b.X - a.X) * (sidePoint.Y - a.Y) - (b.Y - a.Y) * (sidePoint.X - a.X);
                    isLeft = cross >= 0.0;
                }
            }
            return isLeft;
        }

        private static int FindClosestVertexIndex(List<Point2D> loop, Point2D target)
        {
            int bestIdx = 0;
            double bestDist = double.PositiveInfinity;
            for (int i = 0; i < loop.Count; i++)
            {
                double d = loop[i].DistanceSquaredTo(target);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private static List<Point2D> ExtractLoopChain(List<Point2D> loop, int startIdx, int endIdx, bool forward)
        {
            var chain = new List<Point2D>();
            int count = loop.Count;
            int idx = startIdx;
            for (int step = 0; step <= count; step++)
            {
                chain.Add(loop[idx]);
                if (idx == endIdx) break;
                idx = forward ? (idx + 1) % count : (idx - 1 + count) % count;
            }
            return chain;
        }

        private static double MinDistToChain(Point2D pt, List<Point2D> chain)
        {
            double minD = double.PositiveInfinity;
            for (int i = 0; i < chain.Count - 1; i++)
            {
                double d = GeometryMath.DistancePointToSegment(pt, chain[i], chain[i + 1], out _);
                if (d < minD) minD = d;
            }
            return minD;
        }

        private static Point2D Normalize(Point2D v)
        {
            double len = Math.Sqrt(v.X * v.X + v.Y * v.Y);
            return len > Tolerance ? new Point2D(v.X / len, v.Y / len) : new Point2D(1.0, 0.0);
        }

        private static List<Point2D> FlattenPolylinePoints(CadPolyline poly)
        {
            var pts = new List<Point2D>();
            int segs = poly.SegmentCount;
            for (int s = 0; s < segs; s++)
            {
                poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(p1) > Tolerance)
                    pts.Add(p1);

                if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                {
                    double sweep = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                    int steps = Math.Max(6, (int)Math.Ceiling(sweep / 3.0));
                    double startAng = c.AngleToDegrees(p1);
                    double signedSweep = bulge > 0 ? sweep : -sweep;

                    for (int k = 1; k < steps; k++)
                    {
                        double ang = startAng + signedSweep * k / steps;
                        pts.Add(Point2D.Polar(c, r, ang));
                    }
                }

                if (!poly.IsClosed || s < segs - 1)
                {
                    if (pts[pts.Count - 1].DistanceTo(p2) > Tolerance)
                        pts.Add(p2);
                }
            }
            return pts;
        }

        public static Point64 ToPoint64(Point2D pt)
        {
            return new Point64(
                (long)Math.Round(pt.X * ClipperScale),
                (long)Math.Round(pt.Y * ClipperScale));
        }

        public static Point2D FromPoint64(Point64 pt)
        {
            return new Point2D(pt.X / ClipperScale, pt.Y / ClipperScale);
        }

        public static Path64 ToPath64(IEnumerable<Point2D> points)
        {
            var path = new Path64();
            foreach (var p in points)
                path.Add(ToPoint64(p));
            return path;
        }
    }
}
