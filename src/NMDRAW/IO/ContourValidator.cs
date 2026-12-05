using System;
using System.Collections.Generic;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;

namespace NMDRAW.IO
{
    public sealed class ContourValidationReport
    {
        public List<Point2D> OpenEndpoints { get; } = new List<Point2D>();
        public List<Point2D> BranchJunctions { get; } = new List<Point2D>();
        public int DuplicateSegmentCount { get; set; }
        public int AnalyzedSegmentCount { get; set; }
        public int ClosedCircleCount { get; set; }
        public double? SmallestOpenGapMm { get; set; }

        public int TotalIssueCount => OpenEndpoints.Count + BranchJunctions.Count;
        public bool IsClean => TotalIssueCount == 0;
    }

    public static class ContourValidator
    {
        /// <summary>
        /// 0.00005 mm (0.05 mikron) uç birleşim toleransı:
        /// - OSNAP, Trim, Fillet, MHA ve DXF kayıt/okuma yuvarlamalarındaki (< 1e-6 mm) gerçek birleşimleri birleşik kabul eder.
        /// - 0.001 mm (ve hatta 0.0001 mm) kasıtlı veya hatalı mikro aralıkları %100 açık uç olarak yakalar.
        /// </summary>
        public const double DefaultTolerance = 0.00005;

        private struct RawSegment
        {
            public Point2D P1;
            public Point2D P2;
            public Point2D Mid;
        }

        private struct DedupEdge
        {
            public int ClusterA;
            public int ClusterB;
            public Point2D Mid;
        }

        private sealed class VertexCluster
        {
            public Point2D Position;
            public int Degree;
        }

        private struct GridCellKey : IEquatable<GridCellKey>
        {
            public readonly long X;
            public readonly long Y;

            public GridCellKey(long x, long y)
            {
                X = x;
                Y = y;
            }

            public bool Equals(GridCellKey other) => X == other.X && Y == other.Y;

