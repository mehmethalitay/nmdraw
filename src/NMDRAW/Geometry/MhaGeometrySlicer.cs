using System;
using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public enum MhaOrientation
    {
        Vertical,
        Horizontal
    }

    /// <summary>
    /// MHA Köprü / Kanal Kesici geometrik koridor tanımı.
    /// </summary>
    public readonly struct MhaChannel
    {
        public Point2D Center { get; }
        public double Length { get; }
        public double Gap { get; }
        public MhaOrientation Orientation { get; }

        public BoundingBox2D CorridorBox { get; }
        public Point2D FirstKnifeStart { get; }
        public Point2D FirstKnifeEnd { get; }
        public Point2D SecondKnifeStart { get; }
        public Point2D SecondKnifeEnd { get; }

        public MhaChannel(Point2D center, double length, double gap, MhaOrientation orientation)
        {
            Center = center;
            Length = Math.Max(0.01, length);
            Gap = Math.Max(0.0001, gap);
            Orientation = orientation;

            if (orientation == MhaOrientation.Vertical)
            {
                double xLeft = center.X - Gap * 0.5;
                double xRight = center.X + Gap * 0.5;
                double yBottom = center.Y - Length * 0.5;
                double yTop = center.Y + Length * 0.5;

                FirstKnifeStart = new Point2D(xLeft, yBottom);
                FirstKnifeEnd = new Point2D(xLeft, yTop);
                SecondKnifeStart = new Point2D(xRight, yBottom);
                SecondKnifeEnd = new Point2D(xRight, yTop);
                CorridorBox = new BoundingBox2D(new Point2D(xLeft, yBottom), new Point2D(xRight, yTop));
            }
            else
            {
                double xLeft = center.X - Length * 0.5;
                double xRight = center.X + Length * 0.5;
                double yBottom = center.Y - Gap * 0.5;
                double yTop = center.Y + Gap * 0.5;

                FirstKnifeStart = new Point2D(xLeft, yBottom);
                FirstKnifeEnd = new Point2D(xRight, yBottom);
                SecondKnifeStart = new Point2D(xLeft, yTop);
                SecondKnifeEnd = new Point2D(xRight, yTop);
                CorridorBox = new BoundingBox2D(new Point2D(xLeft, yBottom), new Point2D(xRight, yTop));
            }
        }

        /// <summary>
        /// Bir orta noktanın bıçaklar arasındaki kesim kanalının içinde kalıp kalmadığını 0.0001 mm altı hassasiyetle sınar.
        /// </summary>
        public bool ContainsInteriorPoint(Point2D pt)
        {
            double gapEps = Math.Min(1e-8, Gap * 0.01);
            const double lenEps = 1e-7;

            if (Orientation == MhaOrientation.Vertical)
            {
                return pt.X > CorridorBox.MinX + gapEps &&
                       pt.X < CorridorBox.MaxX - gapEps &&
                       pt.Y >= CorridorBox.MinY - lenEps &&
                       pt.Y <= CorridorBox.MaxY + lenEps;
            }

            return pt.Y > CorridorBox.MinY + gapEps &&
                   pt.Y < CorridorBox.MaxY - gapEps &&
                   pt.X >= CorridorBox.MinX - lenEps &&
                   pt.X <= CorridorBox.MaxX + lenEps;
        }
    }

    public class MhaSliceResult
    {
        public List<CadEntity> RemovedEntities { get; } = new List<CadEntity>();
        public List<CadEntity> ReplacementEntities { get; } = new List<CadEntity>();
        public List<CadEntity> RemovedChannelFragments { get; } = new List<CadEntity>();
        public List<Point2D> CutPoints { get; } = new List<Point2D>();
        public List<CadLine> TrimmedBridgeLines { get; } = new List<CadLine>();
        public int SlicedEntityCount => RemovedEntities.Count;
    }

    /// <summary>
    /// Evrensel MHA Köprü Kesici Geometri Motoru:
    /// CadLine, CadCircle, CadArc, CadPolyline (düz ve Bulge yaylı) ve CadText nesnelerini
    /// 0.001 mm hassasiyetli koridor boyunca analitik olarak keser.
    /// </summary>
    public static class MhaGeometrySlicer
    {
        public const string BridgeLayerName = "MHAY_KESIM";
        private const double ParamEps = 1e-10;
        private const double GeomEps = 1e-8;

        private struct DirectedPolySeg
        {
            public Point2D P1;
            public Point2D P2;
            public double Bulge;
            public bool IsInsideChannel;
        }

        public static List<CadLine> CreateBridgeKnifeLines(MhaChannel channel)
        {
            var line1 = new CadLine(channel.FirstKnifeStart, channel.FirstKnifeEnd)
            {
                Layer = BridgeLayerName,
                Color = CadColor.Red,
                LineType = "Continuous"
            };

            var line2 = new CadLine(channel.SecondKnifeStart, channel.SecondKnifeEnd)
            {
                Layer = BridgeLayerName,
                Color = CadColor.Red,
                LineType = "Continuous"
            };

            return new List<CadLine> { line1, line2 };
        }

        /// <summary>
        /// Belgedeki görünür ve kilitsiz tüm nesneleri MHA kanalına göre keser (önizleme veya gerçek kesim için).
        /// </summary>
        public static MhaSliceResult SliceDocumentEntities(CadDocument document, MhaChannel channel)
        {
            var result = new MhaSliceResult();
            if (document == null) return result;

            var textExploder = new TextExplodeService();
            var lockedOrHidden = new HashSet<string>(
                document.Layers.Where(l => !l.IsVisible || l.IsLocked).Select(l => l.Name),
                StringComparer.OrdinalIgnoreCase);

            BoundingBox2D expandedCorridor = new BoundingBox2D(
                new Point2D(channel.CorridorBox.MinX - 1e-4, channel.CorridorBox.MinY - 1e-4),
                new Point2D(channel.CorridorBox.MaxX + 1e-4, channel.CorridorBox.MaxY + 1e-4));

            foreach (var entity in document.Entities)
            {
                if (entity == null) continue;
                if (!string.IsNullOrEmpty(entity.Layer) && lockedOrHidden.Contains(entity.Layer))
                    continue;

                // CadText genişliği font gliflerine göre değişebileceği için biraz daha geniş ön eleme kutusu kullan
                if (entity is CadText cadText)
                {
                    var tb = cadText.GetBounds();
                    double pad = Math.Max(5.0, cadText.Height * 1.5);
                    var textCheckBox = new BoundingBox2D(
                        new Point2D(tb.MinX - pad, tb.MinY - pad),
                        new Point2D(tb.MaxX + pad, tb.MaxY + pad));
                    if (!textCheckBox.Intersects(expandedCorridor))
                        continue;

                    SliceTextEntity(cadText, channel, textExploder, result);
                    continue;
                }

                var bounds = entity.GetBounds();
                if (bounds.IsEmpty || !bounds.Intersects(expandedCorridor))
                    continue;

                switch (entity)
                {
                    case CadLine line:
                        SliceLineEntity(line, channel, result);
                        break;

                    case CadCircle circle:
                        SliceCircleEntity(circle, channel, result);
                        break;

                    case CadArc arc:
                        SliceArcEntity(arc, channel, result);
                        break;

                    case CadPolyline poly:
                        SlicePolylineEntity(poly, channel, result);
                        break;
                }
            }

            BuildAutoTrimmedBridgeLines(channel, result, textExploder);
            return result;
        }

        /// <summary>
        /// Kesici köprü çizgilerinin boşlukta kalan her iki ucunu temas noktalarından otomatik traşlar/kısaltır.
        /// Yalnızca gerçek kontur temas noktaları arasında kalan köprü parçaları üretilir; boşluğa taşan uç bırakılmaz.
        /// </summary>
        private static void BuildAutoTrimmedBridgeLines(
            MhaChannel channel,
            MhaSliceResult result,
            TextExplodeService textExploder)
        {
            result.TrimmedBridgeLines.Clear();
            if (result.RemovedEntities.Count == 0)
                return;

            var blade1 = new CadLine(channel.FirstKnifeStart, channel.FirstKnifeEnd);
            var blade2 = new CadLine(channel.SecondKnifeStart, channel.SecondKnifeEnd);

            var hits1 = new List<double>();
            var hits2 = new List<double>();

            bool isVert = channel.Orientation == MhaOrientation.Vertical;
            double fixedCoord1 = isVert ? channel.FirstKnifeStart.X : channel.FirstKnifeStart.Y;
            double fixedCoord2 = isVert ? channel.SecondKnifeStart.X : channel.SecondKnifeStart.Y;
            double minSpan = isVert ? channel.CorridorBox.MinY : channel.CorridorBox.MinX;
            double maxSpan = isVert ? channel.CorridorBox.MaxY : channel.CorridorBox.MaxX;

            void CollectBladeHitsForEntity(CadEntity ent)
            {
                var p1List = IntersectionSolver.FindEntityIntersections(blade1, ent, extendFirst: false, extendSecond: false, tolerance: 1e-6);
                foreach (var p in p1List)
                {
                    double s = isVert ? p.Y : p.X;
                    if (s >= minSpan - 1e-5 && s <= maxSpan + 1e-5)
                        hits1.Add(s);
                }

                var p2List = IntersectionSolver.FindEntityIntersections(blade2, ent, extendFirst: false, extendSecond: false, tolerance: 1e-6);
                foreach (var p in p2List)
                {
                    double s = isVert ? p.Y : p.X;
                    if (s >= minSpan - 1e-5 && s <= maxSpan + 1e-5)
                        hits2.Add(s);
                }
            }

            foreach (var removed in result.RemovedEntities)
            {
                if (removed is CadText txt)
                {
                    var exploded = textExploder.ExplodeText(txt);
                    if (exploded != null)
                    {
                        foreach (var lp in exploded)
                            CollectBladeHitsForEntity(lp);
                    }
                }
                else
                {
                    CollectBladeHitsForEntity(removed);
                }
            }

            // Kesim noktalarından da bıçak üzerindeki temasları doğrula
            foreach (var cp in result.CutPoints)
            {
                double ortho = isVert ? cp.X : cp.Y;
                double along = isVert ? cp.Y : cp.X;
                if (along < minSpan - 1e-5 || along > maxSpan + 1e-5)
                    continue;

                if (Math.Abs(ortho - fixedCoord1) <= 1e-5)
                    hits1.Add(along);
                if (Math.Abs(ortho - fixedCoord2) <= 1e-5)
                    hits2.Add(along);
            }

            hits1.Sort();
            hits2.Sort();
            var u1 = DeduplicateSorted(hits1, 1e-5);
            var u2 = DeduplicateSorted(hits2, 1e-5);

            // Köşe teğet geçişlerinde bir bıçak 2 temas yakalayıp 0.001 mm yandaki bıçak 1 temas yakaladıysa eşitle
            if (u1.Count >= 2 && u2.Count < 2)
                u2 = new List<double>(u1);
            else if (u2.Count >= 2 && u1.Count < 2)
                u1 = new List<double>(u2);

            AddShavedSegmentsForBlade(u1, fixedCoord1, isVert, result.TrimmedBridgeLines);
            AddShavedSegmentsForBlade(u2, fixedCoord2, isVert, result.TrimmedBridgeLines);
        }

        private static void AddShavedSegmentsForBlade(
            List<double> sortedContacts,
            double fixedOrthoCoord,
            bool isVert,
            List<CadLine> outLines)
        {
            if (sortedContacts == null || sortedContacts.Count < 2)
                return;

            for (int i = 0; i < sortedContacts.Count - 1; i++)
            {
                double sA = sortedContacts[i];
                double sB = sortedContacts[i + 1];
                if (sB - sA <= GeomEps)
                    continue;

                Point2D pA = isVert ? new Point2D(fixedOrthoCoord, sA) : new Point2D(sA, fixedOrthoCoord);
                Point2D pB = isVert ? new Point2D(fixedOrthoCoord, sB) : new Point2D(sB, fixedOrthoCoord);

                outLines.Add(new CadLine(pA, pB)
                {
                    Layer = BridgeLayerName,
                    Color = CadColor.Red,
                    LineType = "Continuous"
                });
            }
        }

        private static void CopyEntityStyle(CadEntity source, CadEntity target)
        {
            target.Layer = source.Layer;
            target.Color = source.Color;
            target.LineType = source.LineType;
        }

        #region 1. CadLine Kesimi

        private static void SliceLineEntity(CadLine line, MhaChannel channel, MhaSliceResult result)
        {
            var pieces = SplitLineAgainstChannel(line.Start, line.End, channel, result.CutPoints);
            bool anyRemoved = false;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].IsInsideChannel)
                {
                    anyRemoved = true;
                    break;
                }
            }

            if (!anyRemoved)
                return;

            result.RemovedEntities.Add(line);

            foreach (var piece in pieces)
            {
                if (piece.P1.DistanceTo(piece.P2) <= GeomEps)
                    continue;

                var segLine = new CadLine(piece.P1, piece.P2);
                CopyEntityStyle(line, segLine);

                if (piece.IsInsideChannel)
                    result.RemovedChannelFragments.Add(segLine);
                else
                    result.ReplacementEntities.Add(segLine);
            }
        }

        private static List<DirectedPolySeg> SplitLineAgainstChannel(
            Point2D a,
            Point2D b,
            MhaChannel channel,
            List<Point2D> cutPointsOut)
        {
            var list = new List<DirectedPolySeg>();
            double len = a.DistanceTo(b);
            if (len <= GeomEps)
                return list;

            var box = channel.CorridorBox;
            var segBounds = new BoundingBox2D(a, b);
            var checkBox = new BoundingBox2D(
                new Point2D(box.MinX - GeomEps, box.MinY - GeomEps),
                new Point2D(box.MaxX + GeomEps, box.MaxY + GeomEps));

            if (!segBounds.Intersects(checkBox))
            {
                list.Add(new DirectedPolySeg { P1 = a, P2 = b, Bulge = 0.0, IsInsideChannel = false });
                return list;
            }

            var tList = new List<double>(6) { 0.0, 1.0 };
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;

            // Sol ve Sağ dikey sınırlar: x = MinX, x = MaxX
            if (Math.Abs(dx) > 1e-12)
            {
                TryAddLineXHit(a, dx, dy, box.MinX, box.MinY, box.MaxY, tList);
                TryAddLineXHit(a, dx, dy, box.MaxX, box.MinY, box.MaxY, tList);
            }

            // Alt ve Üst yatay sınırlar: y = MinY, y = MaxY
            if (Math.Abs(dy) > 1e-12)
            {
                TryAddLineYHit(a, dx, dy, box.MinY, box.MinX, box.MaxX, tList);
                TryAddLineYHit(a, dx, dy, box.MaxY, box.MinX, box.MaxX, tList);
            }

            tList.Sort();
            var uniqueT = DeduplicateSorted(tList, ParamEps);

            for (int i = 0; i < uniqueT.Count - 1; i++)
            {
                double t0 = uniqueT[i];
                double t1 = uniqueT[i + 1];
                if (t1 - t0 <= ParamEps) continue;

                Point2D p1 = Lerp(a, b, t0);
                Point2D p2 = Lerp(a, b, t1);
                if (p1.DistanceTo(p2) <= 1e-9) continue;

                Point2D mid = Lerp(a, b, 0.5 * (t0 + t1));
                bool inside = channel.ContainsInteriorPoint(mid);

                if (inside && cutPointsOut != null)
                {
                    if (t0 > ParamEps) AddUniqueCutPoint(cutPointsOut, p1);
                    if (t1 < 1.0 - ParamEps) AddUniqueCutPoint(cutPointsOut, p2);
                }

                list.Add(new DirectedPolySeg
                {
                    P1 = p1,
                    P2 = p2,
                    Bulge = 0.0,
                    IsInsideChannel = inside
                });
            }

            return MergeConsecutiveSameStateLineSegs(list);
        }

        private static List<DirectedPolySeg> MergeConsecutiveSameStateLineSegs(List<DirectedPolySeg> raw)
        {
            if (raw.Count <= 1) return raw;
            var merged = new List<DirectedPolySeg>(raw.Count) { raw[0] };
            for (int i = 1; i < raw.Count; i++)
            {
                var prev = merged[merged.Count - 1];
                var curr = raw[i];
                if (prev.IsInsideChannel == curr.IsInsideChannel &&
                    Math.Abs(prev.Bulge) < 1e-9 &&
                    Math.Abs(curr.Bulge) < 1e-9 &&
                    prev.P2.DistanceTo(curr.P1) <= 1e-7)
                {
                    merged[merged.Count - 1] = new DirectedPolySeg
                    {
                        P1 = prev.P1,
                        P2 = curr.P2,
                        Bulge = 0.0,
                        IsInsideChannel = prev.IsInsideChannel
                    };
                }
                else
                {
                    merged.Add(curr);
                }
            }
            return merged;
        }

        private static void TryAddLineXHit(Point2D a, double dx, double dy, double xVal, double minY, double maxY, List<double> tList)
        {
            double t = (xVal - a.X) / dx;
            if (t >= -1e-9 && t <= 1.0 + 1e-9)
            {
                double y = a.Y + t * dy;
                if (y >= minY - 1e-7 && y <= maxY + 1e-7)
                    tList.Add(Clamp01(t));
            }
        }

        private static void TryAddLineYHit(Point2D a, double dx, double dy, double yVal, double minX, double maxX, List<double> tList)
        {
            double t = (yVal - a.Y) / dy;
            if (t >= -1e-9 && t <= 1.0 + 1e-9)
            {
                double x = a.X + t * dx;
                if (x >= minX - 1e-7 && x <= maxX + 1e-7)
                    tList.Add(Clamp01(t));
            }
        }

        #endregion

        #region 2. CadCircle ve CadArc Kesimi

        private struct AngularSpan
        {
            public double StartDeg;
            public double EndDeg;
            public bool IsInside;
        }

        private static void SliceCircleEntity(CadCircle circle, MhaChannel channel, MhaSliceResult result)
        {
            var hitPts = FindCircleCorridorIntersections(circle.Center, circle.Radius, channel.CorridorBox);

            if (hitPts.Count < 2)
            {
                // Tamamen kanal içinde kalan mikro daire kontrolü
                Point2D sample0 = Point2D.Polar(circle.Center, circle.Radius, 0.0);
                Point2D sample180 = Point2D.Polar(circle.Center, circle.Radius, 180.0);
                if (channel.ContainsInteriorPoint(sample0) && channel.ContainsInteriorPoint(sample180))
                {
                    result.RemovedEntities.Add(circle);
                    result.RemovedChannelFragments.Add(circle.Clone());
                }
                return;
            }

            var angles = hitPts
                .Select(p => GeometryMath.NormalizeAngleDegrees(circle.Center.AngleToDegrees(p)))
                .OrderBy(a => a)
                .ToList();

            angles = DeduplicateSortedCircularAngles(angles, 1e-7);
            if (angles.Count < 2)
                return;

            var spans = new List<AngularSpan>(angles.Count);
            bool anyInside = false;

            for (int i = 0; i < angles.Count; i++)
            {
                double a0 = angles[i];
                double a1 = (i + 1 < angles.Count) ? angles[i + 1] : (angles[0] + 360.0);
                if (a1 - a0 <= 1e-7) continue;

                double midDeg = a0 + 0.5 * (a1 - a0);
                Point2D midPt = Point2D.Polar(circle.Center, circle.Radius, midDeg);
                bool inside = channel.ContainsInteriorPoint(midPt);
                if (inside)
                {
                    anyInside = true;
                    AddUniqueCutPoint(result.CutPoints, Point2D.Polar(circle.Center, circle.Radius, a0));
                    AddUniqueCutPoint(result.CutPoints, Point2D.Polar(circle.Center, circle.Radius, a1));
                }

                spans.Add(new AngularSpan { StartDeg = a0, EndDeg = a1, IsInside = inside });
            }

            if (!anyInside || spans.Count == 0)
                return;

            // Ardışık aynı durumdaki (teğet geçiş vb.) yay aralıklarını birleştir
            var merged = new List<AngularSpan> { spans[0] };
            for (int i = 1; i < spans.Count; i++)
            {
                var prev = merged[merged.Count - 1];
                var curr = spans[i];
                if (prev.IsInside == curr.IsInside)
                {
                    merged[merged.Count - 1] = new AngularSpan
                    {
                        StartDeg = prev.StartDeg,
                        EndDeg = curr.EndDeg,
                        IsInside = prev.IsInside
                    };
                }
                else
                {
                    merged.Add(curr);
                }
            }

            // İlk ve son dış yay dairesel sınırda buluşuyorsa tek CadArc olarak birleştir!
            if (merged.Count >= 2 &&
                !merged[0].IsInside &&
                !merged[merged.Count - 1].IsInside)
            {
                var first = merged[0];
                var last = merged[merged.Count - 1];
                merged[0] = new AngularSpan
                {
                    StartDeg = last.StartDeg,
                    EndDeg = first.EndDeg + 360.0,
                    IsInside = false
                };
                merged.RemoveAt(merged.Count - 1);
            }

            result.RemovedEntities.Add(circle);

            foreach (var sp in merged)
            {
                double sweep = sp.EndDeg - sp.StartDeg;
                if (sweep <= 1e-7) continue;

                if (sweep >= 360.0 - 1e-6 && !sp.IsInside)
                {
                    var fullClone = (CadCircle)circle.Clone();
                    result.ReplacementEntities.Add(fullClone);
                    continue;
                }

                var subArc = new CadArc(
                    circle.Center,
                    circle.Radius,
                    GeometryMath.NormalizeAngleDegrees(sp.StartDeg),
                    GeometryMath.NormalizeAngleDegrees(sp.EndDeg));
                CopyEntityStyle(circle, subArc);

                if (sp.IsInside)
                    result.RemovedChannelFragments.Add(subArc);
                else if (subArc.ArcLength > GeomEps)
                    result.ReplacementEntities.Add(subArc);
            }
        }

        private static void SliceArcEntity(CadArc arc, MhaChannel channel, MhaSliceResult result)
        {
            double totalSweep = GeometryMath.GetSweepDegreesCCW(arc.StartAngle, arc.EndAngle);
            var hitPts = FindCircleCorridorIntersections(arc.Center, arc.Radius, channel.CorridorBox);

            var offsets = new List<double>(hitPts.Count + 2) { 0.0, totalSweep };
            foreach (var pt in hitPts)
            {
                double ang = GeometryMath.NormalizeAngleDegrees(arc.Center.AngleToDegrees(pt));
                double delta = ang - GeometryMath.NormalizeAngleDegrees(arc.StartAngle);
                if (delta < -1e-7) delta += 360.0;
                if (delta > 1e-7 && delta < totalSweep - 1e-7)
                    offsets.Add(delta);
            }

            offsets.Sort();
            offsets = DeduplicateSorted(offsets, 1e-7);

            var spans = new List<AngularSpan>(offsets.Count);
            bool anyInside = false;

            for (int i = 0; i < offsets.Count - 1; i++)
            {
                double d0 = offsets[i];
                double d1 = offsets[i + 1];
                if (d1 - d0 <= 1e-7) continue;

                double a0 = arc.StartAngle + d0;
                double a1 = arc.StartAngle + d1;
                Point2D midPt = Point2D.Polar(arc.Center, arc.Radius, 0.5 * (a0 + a1));
                bool inside = channel.ContainsInteriorPoint(midPt);
                if (inside)
                {
                    anyInside = true;
                    if (d0 > 1e-7) AddUniqueCutPoint(result.CutPoints, Point2D.Polar(arc.Center, arc.Radius, a0));
                    if (d1 < totalSweep - 1e-7) AddUniqueCutPoint(result.CutPoints, Point2D.Polar(arc.Center, arc.Radius, a1));
                }

                spans.Add(new AngularSpan { StartDeg = a0, EndDeg = a1, IsInside = inside });
            }

            if (!anyInside)
                return;

            var merged = new List<AngularSpan> { spans[0] };
            for (int i = 1; i < spans.Count; i++)
            {
                var prev = merged[merged.Count - 1];
                var curr = spans[i];
                if (prev.IsInside == curr.IsInside)
                {
                    merged[merged.Count - 1] = new AngularSpan
                    {
                        StartDeg = prev.StartDeg,
                        EndDeg = curr.EndDeg,
                        IsInside = prev.IsInside
                    };
                }
                else
                {
                    merged.Add(curr);
                }
            }

            result.RemovedEntities.Add(arc);

            foreach (var sp in merged)
            {
                if (sp.EndDeg - sp.StartDeg <= 1e-7) continue;

                var subArc = new CadArc(
                    arc.Center,
                    arc.Radius,
                    GeometryMath.NormalizeAngleDegrees(sp.StartDeg),
                    GeometryMath.NormalizeAngleDegrees(sp.EndDeg));
                CopyEntityStyle(arc, subArc);

                if (sp.IsInside)
                    result.RemovedChannelFragments.Add(subArc);
                else if (subArc.ArcLength > GeomEps)
                    result.ReplacementEntities.Add(subArc);
            }
        }

        private static List<Point2D> FindCircleCorridorIntersections(Point2D center, double r, BoundingBox2D box)
        {
            var pts = new List<Point2D>(8);
            if (r <= GeomEps) return pts;

            // x = box.MinX ve x = box.MaxX
            TryAddVerticalLineCircleHits(center, r, box.MinX, box.MinY, box.MaxY, pts);
            TryAddVerticalLineCircleHits(center, r, box.MaxX, box.MinY, box.MaxY, pts);

            // y = box.MinY ve y = box.MaxY
            TryAddHorizontalLineCircleHits(center, r, box.MinY, box.MinX, box.MaxX, pts);
            TryAddHorizontalLineCircleHits(center, r, box.MaxY, box.MinX, box.MaxX, pts);

            return pts;
        }

        private static void TryAddVerticalLineCircleHits(Point2D c, double r, double xVal, double minY, double maxY, List<Point2D> pts)
        {
            double dx = xVal - c.X;
            double rem = r * r - dx * dx;
            if (rem < -1e-9) return;

            double dy = Math.Sqrt(Math.Max(0.0, rem));
            double y1 = c.Y - dy;
            double y2 = c.Y + dy;

            if (y1 >= minY - 1e-7 && y1 <= maxY + 1e-7)
                pts.Add(new Point2D(xVal, y1));
            if (dy > 1e-9 && y2 >= minY - 1e-7 && y2 <= maxY + 1e-7)
                pts.Add(new Point2D(xVal, y2));
        }

        private static void TryAddHorizontalLineCircleHits(Point2D c, double r, double yVal, double minX, double maxX, List<Point2D> pts)
        {
            double dy = yVal - c.Y;
            double rem = r * r - dy * dy;
            if (rem < -1e-9) return;

            double dx = Math.Sqrt(Math.Max(0.0, rem));
            double x1 = c.X - dx;
            double x2 = c.X + dx;

            if (x1 >= minX - 1e-7 && x1 <= maxX + 1e-7)
                pts.Add(new Point2D(x1, yVal));
            if (dx > 1e-9 && x2 >= minX - 1e-7 && x2 <= maxX + 1e-7)
                pts.Add(new Point2D(x2, yVal));
        }

        #endregion

        #region 3. CadPolyline Kesimi (Düz ve Bulge Yay Segmentleri + Kapalı Kontur Kesintisiz Zincirleme)

        private static void SlicePolylineEntity(CadPolyline poly, MhaChannel channel, MhaSliceResult result)
        {
            var slicedPolys = SliceSinglePolylineInternal(poly, channel, result.RemovedChannelFragments, result.CutPoints, out bool wasSliced);
            if (!wasSliced)
                return;

            result.RemovedEntities.Add(poly);
            result.ReplacementEntities.AddRange(slicedPolys);
        }

        private static List<CadPolyline> SliceSinglePolylineInternal(
            CadPolyline poly,
            MhaChannel channel,
            List<CadEntity> removedFragmentsOut,
            List<Point2D> cutPointsOut,
            out bool wasSliced)
        {
            wasSliced = false;
            var keptPolylines = new List<CadPolyline>();
            int segCount = poly.SegmentCount;
            if (segCount == 0) return keptPolylines;

            var allPieces = new List<DirectedPolySeg>(segCount + 4);

            for (int s = 0; s < segCount; s++)
            {
                poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                if (p1.DistanceTo(p2) <= GeomEps)
                    continue;

                if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D center, out double radius, out double startDeg, out double endDeg))
                {
                    var arcPieces = SplitBulgeArcAgainstChannel(p1, p2, bulge, center, radius, startDeg, endDeg, channel, cutPointsOut);
                    allPieces.AddRange(arcPieces);
                }
                else
                {
                    var linePieces = SplitLineAgainstChannel(p1, p2, channel, cutPointsOut);
                    allPieces.AddRange(linePieces);
                }
            }

            for (int i = 0; i < allPieces.Count; i++)
            {
                if (allPieces[i].IsInsideChannel)
                {
                    wasSliced = true;
                    break;
                }
            }

            if (!wasSliced)
                return keptPolylines;

            // Kanal içinde kalan parçaları önizleme için kaydet, dışta kalanları ardışık zincirler halinde topla
            var outsideRuns = new List<List<DirectedPolySeg>>();
            List<DirectedPolySeg> currentRun = null;

            foreach (var piece in allPieces)
            {
                if (piece.IsInsideChannel)
                {
                    currentRun = null;
                    if (removedFragmentsOut != null && piece.P1.DistanceTo(piece.P2) > 1e-9)
                    {
                        var frag = new CadPolyline(new[]
                        {
                            new PolylineVertex(piece.P1, piece.Bulge),
                            new PolylineVertex(piece.P2, 0.0)
                        }, isClosed: false);
                        CopyEntityStyle(poly, frag);
                        removedFragmentsOut.Add(frag);
                    }
                }
                else
                {
                    if (currentRun == null || currentRun[currentRun.Count - 1].P2.DistanceTo(piece.P1) > 1e-5)
                    {
                        currentRun = new List<DirectedPolySeg>();
                        outsideRuns.Add(currentRun);
                    }
                    currentRun.Add(piece);
                }
            }

            // Kapalı bir poligon tek kenarından kesildiyse son zincirin ucu ilk zincirin başına kavuşur:
            // SheetCAM'in tek seferde kesintisiz dönebilmesi için iki ucu birleştirerek tek açık kontur üret!
            if (poly.IsClosed && outsideRuns.Count >= 2)
            {
                var firstRun = outsideRuns[0];
                var lastRun = outsideRuns[outsideRuns.Count - 1];
                Point2D lastEnd = lastRun[lastRun.Count - 1].P2;
                Point2D firstStart = firstRun[0].P1;

                if (lastEnd.DistanceTo(firstStart) <= 1e-5)
                {
                    var combined = new List<DirectedPolySeg>(lastRun.Count + firstRun.Count);
                    combined.AddRange(lastRun);
                    combined.AddRange(firstRun);
                    outsideRuns[0] = combined;
                    outsideRuns.RemoveAt(outsideRuns.Count - 1);
                }
            }

            foreach (var run in outsideRuns)
            {
                if (run.Count == 0) continue;

                var verts = new List<PolylineVertex>(run.Count + 1);
                for (int i = 0; i < run.Count; i++)
                    verts.Add(new PolylineVertex(run[i].P1, run[i].Bulge));
                verts.Add(new PolylineVertex(run[run.Count - 1].P2, 0.0));

                var outPoly = new CadPolyline(verts, isClosed: false);
                CopyEntityStyle(poly, outPoly);
                if (outPoly.TotalLength > GeomEps)
                    keptPolylines.Add(outPoly);
            }

            return keptPolylines;
        }

        private static List<DirectedPolySeg> SplitBulgeArcAgainstChannel(
            Point2D p1,
            Point2D p2,
            double bulge,
            Point2D center,
            double radius,
            double ccwStartDeg,
            double ccwEndDeg,
            MhaChannel channel,
            List<Point2D> cutPointsOut)
        {
            var list = new List<DirectedPolySeg>();
            var arcBounds = GeometryMath.GetArcBoundingBox(center, radius, ccwStartDeg, ccwEndDeg);
            var box = channel.CorridorBox;
            var checkBox = new BoundingBox2D(
                new Point2D(box.MinX - GeomEps, box.MinY - GeomEps),
                new Point2D(box.MaxX + GeomEps, box.MaxY + GeomEps));

            if (!arcBounds.Intersects(checkBox))
            {
                list.Add(new DirectedPolySeg { P1 = p1, P2 = p2, Bulge = bulge, IsInsideChannel = false });
                return list;
            }

            bool isCCW = bulge > 0.0;
            double totalSweepDeg = GeometryMath.GetSweepDegreesCCW(ccwStartDeg, ccwEndDeg);
            double directedOriginDeg = isCCW ? ccwStartDeg : ccwEndDeg;
            double dirSign = isCCW ? 1.0 : -1.0;

            var hitPts = FindCircleCorridorIntersections(center, radius, box);
            var travelOffsets = new List<double>(hitPts.Count + 2) { 0.0, totalSweepDeg };

            foreach (var hp in hitPts)
            {
                double ang = GeometryMath.NormalizeAngleDegrees(center.AngleToDegrees(hp));
                double ccwDelta = ang - GeometryMath.NormalizeAngleDegrees(ccwStartDeg);
                if (ccwDelta < -1e-7) ccwDelta += 360.0;

                if (ccwDelta > 1e-7 && ccwDelta < totalSweepDeg - 1e-7)
                {
                    double travel = isCCW ? ccwDelta : (totalSweepDeg - ccwDelta);
                    travelOffsets.Add(travel);
                }
            }

            travelOffsets.Sort();
            travelOffsets = DeduplicateSorted(travelOffsets, 1e-7);

            for (int i = 0; i < travelOffsets.Count - 1; i++)
            {
                double u0 = travelOffsets[i];
                double u1 = travelOffsets[i + 1];
                double subSweepDeg = u1 - u0;
                if (subSweepDeg <= 1e-7) continue;

                Point2D q1 = (i == 0)
                    ? p1
                    : Point2D.Polar(center, radius, directedOriginDeg + dirSign * u0);
                Point2D q2 = (i + 1 == travelOffsets.Count - 1)
                    ? p2
                    : Point2D.Polar(center, radius, directedOriginDeg + dirSign * u1);

                Point2D midPt = Point2D.Polar(center, radius, directedOriginDeg + dirSign * (0.5 * (u0 + u1)));
                bool inside = channel.ContainsInteriorPoint(midPt);

                if (inside && cutPointsOut != null)
                {
                    if (u0 > 1e-7) AddUniqueCutPoint(cutPointsOut, q1);
                    if (u1 < totalSweepDeg - 1e-7) AddUniqueCutPoint(cutPointsOut, q2);
                }

                double subSweepRad = subSweepDeg * Math.PI / 180.0;
                double subBulge = dirSign * Math.Tan(subSweepRad * 0.25);

                list.Add(new DirectedPolySeg
                {
                    P1 = q1,
                    P2 = q2,
                    Bulge = subBulge,
                    IsInsideChannel = inside
                });
            }

            // Teğet geçiş nedeniyle ardışık aynı durumdaki alt yaylar oluştuysa birleştir
            if (list.Count <= 1) return list;
            var merged = new List<DirectedPolySeg>(list.Count) { list[0] };
            for (int i = 1; i < list.Count; i++)
            {
                var prev = merged[merged.Count - 1];
                var curr = list[i];
                if (prev.IsInsideChannel == curr.IsInsideChannel)
                {
                    double sw1 = 4.0 * Math.Atan(Math.Abs(prev.Bulge));
                    double sw2 = 4.0 * Math.Atan(Math.Abs(curr.Bulge));
                    double mergedBulge = dirSign * Math.Tan((sw1 + sw2) * 0.25);
                    merged[merged.Count - 1] = new DirectedPolySeg
                    {
                        P1 = prev.P1,
                        P2 = curr.P2,
                        Bulge = mergedBulge,
                        IsInsideChannel = prev.IsInsideChannel
                    };
                }
                else
                {
                    merged.Add(curr);
                }
            }

            return merged;
        }

        #endregion

        #region 4. CadText Otomatik Vektör Patlatma + Kesim

        private static void SliceTextEntity(
            CadText text,
            MhaChannel channel,
            TextExplodeService exploder,
            MhaSliceResult result)
        {
            var explodedContours = exploder.ExplodeText(text);
            if (explodedContours == null || explodedContours.Count == 0)
                return;

            foreach (var c in explodedContours)
                CopyEntityStyle(text, c);

            bool anyContourSliced = false;
            var finalTextEntities = new List<CadEntity>();
            var pendingFragments = new List<CadEntity>();
            var pendingCutPts = new List<Point2D>();

            foreach (var letterPoly in explodedContours)
            {
                var pieces = SliceSinglePolylineInternal(letterPoly, channel, pendingFragments, pendingCutPts, out bool polyWasSliced);
                if (polyWasSliced)
                {
                    anyContourSliced = true;
                    finalTextEntities.AddRange(pieces);
                }
                else
                {
                    finalTextEntities.Add(letterPoly);
                }
            }

            if (!anyContourSliced)
                return;

            result.RemovedEntities.Add(text);
            result.ReplacementEntities.AddRange(finalTextEntities);
            result.RemovedChannelFragments.AddRange(pendingFragments);
            foreach (var cp in pendingCutPts)
                AddUniqueCutPoint(result.CutPoints, cp);
        }

        #endregion

        #region Yardımcı Matematik Fonksiyonları

        private static Point2D Lerp(Point2D a, Point2D b, double t)
        {
            return new Point2D(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }

        private static double Clamp01(double t)
        {
            if (t < 0.0) return 0.0;
            if (t > 1.0) return 1.0;
            return t;
        }

        private static List<double> DeduplicateSorted(List<double> sorted, double eps)
        {
            var res = new List<double>(sorted.Count);
            foreach (double v in sorted)
            {
                if (res.Count == 0 || Math.Abs(v - res[res.Count - 1]) > eps)
                    res.Add(v);
            }
            return res;
        }

        private static List<double> DeduplicateSortedCircularAngles(List<double> sortedDeg, double epsDeg)
        {
            var res = DeduplicateSorted(sortedDeg, epsDeg);
            if (res.Count >= 2 && (360.0 - res[res.Count - 1] + res[0]) <= epsDeg)
                res.RemoveAt(res.Count - 1);
            return res;
        }

        private static void AddUniqueCutPoint(List<Point2D> list, Point2D pt)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].DistanceTo(pt) <= 1e-5)
                    return;
            }
            list.Add(pt);
        }

        #endregion
    }
}
