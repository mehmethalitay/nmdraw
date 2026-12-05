using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class FilletTool : IEditorTool
    {
        private enum Step { PickFirst, EnterRadius, PickSecond }

        public static double DefaultRadius
        {
            get => _lastRadius;
            set { if (value >= 0.0) _lastRadius = value; }
        }

        private static double _lastRadius = 0.0;

        private static readonly SKPaint DiscardedStubPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            Color = new SKColor(0xEF, 0x44, 0x44, 0x90),
            PathEffect = SKPathEffect.CreateDash(new[] { 4f, 4f }, 0f),
            IsAntialias = true
        };

        private EditorContext _ctx;
        private Step _step;
        private CadEntity _firstEntity;
        private Point2D _firstPickPoint;
        private List<CadEntity> _previewEntities;
        private List<CadEntity> _previewRemovedOriginals;
        private SKPoint _cursorScreen;

        public string Name => "FILLET";
        public bool ShowPickbox => _step == Step.PickFirst || _step == Step.PickSecond;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _firstEntity = null;
            _previewEntities = null;
            _ctx.Document.ClearSelection();
            _step = Step.PickFirst;
            _ctx.LogMessage("Komut: FILLET");
            UpdateFirstPrompt();
        }

        public void OnCancel()
        {
            _firstEntity = null;
            _previewEntities = null;
            _ctx?.Document?.ClearSelection();
        }

        private void UpdateFirstPrompt()
        {
            _ctx.SetPrompt(string.Format(
                CultureInfo.InvariantCulture,
                "FILLET (R={0:F2}) — İlk çizgi/yayı seçin veya [Yarıçap için R yazın]:",
                _lastRadius));
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _cursorScreen = screenPos;
            if (_step == Step.PickSecond && _firstEntity != null)
            {
                _previewEntities = null;
                _previewRemovedOriginals = null;
                double pickTol = 7.0 / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
                var second = _ctx.Document.FindEntityAt(rawWorld, pickTol);
                if (second != null && TryBuildFillet(_firstEntity, _firstPickPoint, second, rawWorld, _lastRadius, out List<CadEntity> rem, out List<CadEntity> added))
                {
                    _previewEntities = added;
                    _previewRemovedOriginals = rem;
                }
                _ctx.RequestRedraw();
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.Document.ClearSelection();
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            double pickTol = 7.0 / Math.Max(_ctx.Camera.Zoom, 1e-6);
            var hit = _ctx.Document.FindEntityAt(rawWorld, pickTol);
            if (hit == null) return;

            if (_step == Step.PickFirst)
            {
                if (!(hit is CadLine || hit is CadArc || hit is CadPolyline))
                {
                    _ctx.LogMessage("Fillet için Line, Arc veya Polyline seçin.");
                    return;
                }

                _ctx.Document.ClearSelection();
                hit.IsSelected = true;
                _ctx.Document.NotifySelectionChanged();
                _firstEntity = hit;
                _firstPickPoint = rawWorld;
                _step = Step.PickSecond;
                _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "FILLET (R={0:F2}) — İkinci çizgi/yayı seçin:", _lastRadius));
                _ctx.RequestRedraw();
            }
            else if (_step == Step.PickSecond)
            {
                if (TryBuildFillet(_firstEntity, _firstPickPoint, hit, rawWorld, _lastRadius, out List<CadEntity> toRemove, out List<CadEntity> toAdd))
                {
                    _ctx.Document.ClearSelection();
                    _ctx.Document.ApplyBatchEditWithUndo(toRemove, toAdd, "Köşe Birleştir / Yuvarlat (Fillet)");
                    _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "Fillet uygulandı (R={0:F2}).", _lastRadius));
                    _ctx.ReturnToDefaultTool();
                }
                else
                {
                    _ctx.LogMessage("Seçilen nesneler arasında bu yarıçapla geçerli teğet/köşe oluşturulamadı.");
                }
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();

            if (_step == Step.EnterRadius)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    _step = Step.PickFirst;
                    UpdateFirstPrompt();
                    return true;
                }

                if (CommandInputParser.TryParseDouble(trimmed, out double r) && r >= 0.0)
                {
                    _lastRadius = r < 1e-6 ? 0.0 : r;
                    _step = Step.PickFirst;
                    UpdateFirstPrompt();
                    return true;
                }

                _ctx.LogMessage("Geçersiz yarıçap. 0 veya pozitif bir sayı girin.");
                return true;
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                _ctx.Document.ClearSelection();
                _ctx.ReturnToDefaultTool();
                return true;
            }

            if (string.Equals(trimmed, "R", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "RADIUS", StringComparison.OrdinalIgnoreCase))
            {
                _step = Step.EnterRadius;
                _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "FILLET — Köşe yarıçapını girin <{0:F2}>:", _lastRadius));
                return true;
            }

            if (trimmed.StartsWith("R", StringComparison.OrdinalIgnoreCase) &&
                CommandInputParser.TryParseDouble(trimmed.Substring(1), out double inlineR) && inlineR >= 0.0)
            {
                _lastRadius = inlineR < 1e-6 ? 0.0 : inlineR;
                UpdateFirstPrompt();
                return true;
            }

            return false;
        }

        public static bool TryBuildFillet(
            CadEntity e1,
            Point2D pick1,
            CadEntity e2,
            Point2D pick2,
            double radius,
            out List<CadEntity> toRemove,
            out List<CadEntity> toAdd)
        {
            toRemove = new List<CadEntity>();
            toAdd = new List<CadEntity>();

            // Aynı Polyline'ın komşu iki düz kenarı
            if (ReferenceEquals(e1, e2) && e1 is CadPolyline samePoly)
            {
                return TryFilletSamePolyline(samePoly, pick1, pick2, radius, out toRemove, out toAdd);
            }

            if (ReferenceEquals(e1, e2))
                return false;

            if (e1 is CadLine line1 && e2 is CadLine line2)
                return TryFilletLineLine(line1, pick1, line2, pick2, radius, out toRemove, out toAdd);

            if (e1 is CadLine la && e2 is CadArc aa)
                return TryFilletLineArc(la, pick1, aa, pick2, radius, out toRemove, out toAdd);

            if (e1 is CadArc ab && e2 is CadLine lb)
                return TryFilletLineArc(lb, pick2, ab, pick1, radius, out toRemove, out toAdd);

            if (e1 is CadArc arc1 && e2 is CadArc arc2)
                return TryFilletArcArc(arc1, pick1, arc2, pick2, radius, out toRemove, out toAdd);

            return false;
        }

        private static bool TryFilletLineLine(
            CadLine l1,
            Point2D pick1,
            CadLine l2,
            Point2D pick2,
            double radius,
            out List<CadEntity> toRemove,
            out List<CadEntity> toAdd)
        {
            toRemove = new List<CadEntity>();
            toAdd = new List<CadEntity>();

            var infHits = IntersectionSolver.IntersectLineLine(l1.Start, l1.End, l2.Start, l2.End, extendA: true, extendB: true);
            if (infHits.Count == 0)
                return false;

            Point2D corner = infHits[0];

            // Hangi uçların korunacağını belirle (t_pick ile t_corner karşılaştırması)
            Point2D keptEnd1 = ChooseKeptLineEndpoint(l1, pick1, corner);
            Point2D keptEnd2 = ChooseKeptLineEndpoint(l2, pick2, corner);

            if (keptEnd1.DistanceTo(corner) <= 1e-6 || keptEnd2.DistanceTo(corner) <= 1e-6)
                return false;

            // R == 0: Tam köşede uzat / buda (keskin köşe kapatma)
            if (radius <= 1e-6)
            {
                var nl1 = CreateTrimmedLinePreservingOrder(l1, keptEnd1, corner);
                var nl2 = CreateTrimmedLinePreservingOrder(l2, keptEnd2, corner);
                if (nl1.Length <= 1e-6 || nl2.Length <= 1e-6)
                    return false;

                toRemove.Add(l1);
                toRemove.Add(l2);
                toAdd.Add(nl1);
                toAdd.Add(nl2);
                return true;
            }

            // R > 0: Teğet yay + taşan uçları buda
            Point2D u1 = Normalize(keptEnd1 - corner);
            Point2D u2 = Normalize(keptEnd2 - corner);

            double dot = Math.Max(-1.0, Math.Min(1.0, u1.X * u2.X + u1.Y * u2.Y));
            double theta = Math.Acos(dot); // (0, PI)
            if (theta <= 1e-4 || Math.Abs(Math.PI - theta) <= 1e-4)
                return false;

            double halfTheta = theta * 0.5;
            double tanDist = radius / Math.Tan(halfTheta);
            double cenDist = radius / Math.Sin(halfTheta);

            // Teğet noktası korunan ucu aşmamalı
            if (tanDist >= keptEnd1.DistanceTo(corner) - 1e-5 || tanDist >= keptEnd2.DistanceTo(corner) - 1e-5)
                return false;

            Point2D t1 = corner + u1 * tanDist;
            Point2D t2 = corner + u2 * tanDist;
            Point2D bisector = Normalize(u1 + u2);
            Point2D arcCenter = corner + bisector * cenDist;

            double a1 = arcCenter.AngleToDegrees(t1);
            double a2 = arcCenter.AngleToDegrees(t2);
            double sweep12 = GeometryMath.GetSweepDegreesCCW(a1, a2);

            CadArc filletArc = sweep12 <= 180.0
                ? new CadArc(arcCenter, radius, a1, a2)
                : new CadArc(arcCenter, radius, a2, a1);
            filletArc.Layer = l1.Layer;
            filletArc.Color = l1.Color;

            var trimmed1 = CreateTrimmedLinePreservingOrder(l1, keptEnd1, t1);
            var trimmed2 = CreateTrimmedLinePreservingOrder(l2, keptEnd2, t2);

            toRemove.Add(l1);
            toRemove.Add(l2);
            toAdd.Add(trimmed1);
            toAdd.Add(trimmed2);
            toAdd.Add(filletArc);
            return true;
        }

        private static bool TryFilletLineArc(
            CadLine line,
            Point2D pickLine,
            CadArc arc,
            Point2D pickArc,
            double radius,
            out List<CadEntity> toRemove,
            out List<CadEntity> toAdd)
        {
            toRemove = new List<CadEntity>();
            toAdd = new List<CadEntity>();

            if (radius <= 1e-6)
            {
                // R=0: Doğruyu ve yayı en yakın kesişim noktasında buda/uzat
                var hits = IntersectionSolver.IntersectLineArc(line.Start, line.End, arc.Center, arc.Radius, arc.StartAngle, arc.EndAngle, extendLine: true, extendArc: true);
                if (hits.Count == 0) return false;

                Point2D corner = PickClosestPoint(hits, Point2D.Midpoint(pickLine, pickArc));
                Point2D keptLineEnd = ChooseKeptLineEndpoint(line, pickLine, corner);
                CadArc trimmedArc = TrimArcToPoint(arc, pickArc, corner);
                if (trimmedArc == null || keptLineEnd.DistanceTo(corner) <= 1e-6)
                    return false;

                toRemove.Add(line);
                toRemove.Add(arc);
                toAdd.Add(CreateTrimmedLinePreservingOrder(line, keptLineEnd, corner));
                toAdd.Add(trimmedArc);
                return true;
            }

            // R > 0: Doğrunun ±R paralel ötelenmiş doğruları ile yayın (R_arc ± R) çemberlerinin kesişimi = olası fillet merkezleri
            double dx = line.End.X - line.Start.X;
            double dy = line.End.Y - line.Start.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len <= 1e-6) return false;
            Point2D n = new Point2D(-dy / len, dx / len);

            var candidateCenters = new List<Point2D>();
            double[] lineSigns = { 1.0, -1.0 };
            var arcRadii = new List<double> { arc.Radius + radius };
            if (arc.Radius > radius + 1e-6)
                arcRadii.Add(arc.Radius - radius);

            foreach (double s in lineSigns)
            {
                Point2D shift = n * (s * radius);
                foreach (double rLocus in arcRadii)
                {
                    var pts = IntersectionSolver.IntersectLineCircle(line.Start + shift, line.End + shift, arc.Center, rLocus, extendLine: true);
                    candidateCenters.AddRange(pts);
                }
            }

            if (candidateCenters.Count == 0)
                return false;

            Point2D bestCenter = Point2D.Zero;
            Point2D bestTLine = Point2D.Zero;
            Point2D bestTArc = Point2D.Zero;
            double bestScore = double.PositiveInfinity;
            bool found = false;

            foreach (var cf in candidateCenters)
            {
                // Doğru üzerindeki teğet dik izdüşümü
                GeometryMath.DistancePointToSegment(cf, line.Start - (line.End - line.Start) * 100.0, line.End + (line.End - line.Start) * 100.0, out Point2D tLine);
                double dArcCenter = arc.Center.DistanceTo(cf);
                if (dArcCenter <= 1e-6) continue;
                Point2D tArc = Point2D.Polar(arc.Center, arc.Radius, arc.Center.AngleToDegrees(cf));
                if (Math.Abs(cf.DistanceTo(tArc) - radius) > 1e-3)
                {
                    // İç teğet durumu
                    tArc = Point2D.Polar(arc.Center, arc.Radius, cf.AngleToDegrees(arc.Center));
                }
                if (Math.Abs(cf.DistanceTo(tArc) - radius) > 1e-3)
                    continue;

                double score = tLine.DistanceTo(pickLine) + tArc.DistanceTo(pickArc);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestCenter = cf;
                    bestTLine = tLine;
                    bestTArc = tArc;
                    found = true;
                }
            }

            if (!found) return false;

            Point2D keptLine = ChooseKeptLineEndpoint(line, pickLine, bestTLine);
            CadArc newArc = TrimArcToPoint(arc, pickArc, bestTArc);
            if (newArc == null || keptLine.DistanceTo(bestTLine) <= 1e-6)
                return false;

            double a1 = bestCenter.AngleToDegrees(bestTLine);
            double a2 = bestCenter.AngleToDegrees(bestTArc);
            double sw = GeometryMath.GetSweepDegreesCCW(a1, a2);
            var filletArc = sw <= 180.0
                ? new CadArc(bestCenter, radius, a1, a2)
                : new CadArc(bestCenter, radius, a2, a1);
            filletArc.Layer = line.Layer;
            filletArc.Color = line.Color;

            toRemove.Add(line);
            toRemove.Add(arc);
            toAdd.Add(CreateTrimmedLinePreservingOrder(line, keptLine, bestTLine));
            toAdd.Add(newArc);
            toAdd.Add(filletArc);
            return true;
        }

        private static bool TryFilletArcArc(
            CadArc arc1,
            Point2D pick1,
            CadArc arc2,
            Point2D pick2,
            double radius,
            out List<CadEntity> toRemove,
            out List<CadEntity> toAdd)
        {
            toRemove = new List<CadEntity>();
            toAdd = new List<CadEntity>();

            if (radius <= 1e-6)
            {
                var hits = IntersectionSolver.IntersectArcArc(arc1.Center, arc1.Radius, arc1.StartAngle, arc1.EndAngle, arc2.Center, arc2.Radius, arc2.StartAngle, arc2.EndAngle, true, true);
                if (hits.Count == 0) return false;
                Point2D corner = PickClosestPoint(hits, Point2D.Midpoint(pick1, pick2));
                var na1 = TrimArcToPoint(arc1, pick1, corner);
                var na2 = TrimArcToPoint(arc2, pick2, corner);
                if (na1 == null || na2 == null) return false;
                toRemove.Add(arc1);
                toRemove.Add(arc2);
                toAdd.Add(na1);
                toAdd.Add(na2);
                return true;
            }

            var r1List = new List<double> { arc1.Radius + radius };
            if (arc1.Radius > radius + 1e-6) r1List.Add(arc1.Radius - radius);
            var r2List = new List<double> { arc2.Radius + radius };
            if (arc2.Radius > radius + 1e-6) r2List.Add(arc2.Radius - radius);

            Point2D bestCf = Point2D.Zero, bestT1 = Point2D.Zero, bestT2 = Point2D.Zero;
            double bestScore = double.PositiveInfinity;
            bool found = false;

            foreach (double r1 in r1List)
            {
                foreach (double r2 in r2List)
                {
                    var centers = IntersectionSolver.IntersectCircleCircle(arc1.Center, r1, arc2.Center, r2);
                    foreach (var cf in centers)
                    {
                        Point2D t1 = Point2D.Polar(arc1.Center, arc1.Radius, arc1.Center.AngleToDegrees(cf));
                        if (Math.Abs(cf.DistanceTo(t1) - radius) > 1e-3)
                            t1 = Point2D.Polar(arc1.Center, arc1.Radius, cf.AngleToDegrees(arc1.Center));

                        Point2D t2 = Point2D.Polar(arc2.Center, arc2.Radius, arc2.Center.AngleToDegrees(cf));
                        if (Math.Abs(cf.DistanceTo(t2) - radius) > 1e-3)
                            t2 = Point2D.Polar(arc2.Center, arc2.Radius, cf.AngleToDegrees(arc2.Center));

                        if (Math.Abs(cf.DistanceTo(t1) - radius) > 1e-3 || Math.Abs(cf.DistanceTo(t2) - radius) > 1e-3)
                            continue;

                        double score = t1.DistanceTo(pick1) + t2.DistanceTo(pick2);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestCf = cf;
                            bestT1 = t1;
                            bestT2 = t2;
                            found = true;
                        }
                    }
                }
            }

            if (!found) return false;

            var trimmed1 = TrimArcToPoint(arc1, pick1, bestT1);
            var trimmed2 = TrimArcToPoint(arc2, pick2, bestT2);
            if (trimmed1 == null || trimmed2 == null) return false;

            double a1 = bestCf.AngleToDegrees(bestT1);
            double a2 = bestCf.AngleToDegrees(bestT2);
            double sw = GeometryMath.GetSweepDegreesCCW(a1, a2);
            var filletArc = sw <= 180.0
                ? new CadArc(bestCf, radius, a1, a2)
                : new CadArc(bestCf, radius, a2, a1);
            filletArc.Layer = arc1.Layer;
            filletArc.Color = arc1.Color;

            toRemove.Add(arc1);
            toRemove.Add(arc2);
            toAdd.Add(trimmed1);
            toAdd.Add(trimmed2);
            toAdd.Add(filletArc);
            return true;
        }

        private static bool TryFilletSamePolyline(
            CadPolyline poly,
            Point2D pick1,
            Point2D pick2,
            double radius,
            out List<CadEntity> toRemove,
            out List<CadEntity> toAdd)
        {
            toRemove = new List<CadEntity>();
            toAdd = new List<CadEntity>();

            int segCount = poly.SegmentCount;
            if (segCount < 2) return false;

            int s1 = FindClosestPolylineSegment(poly, pick1);
            int s2 = FindClosestPolylineSegment(poly, pick2);
            if (s1 < 0 || s2 < 0 || s1 == s2) return false;

            // Komşu iki düz segment mi?
            int vCount = poly.Vertices.Count;
            int sharedVertexIdx = -1;
            int incomingSeg = -1;

            if ((s1 + 1) % vCount == s2 && (poly.IsClosed || s1 + 1 < vCount))
            {
                incomingSeg = s1;
                sharedVertexIdx = (s1 + 1) % vCount;
            }
            else if ((s2 + 1) % vCount == s1 && (poly.IsClosed || s2 + 1 < vCount))
            {
                incomingSeg = s2;
                sharedVertexIdx = (s2 + 1) % vCount;
            }

            if (sharedVertexIdx < 0)
                return false;

            int prevIdx = incomingSeg;
            int nextIdx = (sharedVertexIdx + 1) % vCount;

            if (Math.Abs(poly.Vertices[prevIdx].Bulge) > 1e-6 || Math.Abs(poly.Vertices[sharedVertexIdx].Bulge) > 1e-6)
                return false;

            Point2D pPrev = poly.Vertices[prevIdx].Position;
            Point2D pCorner = poly.Vertices[sharedVertexIdx].Position;
            Point2D pNext = poly.Vertices[nextIdx].Position;

            if (radius <= 1e-6)
                return false;

            Point2D u1 = Normalize(pPrev - pCorner);
            Point2D u2 = Normalize(pNext - pCorner);
            double dot = Math.Max(-1.0, Math.Min(1.0, u1.X * u2.X + u1.Y * u2.Y));
            double theta = Math.Acos(dot);
            if (theta <= 1e-4 || Math.Abs(Math.PI - theta) <= 1e-4)
                return false;

            double tanDist = radius / Math.Tan(theta * 0.5);
            if (tanDist >= pPrev.DistanceTo(pCorner) - 1e-5 || tanDist >= pNext.DistanceTo(pCorner) - 1e-5)
                return false;

            Point2D t1 = pCorner + u1 * tanDist;
            Point2D t2 = pCorner + u2 * tanDist;

            // Bulge işareti: t1 -> t2 dönüş yönüne göre tan((PI - theta)/4)
            double sweepRad = Math.PI - theta;
            double cross = (pCorner.X - pPrev.X) * (pNext.Y - pCorner.Y) - (pCorner.Y - pPrev.Y) * (pNext.X - pCorner.X);
            double bulge = Math.Tan(sweepRad * 0.25) * (cross >= 0.0 ? 1.0 : -1.0);

            var newVerts = new List<PolylineVertex>();
            for (int i = 0; i < vCount; i++)
            {
                if (i == sharedVertexIdx)
                {
                    newVerts.Add(new PolylineVertex(t1, bulge));
                    newVerts.Add(new PolylineVertex(t2, 0.0));
                }
                else
                {
                    newVerts.Add(poly.Vertices[i]);
                }
            }

            var newPoly = new CadPolyline(newVerts, poly.IsClosed)
            {
                Layer = poly.Layer,
                Color = poly.Color
            };

            toRemove.Add(poly);
            toAdd.Add(newPoly);
            return true;
        }

        private static int FindClosestPolylineSegment(CadPolyline poly, Point2D pt)
        {
            int best = -1;
            double minD = double.PositiveInfinity;
            int segs = poly.SegmentCount;
            for (int i = 0; i < segs; i++)
            {
                poly.GetSegment(i, out Point2D a, out Point2D b, out _);
                double d = GeometryMath.DistancePointToSegment(pt, a, b, out _);
                if (d < minD)
                {
                    minD = d;
                    best = i;
                }
            }
            return best;
        }

        private static Point2D ChooseKeptLineEndpoint(CadLine line, Point2D pick, Point2D trimPoint)
        {
            double tPick = IntersectionSolver.GetLineParameter(line, pick);
            double tTrim = IntersectionSolver.GetLineParameter(line, trimPoint);
            if (Math.Abs(tPick - tTrim) <= 1e-6)
            {
                return line.Start.DistanceTo(trimPoint) >= line.End.DistanceTo(trimPoint) ? line.Start : line.End;
            }
            return tPick < tTrim ? line.Start : line.End;
        }

        private static CadLine CreateTrimmedLinePreservingOrder(CadLine original, Point2D keptEndpoint, Point2D newEndpoint)
        {
            bool keptIsStart = keptEndpoint.DistanceTo(original.Start) <= 1e-6;
            var res = keptIsStart
                ? new CadLine(original.Start, newEndpoint)
                : new CadLine(newEndpoint, original.End);
            res.Layer = original.Layer;
            res.Color = original.Color;
            return res;
        }

        private static CadArc TrimArcToPoint(CadArc arc, Point2D pickOnKeptSide, Point2D newEndpointOnCircle)
        {
            double sDeg = GeometryMath.NormalizeAngleDegrees(arc.StartAngle);
            double eDeg = GeometryMath.NormalizeAngleDegrees(arc.EndAngle);
            double sweep = arc.SweepAngle;

            double pickDeg = arc.Center.AngleToDegrees(pickOnKeptSide);
            double cutDeg = arc.Center.AngleToDegrees(newEndpointOnCircle);

            double dPick = pickDeg - sDeg;
            if (dPick < 0) dPick += 360.0;
            double dCut = cutDeg - sDeg;
            if (dCut < 0) dCut += 360.0;

            CadArc res;
            if (dPick <= dCut)
                res = new CadArc(arc.Center, arc.Radius, sDeg, cutDeg);
            else
                res = new CadArc(arc.Center, arc.Radius, cutDeg, eDeg);

            if (res.ArcLength <= 1e-6 || res.SweepAngle > sweep + 45.0)
                return null;

            res.Layer = arc.Layer;
            res.Color = arc.Color;
            return res;
        }

        private static Point2D PickClosestPoint(List<Point2D> pts, Point2D target)
        {
            Point2D best = pts[0];
            double minD = best.DistanceSquaredTo(target);
            for (int i = 1; i < pts.Count; i++)
            {
                double d = pts[i].DistanceSquaredTo(target);
                if (d < minD)
                {
                    minD = d;
                    best = pts[i];
                }
            }
            return best;
        }

        private static Point2D Normalize(Point2D v)
        {
            double len = Math.Sqrt(v.X * v.X + v.Y * v.Y);
            return len > 1e-9 ? new Point2D(v.X / len, v.Y / len) : new Point2D(1.0, 0.0);
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.PickSecond && _previewEntities != null && _previewEntities.Count > 0)
            {
                if (_previewRemovedOriginals != null)
                {
                    foreach (var oldEnt in _previewRemovedOriginals)
                        SkiaCanvasRenderer.DrawSingleEntity(canvas, camera, oldEnt, DiscardedStubPaint);
                }
                ModifySelectionHelper.RenderGhostEntities(canvas, camera, _previewEntities);
                string badge = string.Format(CultureInfo.InvariantCulture, "Fillet R={0:F3}", _lastRadius);
                ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge);
            }
        }
    }
}