            public override bool Equals(object obj) => obj is GridCellKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (int)((X * 73856093L) ^ (Y * 19349663L));
                }
            }
        }

        /// <summary>
        /// Belgedeki görünür tüm çizgi, yay, çember ve polyline konturlarını topolojik olarak denetler:
        /// - Derecesi 1 olan tüm açık uçları (0.001 mm mikro aralıklar dahil),
        /// - Derecesi tek (>= 3) olan kesilmemiş T-birleşim / dallanma noktalarını,
        /// - Üst üste çakışmış kopya kenarları (boşluktaki çift çizgilerin açık uçlarını gizlemeden) tespit eder.
        /// </summary>
        public static ContourValidationReport Analyze(
            CadDocument document,
            double tolerance = DefaultTolerance,
            bool checkUncutCrossings = false)
        {
            var report = new ContourValidationReport();
            if (document == null || document.Entities.Count == 0)
                return report;

            double tol = Math.Max(1e-7, tolerance);
            double minSegLen = Math.Min(1e-6, tol * 0.25);

            var rawSegments = new List<RawSegment>(document.Entities.Count * 2);
            var contourEntities = checkUncutCrossings ? new List<CadEntity>(document.Entities.Count) : null;

            for (int eIdx = 0; eIdx < document.Entities.Count; eIdx++)
            {
                var entity = document.Entities[eIdx];
                if (entity == null || !document.IsLayerVisible(entity.Layer))
                    continue;

                switch (entity)
                {
                    case CadCircle circle:
                        if (circle.Radius > minSegLen)
                        {
                            report.ClosedCircleCount++;
                            contourEntities?.Add(circle);
                        }
                        break;

                    case CadLine line:
                        if (line.Start.DistanceTo(line.End) > minSegLen)
                        {
                            rawSegments.Add(new RawSegment
                            {
                                P1 = line.Start,
                                P2 = line.End,
                                Mid = line.Midpoint
                            });
                            contourEntities?.Add(line);
                        }
                        break;

                    case CadArc arc:
                        if (arc.ArcLength > minSegLen)
                        {
                            rawSegments.Add(new RawSegment
                            {
                                P1 = arc.StartPoint,
                                P2 = arc.EndPoint,
                                Mid = arc.MidPoint
                            });
                            contourEntities?.Add(arc);
                        }
                        break;

                    case CadPolyline poly:
                        ExtractPolylineSegments(poly, minSegLen, rawSegments);
                        if (poly.SegmentCount > 0)
                            contourEntities?.Add(poly);
                        break;
                }
            }

            report.AnalyzedSegmentCount = rawSegments.Count;
            if (rawSegments.Count == 0 && (contourEntities == null || contourEntities.Count == 0))
                return report;

            // 1. O(N) 2B Uzamsal Izgara ile uç noktaları tolerans dahilinde kümele
            double cellSize = Math.Max(tol * 4.0, 0.001);
            double invCell = 1.0 / cellSize;
            var grid = new Dictionary<GridCellKey, List<int>>(rawSegments.Count);
            var clusters = new List<VertexCluster>(rawSegments.Count);

            int GetOrCreateCluster(Point2D pt)
            {
                long gx = (long)Math.Floor(pt.X * invCell);
                long gy = (long)Math.Floor(pt.Y * invCell);

                int bestCluster = -1;
                double bestDist = tol;

                for (long dx = -1; dx <= 1; dx++)
                {
                    for (long dy = -1; dy <= 1; dy++)
                    {
                        var key = new GridCellKey(gx + dx, gy + dy);
                        if (!grid.TryGetValue(key, out List<int> bucket))
                            continue;

                        for (int b = 0; b < bucket.Count; b++)
                        {
                            int cIdx = bucket[b];
                            double d = clusters[cIdx].Position.DistanceTo(pt);
                            if (d <= bestDist)
                            {
                                bestDist = d;
                                bestCluster = cIdx;
                            }
                        }
                    }
                }

                if (bestCluster >= 0)
                    return bestCluster;

                int newIdx = clusters.Count;
                clusters.Add(new VertexCluster { Position = pt, Degree = 0 });
                var ownKey = new GridCellKey(gx, gy);
                if (!grid.TryGetValue(ownKey, out List<int> ownBucket))
                {
                    ownBucket = new List<int>(4);
                    grid[ownKey] = ownBucket;
                }
                ownBucket.Add(newIdx);
                return newIdx;
            }

            // 2. Birebir üst üste binmiş kopya kenarları tek topolojik kenara indirge
            //    (Böylece boşlukta üst üste çizilmiş çift açık çizgiler sahte kapalı görünmez!)
            var edgesByPair = new Dictionary<long, List<DedupEdge>>(rawSegments.Count);
            double midDupTol = Math.Max(tol * 2.0, 1e-5);

            for (int i = 0; i < rawSegments.Count; i++)
            {
                var seg = rawSegments[i];
                int c1 = GetOrCreateCluster(seg.P1);
                int c2 = GetOrCreateCluster(seg.P2);
                if (c1 == c2)
                {
                    // Kendi üstüne kapanan tam daire yay segmenti ise kapalı döngüdür, aksi halde mikro-parçadır
                    continue;
                }

                int lo = c1 < c2 ? c1 : c2;
                int hi = c1 < c2 ? c2 : c1;
                long pairKey = ((long)lo << 32) | (uint)hi;

                if (edgesByPair.TryGetValue(pairKey, out List<DedupEdge> existingList))
                {
                    bool isDuplicate = false;
                    for (int k = 0; k < existingList.Count; k++)
                    {
                        if (existingList[k].Mid.DistanceTo(seg.Mid) <= midDupTol)
                        {
                            isDuplicate = true;
                            break;
                        }
                    }

                    if (isDuplicate)
                    {
                        report.DuplicateSegmentCount++;
                        continue;
                    }

                    existingList.Add(new DedupEdge { ClusterA = lo, ClusterB = hi, Mid = seg.Mid });
                }
                else
                {
                    var list = new List<DedupEdge>(2)
                    {
                        new DedupEdge { ClusterA = lo, ClusterB = hi, Mid = seg.Mid }
                    };
                    edgesByPair[pairKey] = list;
                }

                clusters[lo].Degree++;
                clusters[hi].Degree++;
            }

            // 3. Veblen Teoremi: Kapalı konturlarda her düğümün derecesi çift (2, 4, ...) olmalıdır.
            //    - Degree == 1  -> Açık Kontur Ucu (0.001 mm aralıkların her iki ucu dahil)
            //    - Degree >= 3 ve tek -> Kesilmemiş 3'lü T-Kavşağı / Dallanma
            for (int c = 0; c < clusters.Count; c++)
            {
                int deg = clusters[c].Degree;
                if (deg == 1)
                {
                    report.OpenEndpoints.Add(clusters[c].Position);
                }
                else if (deg >= 3 && (deg % 2) == 1)
                {
                    report.BranchJunctions.Add(clusters[c].Position);
                }
            }

            // 4. Açık uçlar arasındaki en küçük mikro aralığı (örn. 0.001 mm) hesapla
            int openCount = report.OpenEndpoints.Count;
            if (openCount >= 2 && openCount <= 2000)
            {
                double minGap = double.PositiveInfinity;
                for (int i = 0; i < openCount - 1; i++)
                {
                    Point2D pA = report.OpenEndpoints[i];
                    for (int j = i + 1; j < openCount; j++)
                    {
                        double d = pA.DistanceTo(report.OpenEndpoints[j]);
                        if (d > 0.0 && d < minGap)
                            minGap = d;
                    }
                }

                if (!double.IsPositiveInfinity(minGap))
                    report.SmallestOpenGapMm = minGap;
            }

            // 5. İsteğe bağlı: Birbirinin üzerinden budanmadan (Trim/MHA yapılmadan) geçen iç kesişimleri (X-kesişimleri) yakala
            if (checkUncutCrossings && contourEntities != null && contourEntities.Count >= 2 && contourEntities.Count <= 8000)
            {
                DetectUncutInteriorCrossings(contourEntities, tol, report);
            }

            return report;
        }

        private struct BoundedEntity
        {
            public CadEntity Entity;
            public BoundingBox2D Bounds;
        }

        private static void DetectUncutInteriorCrossings(List<CadEntity> entities, double tol, ContourValidationReport report)
        {
            int n = entities.Count;
            var items = new BoundedEntity[n];
            for (int i = 0; i < n; i++)
            {
                items[i] = new BoundedEntity
                {
                    Entity = entities[i],
                    Bounds = entities[i].GetBounds()
                };
            }

            Array.Sort(items, (a, b) => a.Bounds.MinX.CompareTo(b.Bounds.MinX));
            double vertexTol = Math.Max(tol * 2.0, 1e-4);

            for (int i = 0; i < n - 1; i++)
            {
                var a = items[i];
                if (a.Bounds.IsEmpty) continue;
                double maxXA = a.Bounds.MaxX + vertexTol;

                for (int j = i + 1; j < n; j++)
                {
                    var b = items[j];
                    if (b.Bounds.MinX > maxXA)
                        break;

                    if (b.Bounds.MaxY < a.Bounds.MinY - vertexTol || b.Bounds.MinY > a.Bounds.MaxY + vertexTol)
                        continue;

                    var hits = IntersectionSolver.FindEntityIntersections(a.Entity, b.Entity, extendFirst: false, extendSecond: false, tolerance: 1e-6);
                    for (int h = 0; h < hits.Count; h++)
                    {
                        Point2D ip = hits[h];

                        // Yalnızca her iki nesnenin de iç gövdesinde gerçekleşen (köşe/uç olmayan) gerçek geçiş kesişimlerini işaretle
                        if (IsEndpointOrVertexOf(a.Entity, ip, vertexTol) || IsEndpointOrVertexOf(b.Entity, ip, vertexTol))
                            continue;

                        // Teğet öpüşen çember/yayları (paralel teğet vektörü) dışla; yalnızca gerçek kesenleri al
                        if (TryGetUnitTangentAt(a.Entity, ip, out Point2D tA) &&
                            TryGetUnitTangentAt(b.Entity, ip, out Point2D tB))
                        {
                            double cross = Math.Abs(tA.X * tB.Y - tA.Y * tB.X);
                            if (cross <= 1e-3)
                                continue;
                        }

                        if (!ContainsPointNear(report.OpenEndpoints, ip, vertexTol * 2.0) &&
                            !ContainsPointNear(report.BranchJunctions, ip, vertexTol * 2.0))
                        {
                            report.BranchJunctions.Add(ip);
                        }
                    }
                }
            }
        }

        private static bool ContainsPointNear(List<Point2D> list, Point2D pt, double tol)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].DistanceTo(pt) <= tol)
                    return true;
            }
            return false;
        }

        private static bool IsEndpointOrVertexOf(CadEntity ent, Point2D pt, double tol)
        {
            switch (ent)
            {
                case CadLine line:
                    return line.Start.DistanceTo(pt) <= tol || line.End.DistanceTo(pt) <= tol;

                case CadArc arc:
                    return arc.StartPoint.DistanceTo(pt) <= tol || arc.EndPoint.DistanceTo(pt) <= tol;

                case CadPolyline poly:
                    for (int i = 0; i < poly.Vertices.Count; i++)
                    {
                        if (poly.Vertices[i].Position.DistanceTo(pt) <= tol)
                            return true;
                    }
                    return false;

                default:
                    return false;
            }
        }

        private static bool TryGetUnitTangentAt(CadEntity ent, Point2D pt, out Point2D tangent)
        {
            tangent = Point2D.Zero;
            switch (ent)
            {
                case CadLine line:
                {
                    double dx = line.End.X - line.Start.X;
                    double dy = line.End.Y - line.Start.Y;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    if (len <= 1e-9) return false;
                    tangent = new Point2D(dx / len, dy / len);
                    return true;
                }

                case CadCircle circle:
                {
                    double rx = pt.X - circle.Center.X;
                    double ry = pt.Y - circle.Center.Y;
                    double rLen = Math.Sqrt(rx * rx + ry * ry);
                    if (rLen <= 1e-9) return false;
                    tangent = new Point2D(-ry / rLen, rx / rLen);
                    return true;
                }

                case CadArc arc:
                {
                    double rx = pt.X - arc.Center.X;
                    double ry = pt.Y - arc.Center.Y;
                    double rLen = Math.Sqrt(rx * rx + ry * ry);
                    if (rLen <= 1e-9) return false;
                    tangent = new Point2D(-ry / rLen, rx / rLen);
                    return true;
                }

                case CadPolyline poly:
                {
                    int segs = poly.SegmentCount;
                    int bestSeg = -1;
                    double bestDist = double.PositiveInfinity;
                    for (int s = 0; s < segs; s++)
                    {
                        poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                        double d;
                        if (Math.Abs(bulge) > 1e-6 &&
                            GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                        {
                            d = GeometryMath.DistancePointToArc(pt, c, r, sDeg, eDeg, out _);
                        }
                        else
                        {
                            d = GeometryMath.DistancePointToSegment(pt, p1, p2, out _);
                        }
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestSeg = s;
                        }
                    }

                    if (bestSeg < 0) return false;
                    poly.GetSegment(bestSeg, out Point2D a, out Point2D b, out double bestBulge);
                    if (Math.Abs(bestBulge) > 1e-6 &&
                        GeometryMath.TryBulgeToArc(a, b, bestBulge, out Point2D center, out _, out _, out _))
                    {
                        double rx = pt.X - center.X;
                        double ry = pt.Y - center.Y;
                        double rLen = Math.Sqrt(rx * rx + ry * ry);
                        if (rLen <= 1e-9) return false;
                        tangent = new Point2D(-ry / rLen, rx / rLen);
                        return true;
                    }

                    double sdx = b.X - a.X;
                    double sdy = b.Y - a.Y;
                    double sLen = Math.Sqrt(sdx * sdx + sdy * sdy);
                    if (sLen <= 1e-9) return false;
                    tangent = new Point2D(sdx / sLen, sdy / sLen);
                    return true;
                }

                default:
                    return false;
            }
        }

        public static List<Point2D> FindOpenEndpoints(CadDocument document, double tolerance = DefaultTolerance)
        {
            var report = Analyze(document, tolerance);
            var combined = new List<Point2D>(report.OpenEndpoints.Count + report.BranchJunctions.Count);
            combined.AddRange(report.OpenEndpoints);
            combined.AddRange(report.BranchJunctions);
            return combined;
        }

        private static void ExtractPolylineSegments(CadPolyline poly, double minSegLen, List<RawSegment> outSegments)
        {
            int segCount = poly.SegmentCount;
            if (segCount <= 0) return;

            for (int s = 0; s < segCount; s++)
            {
                poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                double chord = p1.DistanceTo(p2);

                if (Math.Abs(bulge) > 1e-6 &&
                    GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D center, out double radius, out double sDeg, out double eDeg))
                {
                    double sweep = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                    double arcLen = radius * (sweep * Math.PI / 180.0);
                    if (arcLen <= minSegLen)
                        continue;

                    Point2D arcMid = Point2D.Polar(center, radius, sDeg + sweep * 0.5);
                    outSegments.Add(new RawSegment
                    {
                        P1 = p1,
                        P2 = p2,
                        Mid = arcMid
                    });
                }
                else
                {
                    if (chord <= minSegLen)
                        continue;

                    outSegments.Add(new RawSegment
                    {
                        P1 = p1,
                        P2 = p2,
                        Mid = Point2D.Midpoint(p1, p2)
                    });
                }
            }
        }
    }
}
