using System;
using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public class OverkillResult
    {
        public List<CadEntity> RemovedEntities { get; } = new List<CadEntity>();
        public List<CadEntity> AddedEntities { get; } = new List<CadEntity>();
        public int CleanedCount { get; set; }
    }

    public class OverkillEngine
    {
        public const double DefaultTolerance = 0.01;

        public OverkillResult Execute(IEnumerable<CadEntity> targetEntities, double tolerance = DefaultTolerance)
        {
            var result = new OverkillResult();
            if (targetEntities == null) return result;

            double tol = Math.Max(1e-6, tolerance);
            var inputList = targetEntities.Where(e => e != null).ToList();
            if (inputList.Count == 0) return result;

            // 0. Sıfır uzunluklu / dejenere nesneleri temizle
            var validEntities = new List<CadEntity>(inputList.Count);
            foreach (var ent in inputList)
            {
                if (IsDegenerate(ent, tol))
                {
                    result.RemovedEntities.Add(ent);
                    result.CleanedCount++;
                }
                else
                {
                    validEntities.Add(ent);
                }
            }

            // 1. Birebir kopya (Duplicate) Circle, Polyline, Line ve Arc nesnelerini temizle
            var keptCircles = CleanDuplicateCircles(validEntities.OfType<CadCircle>().ToList(), tol, result);
            var keptPolylines = CleanDuplicatePolylines(validEntities.OfType<CadPolyline>().ToList(), tol, result);
            var uniqueLines = CleanDuplicateLines(validEntities.OfType<CadLine>().ToList(), keptPolylines, tol, result);
            var uniqueArcs = CleanDuplicateArcs(validEntities.OfType<CadArc>().ToList(), keptCircles, tol, result);

            // 2. Kolineer (aynı doğrultuda) ve çakışan / uç uca dokunan CadLine parçalarını tek en uzun CadLine yap
            MergeCollinearLines(uniqueLines, tol, result);

            // 3. Eş merkezli, eşit yarıçaplı ve açıları çakışan / uç uca dokunan CadArc parçalarını birleştir (360° -> CadCircle)
            MergeConcentricArcs(uniqueArcs, tol, result);

            return result;
        }

        private static bool IsDegenerate(CadEntity entity, double tol)
        {
            switch (entity)
            {
                case CadLine line:
                    return line.Length <= tol;
                case CadCircle circle:
                    return circle.Radius <= tol;
                case CadArc arc:
                    return arc.Radius <= tol || arc.ArcLength <= tol;
                case CadPolyline poly:
                    return poly.Vertices.Count < 2 || poly.TotalLength <= tol;
                default:
                    return false;
            }
        }

        #region Adım 1: Kopya (Duplicate) Temizliği

        private static List<CadCircle> CleanDuplicateCircles(List<CadCircle> circles, double tol, OverkillResult res)
        {
            var kept = new List<CadCircle>();
            for (int i = 0; i < circles.Count; i++)
            {
                var c = circles[i];
                bool isDup = false;
                for (int j = 0; j < kept.Count; j++)
                {
                    if (SameLayer(c, kept[j]) &&
                        c.Center.DistanceTo(kept[j].Center) <= tol &&
                        Math.Abs(c.Radius - kept[j].Radius) <= tol)
                    {
                        isDup = true;
                        break;
                    }
                }

                if (isDup)
                {
                    res.RemovedEntities.Add(c);
                    res.CleanedCount++;
                }
                else
                {
                    kept.Add(c);
                }
            }
            return kept;
        }

        private static List<CadPolyline> CleanDuplicatePolylines(List<CadPolyline> polylines, double tol, OverkillResult res)
        {
            var kept = new List<CadPolyline>();
            for (int i = 0; i < polylines.Count; i++)
            {
                var p = polylines[i];
                bool isDup = false;
                for (int j = 0; j < kept.Count; j++)
                {
                    if (SameLayer(p, kept[j]) && ArePolylinesDuplicate(p, kept[j], tol))
                    {
                        isDup = true;
                        break;
                    }
                }

                if (isDup)
                {
                    res.RemovedEntities.Add(p);
                    res.CleanedCount++;
                }
                else
                {
                    kept.Add(p);
                }
            }
            return kept;
        }

        private static bool ArePolylinesDuplicate(CadPolyline a, CadPolyline b, double tol)
        {
            if (a.IsClosed != b.IsClosed || a.Vertices.Count != b.Vertices.Count)
                return false;

            int n = a.Vertices.Count;
            if (n == 0) return true;

            if (!a.IsClosed)
            {
                // İleri yön kontrolü
                bool forwardMatch = true;
                for (int i = 0; i < n; i++)
                {
                    if (a.Vertices[i].Position.DistanceTo(b.Vertices[i].Position) > tol ||
                        (i < n - 1 && Math.Abs(a.Vertices[i].Bulge - b.Vertices[i].Bulge) > 1e-3))
                    {
                        forwardMatch = false;
                        break;
                    }
                }
                if (forwardMatch) return true;

                // Ters yön kontrolü
                bool reverseMatch = true;
                for (int i = 0; i < n; i++)
                {
                    if (a.Vertices[i].Position.DistanceTo(b.Vertices[n - 1 - i].Position) > tol ||
                        (i < n - 1 && Math.Abs(a.Vertices[i].Bulge + b.Vertices[n - 2 - i].Bulge) > 1e-3))
                    {
                        reverseMatch = false;
                        break;
                    }
                }
                return reverseMatch;
            }
            else
            {
                // Kapalı poligon döngüsel kaydırma kontrolü (ileri ve ters)
                for (int shift = 0; shift < n; shift++)
                {
                    bool fwd = true;
                    for (int i = 0; i < n; i++)
                    {
                        int bi = (i + shift) % n;
                        if (a.Vertices[i].Position.DistanceTo(b.Vertices[bi].Position) > tol ||
                            Math.Abs(a.Vertices[i].Bulge - b.Vertices[bi].Bulge) > 1e-3)
                        {
                            fwd = false;
                            break;
                        }
                    }
                    if (fwd) return true;

                    bool rev = true;
                    for (int i = 0; i < n; i++)
                    {
                        int bi = (shift - i + n * 2) % n;
                        int prevBi = (bi - 1 + n) % n;
                        if (a.Vertices[i].Position.DistanceTo(b.Vertices[bi].Position) > tol ||
                            Math.Abs(a.Vertices[i].Bulge + b.Vertices[prevBi].Bulge) > 1e-3)
                        {
                            rev = false;
                            break;
                        }
                    }
                    if (rev) return true;
                }
                return false;
            }
        }

        private static List<CadLine> CleanDuplicateLines(
            List<CadLine> lines,
            List<CadPolyline> polylines,
            double tol,
            OverkillResult res)
        {
            var kept = new List<CadLine>();
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                bool isDup = false;

                // Bir Polyline düz kenarının tamamen içinde/üzerinde kalan kopya çizgi mi?
                for (int p = 0; p < polylines.Count && !isDup; p++)
                {
                    var poly = polylines[p];
                    if (!SameLayer(l, poly)) continue;
                    int segs = poly.SegmentCount;
                    for (int s = 0; s < segs; s++)
                    {
                        poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                        if (Math.Abs(bulge) > 1e-6) continue;
                        if (GeometryMath.DistancePointToSegment(l.Start, p1, p2, out _) <= tol &&
                            GeometryMath.DistancePointToSegment(l.End, p1, p2, out _) <= tol)
                        {
                            isDup = true;
                            break;
                        }
                    }
                }

                // Birebir (veya ters yönlü) kopya CadLine kontrolü
                for (int j = 0; j < kept.Count && !isDup; j++)
                {
                    var k = kept[j];
                    if (!SameLayer(l, k)) continue;
                    bool sameDir = l.Start.DistanceTo(k.Start) <= tol && l.End.DistanceTo(k.End) <= tol;
                    bool revDir = l.Start.DistanceTo(k.End) <= tol && l.End.DistanceTo(k.Start) <= tol;
                    if (sameDir || revDir)
                    {
                        isDup = true;
                        break;
                    }
                }

                if (isDup)
                {
                    res.RemovedEntities.Add(l);
                    res.CleanedCount++;
                }
                else
                {
                    kept.Add(l);
                }
            }
            return kept;
        }

        private static List<CadArc> CleanDuplicateArcs(
            List<CadArc> arcs,
            List<CadCircle> circles,
            double tol,
            OverkillResult res)
        {
            var kept = new List<CadArc>();
            for (int i = 0; i < arcs.Count; i++)
            {
                var a = arcs[i];
                bool isDup = false;

                // Aynı yerde tam CadCircle varsa bu yay tamamen çemberin alt kümesidir
                for (int c = 0; c < circles.Count; c++)
                {
                    if (SameLayer(a, circles[c]) &&
                        a.Center.DistanceTo(circles[c].Center) <= tol &&
                        Math.Abs(a.Radius - circles[c].Radius) <= tol)
                    {
                        isDup = true;
                        break;
                    }
                }

                for (int j = 0; j < kept.Count && !isDup; j++)
                {
                    var k = kept[j];
                    if (SameLayer(a, k) &&
                        a.Center.DistanceTo(k.Center) <= tol &&
                        Math.Abs(a.Radius - k.Radius) <= tol &&
                        a.StartPoint.DistanceTo(k.StartPoint) <= tol &&
                        a.EndPoint.DistanceTo(k.EndPoint) <= tol)
                    {
                        isDup = true;
                        break;
                    }
                }

                if (isDup)
                {
                    res.RemovedEntities.Add(a);
                    res.CleanedCount++;
                }
                else
                {
                    kept.Add(a);
                }
            }
            return kept;
        }

        #endregion

        #region Adım 2: Kolineer ve Çakışan / Uç Uca Dokunan CadLine Birleştirme

        private struct LineProjection
        {
            public CadLine Source;
            public double MinS;
            public double MaxS;
            public Point2D MinPt;
            public Point2D MaxPt;
        }

        private static void MergeCollinearLines(List<CadLine> lines, double tol, OverkillResult res)
        {
            int n = lines.Count;
            if (n < 2) return;

            bool[] visited = new bool[n];

            // Uzun çizgileri referans eksen olarak seçmek açısal kararlılığı artırır
            int[] order = Enumerable.Range(0, n).OrderByDescending(i => lines[i].Length).ToArray();

            for (int oi = 0; oi < n; oi++)
            {
                int seedIdx = order[oi];
                if (visited[seedIdx]) continue;
                visited[seedIdx] = true;

                CadLine seed = lines[seedIdx];
                Point2D axisOrigin = seed.Start;
                Point2D axisDir = CanonicalUnitDir(seed.Start, seed.End);

                var cluster = new List<CadLine> { seed };

                for (int oj = oi + 1; oj < n; oj++)
                {
                    int candIdx = order[oj];
                    if (visited[candIdx]) continue;

                    CadLine cand = lines[candIdx];
                    if (!SameLayer(seed, cand)) continue;

                    if (AreLinesCollinear(seed, cand, tol))
                    {
                        visited[candIdx] = true;
                        cluster.Add(cand);
                    }
                }

                if (cluster.Count < 2)
                    continue;

                // Kolineer kümedeki tüm doğru parçalarını 1D eksene izdüşür
                var intervals = new List<LineProjection>(cluster.Count);
                foreach (var ln in cluster)
                {
                    double s1 = Dot(ln.Start - axisOrigin, axisDir);
                    double s2 = Dot(ln.End - axisOrigin, axisDir);
                    if (s1 <= s2)
                    {
                        intervals.Add(new LineProjection
                        {
                            Source = ln,
                            MinS = s1,
                            MaxS = s2,
                            MinPt = ln.Start,
                            MaxPt = ln.End
                        });
                    }
                    else
                    {
                        intervals.Add(new LineProjection
                        {
                            Source = ln,
                            MinS = s2,
                            MaxS = s1,
                            MinPt = ln.End,
                            MaxPt = ln.Start
                        });
                    }
                }

                intervals.Sort((a, b) => a.MinS.CompareTo(b.MinS));

                // 1D aralık birleştirme (çakışan veya tol dahilinde uç uca dokunanlar)
                var mergedGroups = new List<(List<CadLine> Sources, Point2D StartPt, Point2D EndPt, double MinS, double MaxS)>();
                var curSources = new List<CadLine> { intervals[0].Source };
                Point2D curMinPt = intervals[0].MinPt;
                Point2D curMaxPt = intervals[0].MaxPt;
                double curMinS = intervals[0].MinS;
                double curMaxS = intervals[0].MaxS;

                for (int k = 1; k < intervals.Count; k++)
                {
                    var next = intervals[k];
                    if (next.MinS <= curMaxS + tol)
                    {
                        curSources.Add(next.Source);
                        if (next.MaxS > curMaxS)
                        {
                            curMaxS = next.MaxS;
                            curMaxPt = next.MaxPt;
                        }
                    }
                    else
                    {
                        mergedGroups.Add((curSources, curMinPt, curMaxPt, curMinS, curMaxS));
                        curSources = new List<CadLine> { next.Source };
                        curMinPt = next.MinPt;
                        curMaxPt = next.MaxPt;
                        curMinS = next.MinS;
                        curMaxS = next.MaxS;
                    }
                }
                mergedGroups.Add((curSources, curMinPt, curMaxPt, curMinS, curMaxS));

                foreach (var grp in mergedGroups)
                {
                    if (grp.Sources.Count >= 2)
                    {
                        var template = grp.Sources[0];
                        var mergedLine = new CadLine(grp.StartPt, grp.EndPt)
                        {
                            Layer = template.Layer,
                            Color = template.Color
                        };

                        res.RemovedEntities.AddRange(grp.Sources);
                        res.AddedEntities.Add(mergedLine);
                        res.CleanedCount += (grp.Sources.Count - 1);
                    }
                }
            }
        }

        private static bool AreLinesCollinear(CadLine a, CadLine b, double tol)
        {
            Point2D ua = CanonicalUnitDir(a.Start, a.End);
            Point2D ub = CanonicalUnitDir(b.Start, b.End);

            // Doğrultular paralel mi?
            double crossDirs = Math.Abs(ua.X * ub.Y - ua.Y * ub.X);
            if (crossDirs > 1e-2)
                return false;

            // b'nin her iki ucu a doğrusuna tol mesafede mi?
            double dB1 = Math.Abs(Cross(ua, b.Start - a.Start));
            double dB2 = Math.Abs(Cross(ua, b.End - a.Start));
            if (dB1 > tol || dB2 > tol)
                return false;

            // Simetrik kontrol: a'nın her iki ucu b doğrusuna tol mesafede mi?
            double dA1 = Math.Abs(Cross(ub, a.Start - b.Start));
            double dA2 = Math.Abs(Cross(ub, a.End - b.Start));
            return dA1 <= tol && dA2 <= tol;
        }

        private static Point2D CanonicalUnitDir(Point2D p1, Point2D p2)
        {
            double dx = p2.X - p1.X;
            double dy = p2.Y - p1.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len <= 1e-12) return new Point2D(1.0, 0.0);

            dx /= len;
            dy /= len;

            if (dx < -1e-9 || (Math.Abs(dx) <= 1e-9 && dy < 0.0))
            {
                dx = -dx;
                dy = -dy;
            }
            return new Point2D(dx, dy);
        }

        private static double Dot(Point2D a, Point2D b) => a.X * b.X + a.Y * b.Y;
        private static double Cross(Point2D a, Point2D b) => a.X * b.Y - a.Y * b.X;

        #endregion

        #region Adım 3: Eş Merkezli Çakışan / Dokunan CadArc Birleştirme (360° -> CadCircle)

        private sealed class ArcClusterItem
        {
            public List<CadArc> Sources = new List<CadArc>();
            public double StartDeg;
            public double SweepDeg;
            public bool IsFullCircle;
        }

        private static void MergeConcentricArcs(List<CadArc> arcs, double tol, OverkillResult res)
        {
            int n = arcs.Count;
            if (n < 2) return;

            bool[] visited = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (visited[i]) continue;
                visited[i] = true;

                CadArc seed = arcs[i];
                var group = new List<CadArc> { seed };

                for (int j = i + 1; j < n; j++)
                {
                    if (visited[j]) continue;
                    var cand = arcs[j];
                    if (SameLayer(seed, cand) &&
                        seed.Center.DistanceTo(cand.Center) <= tol &&
                        Math.Abs(seed.Radius - cand.Radius) <= tol)
                    {
                        visited[j] = true;
                        group.Add(cand);
                    }
                }

                if (group.Count < 2)
                    continue;

                double radius = group.Average(a => a.Radius);
                Point2D center = new Point2D(group.Average(a => a.Center.X), group.Average(a => a.Center.Y));
                double angTolDeg = Math.Max(1e-4, (tol / Math.Max(radius, tol)) * (180.0 / Math.PI));

                var items = group.Select(a => new ArcClusterItem
                {
                    Sources = new List<CadArc> { a },
                    StartDeg = GeometryMath.NormalizeAngleDegrees(a.StartAngle),
                    SweepDeg = a.SweepAngle,
                    IsFullCircle = a.SweepAngle >= 360.0 - angTolDeg
                }).ToList();

                // Tekrarlı dairesel açı aralığı birleştirme döngüsü
                bool mergedAny = true;
                while (mergedAny && items.Count >= 2)
                {
                    mergedAny = false;
                    for (int aIdx = 0; aIdx < items.Count && !mergedAny; aIdx++)
                    {
                        for (int bIdx = aIdx + 1; bIdx < items.Count; bIdx++)
                        {
                            if (TryMergeArcIntervals(items[aIdx], items[bIdx], angTolDeg, out ArcClusterItem combined))
                            {
                                items[aIdx] = combined;
                                items.RemoveAt(bIdx);
                                mergedAny = true;
                                break;
                            }
                        }
                    }
                }

                foreach (var item in items)
                {
                    if (item.Sources.Count >= 2 || (item.IsFullCircle && item.Sources.Count == 1))
                    {
                        var template = item.Sources[0];
                        res.RemovedEntities.AddRange(item.Sources);

                        if (item.IsFullCircle)
                        {
                            res.AddedEntities.Add(new CadCircle(center, radius)
                            {
                                Layer = template.Layer,
                                Color = template.Color
                            });
                        }
                        else
                        {
                            double endDeg = GeometryMath.NormalizeAngleDegrees(item.StartDeg + item.SweepDeg);
                            res.AddedEntities.Add(new CadArc(center, radius, item.StartDeg, endDeg)
                            {
                                Layer = template.Layer,
                                Color = template.Color
                            });
                        }

                        res.CleanedCount += (item.Sources.Count - 1);
                    }
                }
            }
        }

        private static bool TryMergeArcIntervals(
            ArcClusterItem a,
            ArcClusterItem b,
            double angTolDeg,
            out ArcClusterItem merged)
        {
            merged = null;

            if (a.IsFullCircle || b.IsFullCircle)
            {
                merged = new ArcClusterItem
                {
                    IsFullCircle = true,
                    StartDeg = 0.0,
                    SweepDeg = 360.0
                };
                merged.Sources.AddRange(a.Sources);
                merged.Sources.AddRange(b.Sources);
                return true;
            }

            double dAB = GeometryMath.NormalizeAngleDegrees(b.StartDeg - a.StartDeg);
            if (dAB <= a.SweepDeg + angTolDeg)
            {
                double newSweep = Math.Max(a.SweepDeg, dAB + b.SweepDeg);
                merged = new ArcClusterItem
                {
                    StartDeg = a.StartDeg,
                    SweepDeg = Math.Min(360.0, newSweep),
                    IsFullCircle = newSweep >= 360.0 - angTolDeg
                };
                merged.Sources.AddRange(a.Sources);
                merged.Sources.AddRange(b.Sources);
                return true;
            }

            double dBA = GeometryMath.NormalizeAngleDegrees(a.StartDeg - b.StartDeg);
            if (dBA <= b.SweepDeg + angTolDeg)
            {
                double newSweep = Math.Max(b.SweepDeg, dBA + a.SweepDeg);
                merged = new ArcClusterItem
                {
                    StartDeg = b.StartDeg,
                    SweepDeg = Math.Min(360.0, newSweep),
                    IsFullCircle = newSweep >= 360.0 - angTolDeg
                };
                merged.Sources.AddRange(a.Sources);
                merged.Sources.AddRange(b.Sources);
                return true;
            }

            return false;
        }

        #endregion

        private static bool SameLayer(CadEntity a, CadEntity b)
        {
            return string.Equals(a.Layer ?? "0", b.Layer ?? "0", StringComparison.OrdinalIgnoreCase);
        }
    }
}
