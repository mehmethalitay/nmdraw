using System;
using System.Collections.Generic;
using NMDRAW.Core;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    [Flags]
    public enum SnapMode
    {
        None            = 0,
        Endpoint        = 1 << 0,  // Uç Nokta (END)
        Midpoint        = 1 << 1,  // Orta Nokta (MID)
        Center          = 1 << 2,  // Çember / Yay Merkezi (CEN)
        GeometricCenter = 1 << 3,  // Kapalı Poligon / Dikdörtgen Merkezi (GCEN)
        Node            = 1 << 4,  // Nokta / Düğüm (NOD)
        Quadrant        = 1 << 5,  // 0°/90°/180°/270° Çeyrek Tepe Noktası (QUA)
        Intersection    = 1 << 6,  // Kesişim ve Uzantı Kesişimi (INT)
        Extension       = 1 << 7,  // Doğru / Yay Uzantı Hattı (EXT)
        Insertion       = 1 << 8,  // Yazı / Ölçü Ekleme Noktası (INS)
        Perpendicular   = 1 << 9,  // 90° Dik İzdüşüm Ayağı (PER)
        Tangent         = 1 << 10, // Çember / Yay Teğeti (TAN)
        Nearest         = 1 << 11, // Kenar Üzerindeki En Yakın Nokta (NEA)

        DefaultActive   = Endpoint | Midpoint | Center | GeometricCenter | Node | Quadrant |
                          Intersection | Extension | Insertion | Perpendicular | Tangent,

        All             = DefaultActive | Nearest
    }

    public readonly struct SnapResult
    {
        public Point2D Point { get; }
        public SnapMode Type { get; }
        public double DistanceWorld { get; }
        public Point2D? GuideOrigin { get; }

        public SnapResult(Point2D point, SnapMode type, double distanceWorld, Point2D? guideOrigin = null)
        {
            Point = point;
            Type = type;
            DistanceWorld = distanceWorld;
            GuideOrigin = guideOrigin;
        }
    }

    public class SnapEngine
    {
        private struct AcquiredExtensionSegment
        {
            public Point2D Start;
            public Point2D End;
        }

        private readonly List<CadEntity> _spatialCandidates = new List<CadEntity>(96);
        private readonly List<CadEntity> _nearbyEntities = new List<CadEntity>(24);
        private readonly List<AcquiredExtensionSegment> _acquiredExtensions = new List<AcquiredExtensionSegment>(4);

        public bool IsEnabled { get; set; } = true;
        public SnapMode ActiveModes { get; set; } = SnapMode.DefaultActive;
        public SnapMode? OneShotOverrideMode { get; set; }
        public double AperturePixels { get; set; } = 14.0;

        public void ClearAcquiredExtensions()
        {
            _acquiredExtensions.Clear();
        }

        public static bool TryParseOverrideKeyword(string input, out SnapMode overrideMode, out string modeDisplayName)
        {
            overrideMode = SnapMode.None;
            modeDisplayName = null;
            if (string.IsNullOrWhiteSpace(input))
                return false;

            switch (input.Trim().ToUpperInvariant())
            {
                case "END":
                case "ENDPOINT":
                    overrideMode = SnapMode.Endpoint;
                    modeDisplayName = "Endpoint (Uç Nokta)";
                    return true;
                case "MID":
                case "MIDPOINT":
                    overrideMode = SnapMode.Midpoint;
                    modeDisplayName = "Midpoint (Orta Nokta)";
                    return true;
                case "CEN":
                case "CENTER":
                    overrideMode = SnapMode.Center;
                    modeDisplayName = "Center (Merkez)";
                    return true;
                case "GCEN":
                case "GCE":
                case "GEOMETRICCENTER":
                    overrideMode = SnapMode.GeometricCenter;
                    modeDisplayName = "Geometric Center (Geometrik Merkez)";
                    return true;
                case "NOD":
                case "NODE":
                    overrideMode = SnapMode.Node;
                    modeDisplayName = "Node (Düğüm Noktası)";
                    return true;
                case "QUA":
                case "QUAD":
                case "QUADRANT":
                    overrideMode = SnapMode.Quadrant;
                    modeDisplayName = "Quadrant (Çeyrek Nokta)";
                    return true;
                case "INT":
                case "INTERSECTION":
                    overrideMode = SnapMode.Intersection;
                    modeDisplayName = "Intersection (Kesişim)";
                    return true;
                case "EXT":
                case "EXTENSION":
                    overrideMode = SnapMode.Extension;
                    modeDisplayName = "Extension (Uzantı)";
                    return true;
                case "INS":
                case "INSERT":
                case "INSERTION":
                    overrideMode = SnapMode.Insertion;
                    modeDisplayName = "Insertion (Ekleme Noktası)";
                    return true;
                case "PER":
                case "PERP":
                case "PERPENDICULAR":
                    overrideMode = SnapMode.Perpendicular;
                    modeDisplayName = "Perpendicular (Dikme)";
                    return true;
                case "TAN":
                case "TANGENT":
                    overrideMode = SnapMode.Tangent;
                    modeDisplayName = "Tangent (Teğet)";
                    return true;
                case "NEA":
                case "NEAR":
                case "NEAREST":
                    overrideMode = SnapMode.Nearest;
                    modeDisplayName = "Nearest (En Yakın)";
                    return true;
                default:
                    return false;
            }
        }

        public SnapResult? FindSnap(
            CadDocument document,
            Point2D cursorWorld,
            double zoom,
            IEnumerable<Point2D> extraEndpoints = null,
            Point2D? referenceBasePoint = null)
        {
            if (document == null)
                return null;

            SnapMode effectiveModes = OneShotOverrideMode ?? (IsEnabled ? ActiveModes : SnapMode.None);
            if (effectiveModes == SnapMode.None)
                return null;

            double safeZoom = Math.Max(zoom, 1e-6);
            double maxWorldDist = AperturePixels / safeZoom;
            SnapResult? best = null;
            double bestPriorityScore = double.PositiveInfinity;

            void Consider(Point2D pt, SnapMode mode, double actualDist, double priorityWeight = 1.0, Point2D? guideOrigin = null)
            {
                if ((effectiveModes & mode) == 0) return;
                if (actualDist > maxWorldDist) return;

                // Aktif baz noktasının tam kendisini tekrar yakalayıp sıfır uzunluklu çizgi üretmemek için hafif geri öncelik ver
                if (referenceBasePoint.HasValue && pt.DistanceTo(referenceBasePoint.Value) < 1e-7 && mode != SnapMode.Endpoint)
                    return;

                double score = actualDist * priorityWeight;
                if (score < bestPriorityScore)
                {
                    bestPriorityScore = score;
                    best = new SnapResult(pt, mode, actualDist, guideOrigin);
                }
            }

            // Aktif aracın kendi geçici köşeleri (örn. Polyline çizilirken önceki köşeler ve kenar ortaları)
            if (extraEndpoints != null)
            {
                Point2D? prevExtra = null;
                Point2D? firstExtra = null;
                foreach (var pt in extraEndpoints)
                {
                    if (!firstExtra.HasValue) firstExtra = pt;
                    Consider(pt, SnapMode.Endpoint, cursorWorld.DistanceTo(pt), 0.78);

                    if (prevExtra.HasValue && prevExtra.Value.DistanceTo(pt) > 1e-7)
                    {
                        Point2D segA = prevExtra.Value;
                        Point2D segB = pt;
                        Point2D mid = Point2D.Midpoint(segA, segB);
                        Consider(mid, SnapMode.Midpoint, cursorWorld.DistanceTo(mid), 0.98);

                        if (referenceBasePoint.HasValue &&
                            (effectiveModes & SnapMode.Perpendicular) != 0 &&
                            referenceBasePoint.Value.DistanceTo(segA) > 1e-6 &&
                            referenceBasePoint.Value.DistanceTo(segB) > 1e-6)
                        {
                            ConsiderSegmentPerpendicular(segA, segB, referenceBasePoint.Value, cursorWorld, maxWorldDist, Consider);
                        }
                    }
                    prevExtra = pt;
                }
            }

            bool wantExt = (effectiveModes & SnapMode.Extension) != 0;
            double searchMargin = wantExt
                ? Math.Max(maxWorldDist * 2.5, 96.0 / safeZoom)
                : (maxWorldDist * 2.2);

            var searchBox = new BoundingBox2D(
                cursorWorld.X - searchMargin,
                cursorWorld.Y - searchMargin,
                cursorWorld.X + searchMargin,
                cursorWorld.Y + searchMargin);

            IReadOnlyList<CadEntity> entitiesToScan;
            if (document.Entities.Count > 80)
            {
                document.QuerySpatial(searchBox, _spatialCandidates);
                entitiesToScan = _spatialCandidates;
            }
            else
            {
                entitiesToScan = document.Entities;
            }

            bool checkIntersections = (effectiveModes & SnapMode.Intersection) != 0;
            bool checkPerp = (effectiveModes & SnapMode.Perpendicular) != 0 && referenceBasePoint.HasValue;
            bool checkTan = (effectiveModes & SnapMode.Tangent) != 0 && referenceBasePoint.HasValue;
            bool checkNearest = (effectiveModes & SnapMode.Nearest) != 0;
            bool checkQuad = (effectiveModes & SnapMode.Quadrant) != 0;
            bool checkGCen = (effectiveModes & SnapMode.GeometricCenter) != 0;

            _nearbyEntities.Clear();

            for (int i = 0; i < entitiesToScan.Count; i++)
            {
                var entity = entitiesToScan[i];
                if (!document.IsLayerVisible(entity.Layer))
                    continue;

                if (!entity.GetBounds().Intersects(searchBox))
                    continue;

                if (checkIntersections && !(entity is CadText) && !(entity is CadRasterImage))
                {
                    if (entity.DistanceTo(cursorWorld, out _) <= maxWorldDist * 2.2)
                    {
                        _nearbyEntities.Add(entity);
                    }
                }

                switch (entity)
                {
                    case CadLine line:
                        ProcessSegmentSnaps(
                            line.Start,
                            line.End,
                            cursorWorld,
                            maxWorldDist,
                            referenceBasePoint,
                            wantExt,
                            checkPerp,
                            checkNearest,
                            Consider);
                        break;

                    case CadPolyline poly:
                        ProcessPolylineSnaps(
                            poly,
                            cursorWorld,
                            maxWorldDist,
                            referenceBasePoint,
                            wantExt,
                            checkPerp,
                            checkTan,
                            checkQuad,
                            checkGCen,
                            checkIntersections,
                            checkNearest,
                            Consider);
                        break;

                    case CadCircle circle:
                        ProcessCircleSnaps(
                            circle,
                            cursorWorld,
                            maxWorldDist,
                            referenceBasePoint,
                            checkPerp,
                            checkTan,
                            checkQuad,
                            checkNearest,
                            Consider);
                        break;

                    case CadArc arc:
                        ProcessArcSnaps(
                            arc.Center,
                            arc.Radius,
                            arc.StartAngle,
                            arc.EndAngle,
                            includeEndpoints: true,
                            cursorWorld,
                            maxWorldDist,
                            referenceBasePoint,
                            wantExt,
                            checkPerp,
                            checkTan,
                            checkQuad,
                            checkNearest,
                            Consider);
                        break;

                    case CadText text:
                        ProcessTextSnaps(text, cursorWorld, maxWorldDist, Consider);
                        break;

                    case CadDimension dim:
                        ProcessDimensionSnaps(
                            dim,
                            cursorWorld,
                            maxWorldDist,
                            referenceBasePoint,
                            wantExt,
                            checkPerp,
                            checkNearest,
                            Consider);
                        break;

                    case CadRasterImage img:
                        img.GetWorldCorners(out Point2D ibl, out Point2D ibr, out Point2D itr, out Point2D itl);
                        Consider(ibl, SnapMode.Endpoint, cursorWorld.DistanceTo(ibl), 0.85);
                        Consider(ibr, SnapMode.Endpoint, cursorWorld.DistanceTo(ibr), 0.85);
                        Consider(itr, SnapMode.Endpoint, cursorWorld.DistanceTo(itr), 0.85);
                        Consider(itl, SnapMode.Endpoint, cursorWorld.DistanceTo(itl), 0.85);
                        Consider(img.Position, SnapMode.Insertion, cursorWorld.DistanceTo(img.Position), 0.88);
                        if (checkGCen)
                            Consider(img.Center, SnapMode.GeometricCenter, cursorWorld.DistanceTo(img.Center), 0.95);
                        break;
                }
            }

            // Daha önce uç noktasının üzerinden geçilmiş doğruların uzak uzantılarını (AutoCAD Acquired Extension) kontrol et
            if (wantExt && _acquiredExtensions.Count > 0)
            {
                for (int i = 0; i < _acquiredExtensions.Count; i++)
                {
                    var seg = _acquiredExtensions[i];
                    ConsiderLineExtension(seg.Start, seg.End, cursorWorld, maxWorldDist, maxExtWorld: Math.Max(seg.Start.DistanceTo(seg.End) * 500.0, maxWorldDist * 100.0), Consider);
                }

                // İki kazanılmış uzantı doğrusunun uzantı kesişimi (Extended Intersection)
                if (_acquiredExtensions.Count >= 2)
                {
                    for (int i = 0; i < _acquiredExtensions.Count - 1; i++)
                    {
                        for (int j = i + 1; j < _acquiredExtensions.Count; j++)
                        {
                            var hits = IntersectionSolver.IntersectLineLine(
                                _acquiredExtensions[i].Start,
                                _acquiredExtensions[i].End,
                                _acquiredExtensions[j].Start,
                                _acquiredExtensions[j].End,
                                extendA: true,
                                extendB: true);

                            for (int h = 0; h < hits.Count; h++)
                            {
                                double dHit = cursorWorld.DistanceTo(hits[h]);
                                if (dHit <= maxWorldDist)
                                {
                                    Point2D origin = _acquiredExtensions[i].Start.DistanceTo(hits[h]) < _acquiredExtensions[i].End.DistanceTo(hits[h])
                                        ? _acquiredExtensions[i].Start
                                        : _acquiredExtensions[i].End;
                                    Consider(hits[h], SnapMode.Intersection, dHit, 0.96, origin);
                                }
                            }
                        }
                    }
                }
            }

            // İmleç yakınındaki aday nesne çiftlerinin analitik kesişimlerini kontrol et (Line, Polyline/Rect, Arc, Circle, Dimension)
            if (checkIntersections && _nearbyEntities.Count >= 2)
            {
                int limit = Math.Min(_nearbyEntities.Count, 24);
                for (int i = 0; i < limit - 1; i++)
                {
                    for (int j = i + 1; j < limit; j++)
                    {
                        CheckPairIntersections(_nearbyEntities[i], _nearbyEntities[j], cursorWorld, maxWorldDist, Consider);
                    }
                }
            }

            return best;
        }

        private delegate void ConsiderDelegate(Point2D pt, SnapMode mode, double actualDist, double priorityWeight = 1.0, Point2D? guideOrigin = null);

        private void RegisterExtensionSegmentIfNearEndpoint(Point2D a, Point2D b, Point2D cursorWorld, double maxWorldDist)
        {
            if (a.DistanceTo(b) <= 1e-6) return;
            if (cursorWorld.DistanceTo(a) > maxWorldDist * 1.15 && cursorWorld.DistanceTo(b) > maxWorldDist * 1.15)
                return;

            for (int i = 0; i < _acquiredExtensions.Count; i++)
            {
                if (_acquiredExtensions[i].Start.DistanceTo(a) < 1e-5 && _acquiredExtensions[i].End.DistanceTo(b) < 1e-5)
                    return;
            }

            _acquiredExtensions.Add(new AcquiredExtensionSegment { Start = a, End = b });
            if (_acquiredExtensions.Count > 3)
                _acquiredExtensions.RemoveAt(0);
        }

        private void ProcessSegmentSnaps(
            Point2D a,
            Point2D b,
            Point2D cursorWorld,
            double maxWorldDist,
            Point2D? referenceBasePoint,
            bool wantExt,
            bool checkPerp,
            bool checkNearest,
            ConsiderDelegate consider)
        {
            double dStart = cursorWorld.DistanceTo(a);
            double dEnd = cursorWorld.DistanceTo(b);
            consider(a, SnapMode.Endpoint, dStart, 0.78);
            consider(b, SnapMode.Endpoint, dEnd, 0.78);

            Point2D mid = Point2D.Midpoint(a, b);
            consider(mid, SnapMode.Midpoint, cursorWorld.DistanceTo(mid), 0.94);

            if (checkPerp && referenceBasePoint.HasValue)
            {
                ConsiderSegmentPerpendicular(a, b, referenceBasePoint.Value, cursorWorld, maxWorldDist, consider);
            }

            if (wantExt)
            {
                RegisterExtensionSegmentIfNearEndpoint(a, b, cursorWorld, maxWorldDist);
                ConsiderLineExtension(a, b, cursorWorld, maxWorldDist, maxExtWorld: maxWorldDist * 4.5, consider);
            }

            if (checkNearest)
            {
                double dNear = GeometryMath.DistancePointToSegment(cursorWorld, a, b, out Point2D nearPt);
                // Nearest her zaman spesifik anahtar noktalardan (End/Mid/Perp/Int) daha düşük önceliklidir (ağırlık 2.35)
                consider(nearPt, SnapMode.Nearest, dNear, 2.35);
            }
        }

        private static void ConsiderSegmentPerpendicular(
            Point2D a,
            Point2D b,
            Point2D refPt,
            Point2D cursorWorld,
            double maxWorldDist,
            ConsiderDelegate consider)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-12) return;

            double t = ((refPt.X - a.X) * dx + (refPt.Y - a.Y) * dy) / lenSq;
            Point2D foot = new Point2D(a.X + t * dx, a.Y + t * dy);
            if (foot.DistanceTo(refPt) < 1e-6)
                return;

            double dCursorToFoot = cursorWorld.DistanceTo(foot);
            if (dCursorToFoot > maxWorldDist)
                return;

            // Doğru parçası üzerindeyse tam öncelik; doğrunun yakın uzantısındaysa (Extended Perpendicular) hafif kılavuzla yakala
            if (t >= -1e-5 && t <= 1.0 + 1e-5)
            {
                consider(foot, SnapMode.Perpendicular, dCursorToFoot, 0.90);
            }
            else if (t >= -2.5 && t <= 3.5)
            {
                Point2D guideStart = t < 0.0 ? a : b;
                consider(foot, SnapMode.Perpendicular, dCursorToFoot, 1.05, guideStart);
            }
        }

        private static void ConsiderLineExtension(
            Point2D a,
            Point2D b,
            Point2D cursorWorld,
            double maxWorldDist,
            double maxExtWorld,
            ConsiderDelegate consider)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-10) return;

            double t = ((cursorWorld.X - a.X) * dx + (cursorWorld.Y - a.Y) * dy) / lenSq;
            if (t >= -1e-4 && t <= 1.0 + 1e-4)
                return;

            Point2D proj = new Point2D(a.X + t * dx, a.Y + t * dy);
            double perpDist = cursorWorld.DistanceTo(proj);
            if (perpDist > maxWorldDist * 0.85)
                return;

            Point2D anchor = t < 0.0 ? a : b;
            double extDist = anchor.DistanceTo(proj);
            if (extDist <= maxWorldDist * 0.35 || extDist > maxExtWorld)
                return;

            consider(proj, SnapMode.Extension, perpDist, 1.35, anchor);
        }

        private void ProcessPolylineSnaps(
            CadPolyline poly,
            Point2D cursorWorld,
            double maxWorldDist,
            Point2D? referenceBasePoint,
            bool wantExt,
            bool checkPerp,
            bool checkTan,
            bool checkQuad,
            bool checkGCen,
            bool checkIntersections,
            bool checkNearest,
            ConsiderDelegate consider)
        {
            int vCount = poly.Vertices.Count;
            if (vCount == 0) return;

            if (vCount == 1)
            {
                double dNode = cursorWorld.DistanceTo(poly.Vertices[0].Position);
                consider(poly.Vertices[0].Position, SnapMode.Node, dNode, 0.85);
                consider(poly.Vertices[0].Position, SnapMode.Endpoint, dNode, 0.80);
                return;
            }

            // 1. Tüm Köşeler -> Endpoint
            for (int v = 0; v < vCount; v++)
            {
                Point2D vp = poly.Vertices[v].Position;
                if (Math.Abs(vp.X - cursorWorld.X) <= maxWorldDist && Math.Abs(vp.Y - cursorWorld.Y) <= maxWorldDist)
                {
                    consider(vp, SnapMode.Endpoint, cursorWorld.DistanceTo(vp), 0.78);
                }
            }

            // 2. Kapalı Poligon / Dikdörtgen (Rectangle) Geometrik Merkezi (GCEN — Alan Ağırlık Merkezi)
            bool effectivelyClosed = poly.IsClosed ||
                                     (vCount >= 3 && poly.Vertices[0].Position.DistanceTo(poly.Vertices[vCount - 1].Position) <= 1e-4);

            if (checkGCen && effectivelyClosed && vCount >= 3)
            {
                Point2D gcen = ComputePolygonGeometricCenter(poly);
                double dGcen = cursorWorld.DistanceTo(gcen);
                if (dGcen <= maxWorldDist)
                {
                    consider(gcen, SnapMode.GeometricCenter, dGcen, 0.92);
                }
                else if (!checkNearest)
                {
                    // Nearest kapalıyken dikdörtgen/kapalı kontur kenarına dokunulduğunda merkezi de aday tut
                    BoundingBox2D pb = poly.GetBounds();
                    if (pb.Inflated(maxWorldDist).Contains(cursorWorld))
                    {
                        double dEdge = poly.DistanceTo(cursorWorld, out _);
                        if (dEdge <= maxWorldDist * 0.75)
                            consider(gcen, SnapMode.GeometricCenter, dEdge, 1.85);
                    }
                }
            }

            // 3. Her Segment İçin Midpoint, Center, Quadrant, Perpendicular, Tangent, Extension
            int segCount = poly.SegmentCount;
            for (int s = 0; s < segCount; s++)
            {
                poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                if (Math.Abs(bulge) > 1e-6 &&
                    GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                {
                    ProcessArcSnaps(
                        c,
                        r,
                        sDeg,
                        eDeg,
                        includeEndpoints: false,
                        cursorWorld,
                        maxWorldDist,
                        referenceBasePoint,
                        wantExt,
                        checkPerp,
                        checkTan,
                        checkQuad,
                        checkNearest: false,
                        consider);
                }
                else
                {
                    Point2D mid = Point2D.Midpoint(p1, p2);
                    if (Math.Abs(mid.X - cursorWorld.X) <= maxWorldDist && Math.Abs(mid.Y - cursorWorld.Y) <= maxWorldDist)
                        consider(mid, SnapMode.Midpoint, cursorWorld.DistanceTo(mid), 0.94);

                    if (checkPerp && referenceBasePoint.HasValue)
                        ConsiderSegmentPerpendicular(p1, p2, referenceBasePoint.Value, cursorWorld, maxWorldDist, consider);

                    if (wantExt)
                    {
                        RegisterExtensionSegmentIfNearEndpoint(p1, p2, cursorWorld, maxWorldDist);
                        ConsiderLineExtension(p1, p2, cursorWorld, maxWorldDist, maxExtWorld: maxWorldDist * 4.5, consider);
                    }
                }
            }

            // 4. Polyline'ın kendi kendini kestiği iç kesişim noktaları (Self-Intersections)
            if (checkIntersections && segCount >= 3 && segCount <= 128)
            {
                for (int i = 0; i < segCount - 2; i++)
                {
                    poly.GetSegment(i, out Point2D a1, out Point2D a2, out double b1);
                    if (Math.Abs(b1) > 1e-6) continue;

                    for (int j = i + 2; j < segCount; j++)
                    {
                        if (poly.IsClosed && i == 0 && j == segCount - 1) continue;
                        poly.GetSegment(j, out Point2D c1, out Point2D c2, out double b2);
                        if (Math.Abs(b2) > 1e-6) continue;

                        var selfHits = IntersectionSolver.IntersectLineLine(a1, a2, c1, c2, extendA: false, extendB: false);
                        for (int k = 0; k < selfHits.Count; k++)
                        {
                            consider(selfHits[k], SnapMode.Intersection, cursorWorld.DistanceTo(selfHits[k]), 0.93);
                        }
                    }
                }
            }

            // 5. Nearest
            if (checkNearest)
            {
                double dNear = poly.DistanceTo(cursorWorld, out Point2D nearPt);
                consider(nearPt, SnapMode.Nearest, dNear, 2.35);
            }
        }

        private static Point2D ComputePolygonGeometricCenter(CadPolyline poly)
        {
            int n = poly.Vertices.Count;
            if (n > 1 && poly.Vertices[0].Position.DistanceTo(poly.Vertices[n - 1].Position) <= 1e-6)
                n--;

            if (n <= 0) return Point2D.Zero;
            if (n == 1) return poly.Vertices[0].Position;
            if (n == 2) return Point2D.Midpoint(poly.Vertices[0].Position, poly.Vertices[1].Position);

            // Shoelace alan ağırlıklı geometrik merkez (dikdörtgen ve tüm dışbükey/içbükey poligonlar için tam merkez)
            double signedArea2 = 0.0;
            double cx = 0.0;
            double cy = 0.0;

            for (int i = 0; i < n; i++)
            {
                Point2D p0 = poly.Vertices[i].Position;
                Point2D p1 = poly.Vertices[(i + 1) % n].Position;
                double cross = p0.X * p1.Y - p1.X * p0.Y;
                signedArea2 += cross;
                cx += (p0.X + p1.X) * cross;
                cy += (p0.Y + p1.Y) * cross;
            }

            if (Math.Abs(signedArea2) > 1e-7)
            {
                double inv = 1.0 / (3.0 * signedArea2);
                return new Point2D(cx * inv, cy * inv);
            }

            return poly.GetBounds().Center;
        }

        private static void ProcessCircleSnaps(
            CadCircle circle,
            Point2D cursorWorld,
            double maxWorldDist,
            Point2D? referenceBasePoint,
            bool checkPerp,
            bool checkTan,
            bool checkQuad,
            bool checkNearest,
            ConsiderDelegate consider)
        {
            Point2D c = circle.Center;
            double r = circle.Radius;
            double distToCenter = cursorWorld.DistanceTo(c);

            // 1. Center (doğrudan merkez üzerinde yüksek öncelik; çember çeperine dokunulduğunda Quadrant/Tan/Perp'i ezmemek için daha düşük öncelik)
            consider(c, SnapMode.Center, distToCenter, 0.88);
            double distToRim = Math.Abs(distToCenter - r);
            if (!checkNearest && distToRim <= maxWorldDist)
            {
                consider(c, SnapMode.Center, distToRim, 1.55);
            }

            // 2. Quadrant (0°, 90°, 180°, 270°)
            if (checkQuad)
            {
                Point2D q0 = new Point2D(c.X + r, c.Y);
                Point2D q90 = new Point2D(c.X, c.Y + r);
                Point2D q180 = new Point2D(c.X - r, c.Y);
                Point2D q270 = new Point2D(c.X, c.Y - r);

                consider(q0, SnapMode.Quadrant, cursorWorld.DistanceTo(q0), 0.86);
                consider(q90, SnapMode.Quadrant, cursorWorld.DistanceTo(q90), 0.86);
                consider(q180, SnapMode.Quadrant, cursorWorld.DistanceTo(q180), 0.86);
                consider(q270, SnapMode.Quadrant, cursorWorld.DistanceTo(q270), 0.86);
            }

            // 3. Perpendicular (Radyal dik kesişim — iki çemberi birbirine tam teğet yapmak için de çalışır!)
            if (checkPerp && referenceBasePoint.HasValue)
            {
                double dRef = c.DistanceTo(referenceBasePoint.Value);
                if (dRef > 1e-6)
                {
                    double ang = c.AngleToDegrees(referenceBasePoint.Value);
                    Point2D n1 = Point2D.Polar(c, r, ang);
                    Point2D n2 = Point2D.Polar(c, r, ang + 180.0);
                    consider(n1, SnapMode.Perpendicular, cursorWorld.DistanceTo(n1), 0.90);
                    consider(n2, SnapMode.Perpendicular, cursorWorld.DistanceTo(n2), 0.90);
                }
            }

            // 4. Tangent (Dış baz noktasından çembere analitik teğet değme noktaları)
            if (checkTan && referenceBasePoint.HasValue)
            {
                double dRef = c.DistanceTo(referenceBasePoint.Value);
                if (dRef > r + 1e-6)
                {
                    double baseAng = c.AngleToDegrees(referenceBasePoint.Value);
                    double alphaDeg = Math.Acos(Math.Max(-1.0, Math.Min(1.0, r / dRef))) * 180.0 / Math.PI;
                    Point2D t1 = Point2D.Polar(c, r, baseAng + alphaDeg);
                    Point2D t2 = Point2D.Polar(c, r, baseAng - alphaDeg);
                    consider(t1, SnapMode.Tangent, cursorWorld.DistanceTo(t1), 0.89);
                    consider(t2, SnapMode.Tangent, cursorWorld.DistanceTo(t2), 0.89);
                }
            }

            // 5. Nearest
            if (checkNearest && distToRim <= maxWorldDist)
            {
                circle.DistanceTo(cursorWorld, out Point2D nearPt);
                consider(nearPt, SnapMode.Nearest, distToRim, 2.35);
            }
        }

        private static void ProcessArcSnaps(
            Point2D center,
            double radius,
            double startDeg,
            double endDeg,
            bool includeEndpoints,
            Point2D cursorWorld,
            double maxWorldDist,
            Point2D? referenceBasePoint,
            bool wantExt,
            bool checkPerp,
            bool checkTan,
            bool checkQuad,
            bool checkNearest,
            ConsiderDelegate consider)
        {
            double sweep = GeometryMath.GetSweepDegreesCCW(startDeg, endDeg);
            Point2D startPt = Point2D.Polar(center, radius, startDeg);
            Point2D endPt = Point2D.Polar(center, radius, endDeg);
            Point2D midPt = Point2D.Polar(center, radius, startDeg + sweep * 0.5);

            if (includeEndpoints)
            {
                consider(startPt, SnapMode.Endpoint, cursorWorld.DistanceTo(startPt), 0.78);
                consider(endPt, SnapMode.Endpoint, cursorWorld.DistanceTo(endPt), 0.78);
            }

            consider(midPt, SnapMode.Midpoint, cursorWorld.DistanceTo(midPt), 0.94);

            // Center
            double distToCenter = cursorWorld.DistanceTo(center);
            consider(center, SnapMode.Center, distToCenter, 0.88);
            double distToArc = GeometryMath.DistancePointToArc(cursorWorld, center, radius, startDeg, endDeg, out Point2D closestOnArc);
            if (!checkNearest && distToArc <= maxWorldDist)
            {
                consider(center, SnapMode.Center, distToArc, 1.55);
            }

            // Quadrant (yalnızca yay süpürme açısı içinde kalan çeyrek noktalar)
            if (checkQuad)
            {
                double[] quadAngles = { 0.0, 90.0, 180.0, 270.0 };
                for (int q = 0; q < 4; q++)
                {
                    double qa = quadAngles[q];
                    if (GeometryMath.IsAngleInSweepCCW(qa, startDeg, endDeg, 1e-4))
                    {
                        Point2D qp = Point2D.Polar(center, radius, qa);
                        consider(qp, SnapMode.Quadrant, cursorWorld.DistanceTo(qp), 0.86);
                    }
                }
            }

            // Perpendicular
            if (checkPerp && referenceBasePoint.HasValue)
            {
                double dRef = center.DistanceTo(referenceBasePoint.Value);
                if (dRef > 1e-6)
                {
                    double ang = center.AngleToDegrees(referenceBasePoint.Value);
                    double[] radAngles = { ang, GeometryMath.NormalizeAngleDegrees(ang + 180.0) };
                    for (int k = 0; k < 2; k++)
                    {
                        if (GeometryMath.IsAngleInSweepCCW(radAngles[k], startDeg, endDeg, 1e-4))
                        {
                            Point2D np = Point2D.Polar(center, radius, radAngles[k]);
                            consider(np, SnapMode.Perpendicular, cursorWorld.DistanceTo(np), 0.90);
                        }
                    }
                }
            }

            // Tangent
            if (checkTan && referenceBasePoint.HasValue)
            {
                double dRef = center.DistanceTo(referenceBasePoint.Value);
                if (dRef > radius + 1e-6)
                {
                    double baseAng = center.AngleToDegrees(referenceBasePoint.Value);
                    double alphaDeg = Math.Acos(Math.Max(-1.0, Math.Min(1.0, radius / dRef))) * 180.0 / Math.PI;
                    double[] tanAngles =
                    {
                        GeometryMath.NormalizeAngleDegrees(baseAng + alphaDeg),
                        GeometryMath.NormalizeAngleDegrees(baseAng - alphaDeg)
                    };
                    for (int k = 0; k < 2; k++)
                    {
                        if (GeometryMath.IsAngleInSweepCCW(tanAngles[k], startDeg, endDeg, 1e-4))
                        {
                            Point2D tp = Point2D.Polar(center, radius, tanAngles[k]);
                            consider(tp, SnapMode.Tangent, cursorWorld.DistanceTo(tp), 0.89);
                        }
                    }
                }
            }

            // Arc Extension (yayın dairesel yörüngesi boyunca uç dışındaki uzantı)
            if (wantExt && distToCenter > 1e-6)
            {
                double rimDist = Math.Abs(distToCenter - radius);
                if (rimDist <= maxWorldDist * 0.85)
                {
                    double curAng = center.AngleToDegrees(cursorWorld);
                    if (!GeometryMath.IsAngleInSweepCCW(curAng, startDeg, endDeg, 1e-4))
                    {
                        Point2D onCircle = Point2D.Polar(center, radius, curAng);
                        double dToStart = onCircle.DistanceTo(startPt);
                        double dToEnd = onCircle.DistanceTo(endPt);
                        Point2D anchor = dToStart <= dToEnd ? startPt : endPt;
                        double chordDist = Math.Min(dToStart, dToEnd);
                        if (chordDist > maxWorldDist * 0.35 && chordDist <= Math.Max(radius * 1.5, maxWorldDist * 6.0))
                        {
                            consider(onCircle, SnapMode.Extension, rimDist, 1.38, anchor);
                        }
                    }
                }
            }

            // Nearest
            if (checkNearest && distToArc <= maxWorldDist)
            {
                consider(closestOnArc, SnapMode.Nearest, distToArc, 2.35);
            }
        }

        private static void ProcessTextSnaps(
            CadText text,
            Point2D cursorWorld,
            double maxWorldDist,
            ConsiderDelegate consider)
        {
            double dPos = cursorWorld.DistanceTo(text.Position);
            consider(text.Position, SnapMode.Insertion, dPos, 0.82);
            consider(text.Position, SnapMode.Node, dPos, 0.90);
            consider(text.Position, SnapMode.Endpoint, dPos, 0.95);

            // Yazı taban çizgisi sağ ucu ve orta noktasını da yakalanabilir yap
            int charCount = Math.Max(1, (text.Text ?? string.Empty).Length);
            double approxWidth = Math.Max(text.Height * 0.65, charCount * text.Height * 0.68 * Math.Max(0.2, text.LetterSpacing));
            Point2D baselineEnd = Point2D.Polar(text.Position, approxWidth, text.Rotation);
            Point2D baselineMid = Point2D.Midpoint(text.Position, baselineEnd);

            double dEnd = cursorWorld.DistanceTo(baselineEnd);
            if (dEnd <= maxWorldDist)
                consider(baselineEnd, SnapMode.Endpoint, dEnd, 1.05);

            double dMid = cursorWorld.DistanceTo(baselineMid);
            if (dMid <= maxWorldDist)
                consider(baselineMid, SnapMode.Midpoint, dMid, 1.08);
        }

        private void ProcessDimensionSnaps(
            CadDimension dim,
            Point2D cursorWorld,
            double maxWorldDist,
            Point2D? referenceBasePoint,
            bool wantExt,
            bool checkPerp,
            bool checkNearest,
            ConsiderDelegate consider)
        {
            dim.ComputeGeometry(
                out Point2D e1s,
                out Point2D e1e,
                out Point2D e2s,
                out Point2D e2e,
                out Point2D dA,
                out Point2D dB,
                out Point2D textCenter);

            consider(dim.FirstPoint, SnapMode.Endpoint, cursorWorld.DistanceTo(dim.FirstPoint), 0.80);
            consider(dim.SecondPoint, SnapMode.Endpoint, cursorWorld.DistanceTo(dim.SecondPoint), 0.80);
            consider(dA, SnapMode.Endpoint, cursorWorld.DistanceTo(dA), 0.84);
            consider(dB, SnapMode.Endpoint, cursorWorld.DistanceTo(dB), 0.84);

            consider(textCenter, SnapMode.Midpoint, cursorWorld.DistanceTo(textCenter), 0.94);
            consider(textCenter, SnapMode.Insertion, cursorWorld.DistanceTo(textCenter), 0.96);
            consider(dim.DimensionLinePoint, SnapMode.Node, cursorWorld.DistanceTo(dim.DimensionLinePoint), 0.92);

            ProcessSegmentSnaps(dA, dB, cursorWorld, maxWorldDist, referenceBasePoint, wantExt, checkPerp, checkNearest, consider);
            ProcessSegmentSnaps(e1s, e1e, cursorWorld, maxWorldDist, referenceBasePoint, wantExt: false, checkPerp, checkNearest, consider);
            ProcessSegmentSnaps(e2s, e2e, cursorWorld, maxWorldDist, referenceBasePoint, wantExt: false, checkPerp, checkNearest, consider);
        }

        private static void CheckPairIntersections(
            CadEntity a,
            CadEntity b,
            Point2D cursorWorld,
            double maxWorldDist,
            ConsiderDelegate consider)
        {
            // Dimension alt çizgilerinin de diğer nesnelerle kesişimini destekle
            if (a is CadDimension dimA)
            {
                CheckDimensionEntityIntersections(dimA, b, cursorWorld, maxWorldDist, consider);
                return;
            }
            if (b is CadDimension dimB)
            {
                CheckDimensionEntityIntersections(dimB, a, cursorWorld, maxWorldDist, consider);
                return;
            }

            var ips = IntersectionSolver.FindEntityIntersections(a, b);
            for (int k = 0; k < ips.Count; k++)
            {
                consider(ips[k], SnapMode.Intersection, cursorWorld.DistanceTo(ips[k]), 0.91);
            }
        }

        private static void CheckDimensionEntityIntersections(
            CadDimension dim,
            CadEntity other,
            Point2D cursorWorld,
            double maxWorldDist,
            ConsiderDelegate consider)
        {
            if (other is CadDimension) return;
            dim.ComputeGeometry(out Point2D e1s, out Point2D e1e, out Point2D e2s, out Point2D e2e, out Point2D dA, out Point2D dB, out _);
            CadLine[] segs = { new CadLine(dA, dB), new CadLine(e1s, e1e), new CadLine(e2s, e2e) };
            for (int s = 0; s < 3; s++)
            {
                var ips = IntersectionSolver.FindEntityIntersections(segs[s], other);
                for (int k = 0; k < ips.Count; k++)
                {
                    consider(ips[k], SnapMode.Intersection, cursorWorld.DistanceTo(ips[k]), 0.95);
                }
            }
        }
    }
}
