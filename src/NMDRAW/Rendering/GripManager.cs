using System;
using System.Collections.Generic;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using SkiaSharp;

namespace NMDRAW.Rendering
{
    public enum GripKind
    {
        LineStart,
        LineMid,
        LineEnd,
        PolyVertex,
        PolySegmentMid,
        PolyArcApex,
        CircleCenter,
        CircleQuadrant,
        ArcCenter,
        ArcStart,
        ArcMid,
        ArcEnd,
        TextPosition,
        DimFirst,
        DimSecond,
        DimLine,
        ImageCenter,
        ImageCornerResize
    }

    public struct GripHandle
    {
        public CadEntity Entity;
        public GripKind Kind;
        public int Index; // Polyline köşe/segment veya Çember çeyrek indeksi
        public Point2D WorldPosition;

        public bool IsSameGrip(GripHandle? other)
        {
            if (!other.HasValue) return false;
            var o = other.Value;
            return ReferenceEquals(Entity, o.Entity) && Kind == o.Kind && Index == o.Index;
        }
    }

    public static class GripManager
    {
        public const float GripSizePixels = 7.0f;
        public const float HoverHitRadiusPixels = 8.5f;
        public const int MaxSelectedEntitiesForGrips = 250;
        public const int MaxTotalGripHandles = 3000;

        public static List<GripHandle> CollectGrips(IReadOnlyCollection<CadEntity> selectedEntities)
        {
            var grips = new List<GripHandle>();
            if (selectedEntities == null || selectedEntities.Count == 0 || selectedEntities.Count > MaxSelectedEntitiesForGrips)
                return grips;

            foreach (var entity in selectedEntities)
            {
                if (entity == null || !entity.IsSelected) continue;
                if (grips.Count >= MaxTotalGripHandles)
                {
                    grips.Clear();
                    return grips;
                }

                switch (entity)
                {
                    case CadLine line:
                        grips.Add(new GripHandle { Entity = line, Kind = GripKind.LineStart, WorldPosition = line.Start });
                        grips.Add(new GripHandle { Entity = line, Kind = GripKind.LineMid, WorldPosition = line.Midpoint });
                        grips.Add(new GripHandle { Entity = line, Kind = GripKind.LineEnd, WorldPosition = line.End });
                        break;

                    case CadPolyline poly:
                        for (int i = 0; i < poly.Vertices.Count; i++)
                        {
                            grips.Add(new GripHandle
                            {
                                Entity = poly,
                                Kind = GripKind.PolyVertex,
                                Index = i,
                                WorldPosition = poly.Vertices[i].Position
                            });
                        }

                        int segs = poly.SegmentCount;
                        for (int s = 0; s < segs; s++)
                        {
                            poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                            Point2D segMid;
                            if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                            {
                                double sw = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                                segMid = Point2D.Polar(c, r, sDeg + sw * 0.5);
                            }
                            else
                            {
                                segMid = Point2D.Midpoint(p1, p2);
                            }

                            grips.Add(new GripHandle
                            {
                                Entity = poly,
                                Kind = GripKind.PolySegmentMid,
                                Index = s,
                                WorldPosition = segMid
                            });
                        }
                        break;

                    case CadCircle circle:
                        grips.Add(new GripHandle { Entity = circle, Kind = GripKind.CircleCenter, WorldPosition = circle.Center });
                        grips.Add(new GripHandle { Entity = circle, Kind = GripKind.CircleQuadrant, Index = 0, WorldPosition = new Point2D(circle.Center.X + circle.Radius, circle.Center.Y) });
                        grips.Add(new GripHandle { Entity = circle, Kind = GripKind.CircleQuadrant, Index = 1, WorldPosition = new Point2D(circle.Center.X, circle.Center.Y + circle.Radius) });
                        grips.Add(new GripHandle { Entity = circle, Kind = GripKind.CircleQuadrant, Index = 2, WorldPosition = new Point2D(circle.Center.X - circle.Radius, circle.Center.Y) });
                        grips.Add(new GripHandle { Entity = circle, Kind = GripKind.CircleQuadrant, Index = 3, WorldPosition = new Point2D(circle.Center.X, circle.Center.Y - circle.Radius) });
                        break;

                    case CadArc arc:
                        grips.Add(new GripHandle { Entity = arc, Kind = GripKind.ArcStart, WorldPosition = arc.StartPoint });
                        grips.Add(new GripHandle { Entity = arc, Kind = GripKind.ArcMid, WorldPosition = arc.MidPoint });
                        grips.Add(new GripHandle { Entity = arc, Kind = GripKind.ArcEnd, WorldPosition = arc.EndPoint });
                        grips.Add(new GripHandle { Entity = arc, Kind = GripKind.ArcCenter, WorldPosition = arc.Center });
                        break;

                    case CadText text:
                        grips.Add(new GripHandle { Entity = text, Kind = GripKind.TextPosition, WorldPosition = text.Position });
                        break;

                    case CadDimension dim:
                        grips.Add(new GripHandle { Entity = dim, Kind = GripKind.DimFirst, WorldPosition = dim.FirstPoint });
                        grips.Add(new GripHandle { Entity = dim, Kind = GripKind.DimSecond, WorldPosition = dim.SecondPoint });
                        grips.Add(new GripHandle { Entity = dim, Kind = GripKind.DimLine, WorldPosition = dim.DimensionLinePoint });
                        break;

                    case CadRasterImage img:
                        img.GetWorldCorners(out Point2D bl, out Point2D br, out Point2D tr, out Point2D tl);
                        grips.Add(new GripHandle { Entity = img, Kind = GripKind.ImageCenter, WorldPosition = img.Center });
                        grips.Add(new GripHandle { Entity = img, Kind = GripKind.ImageCornerResize, Index = 0, WorldPosition = bl });
                        grips.Add(new GripHandle { Entity = img, Kind = GripKind.ImageCornerResize, Index = 1, WorldPosition = br });
                        grips.Add(new GripHandle { Entity = img, Kind = GripKind.ImageCornerResize, Index = 2, WorldPosition = tr });
                        grips.Add(new GripHandle { Entity = img, Kind = GripKind.ImageCornerResize, Index = 3, WorldPosition = tl });
                        break;
                }
            }

            return grips;
        }

        public static GripHandle? HitTestGrip(IEnumerable<GripHandle> grips, ViewportCamera camera, SKPoint cursorScreen)
        {
            if (grips == null || camera == null) return null;

            GripHandle? best = null;
            double bestDistSq = HoverHitRadiusPixels * HoverHitRadiusPixels;

            foreach (var g in grips)
            {
                camera.WorldToScreenDouble(g.WorldPosition.X, g.WorldPosition.Y, out double sx, out double sy);
                double dx = sx - cursorScreen.X;
                double dy = sy - cursorScreen.Y;
                double dSq = dx * dx + dy * dy;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    best = g;
                }
            }

            return best;
        }

        /// <summary>
        /// Tutamaç yeni hedef noktaya çekildiğinde (Stretch / Move) oluşacak güncellenmiş klon nesneyi üretir.
        /// </summary>
        public static CadEntity CreateStretchedClone(GripHandle grip, Point2D newWorldPos)
        {
            if (grip.Entity == null) return null;

            CadEntity clone = grip.Entity.Clone();
            clone.IsSelected = true;

            Point2D delta = newWorldPos - grip.WorldPosition;

            switch (grip.Kind)
            {
                case GripKind.LineStart:
                    if (clone is CadLine ls && newWorldPos.DistanceTo(ls.End) > 1e-6)
                        ls.Start = newWorldPos;
                    break;

                case GripKind.LineEnd:
                    if (clone is CadLine le && newWorldPos.DistanceTo(le.Start) > 1e-6)
                        le.End = newWorldPos;
                    break;

                case GripKind.LineMid:
                case GripKind.CircleCenter:
                case GripKind.ArcCenter:
                case GripKind.TextPosition:
                case GripKind.ImageCenter:
                    EntityTransformService.TranslateInPlace(clone, delta.X, delta.Y);
                    break;

                case GripKind.PolyVertex:
                    if (clone is CadPolyline pv && grip.Index >= 0 && grip.Index < pv.Vertices.Count)
                    {
                        var oldV = pv.Vertices[grip.Index];
                        pv.Vertices[grip.Index] = new PolylineVertex(newWorldPos, oldV.Bulge);
                    }
                    break;

                case GripKind.PolySegmentMid:
                    if (clone is CadPolyline ps && pvValidSegment(ps, grip.Index))
                    {
                        int i1 = grip.Index;
                        int i2 = (grip.Index + 1) % ps.Vertices.Count;
                        var v1 = ps.Vertices[i1];
                        var v2 = ps.Vertices[i2];
                        if (Math.Abs(v1.Bulge) > 1e-5)
                        {
                            // Yaylı segmentin tepe tutamacı: yeni noktadan geçen yay bulge değerini hesapla
                            double newBulge = ComputeBulgeThroughPoint(v1.Position, v2.Position, newWorldPos);
                            ps.Vertices[i1] = new PolylineVertex(v1.Position, newBulge);
                        }
                        else
                        {
                            ps.Vertices[i1] = new PolylineVertex(v1.Position + delta, v1.Bulge);
                            if (i2 != i1)
                                ps.Vertices[i2] = new PolylineVertex(v2.Position + delta, v2.Bulge);
                        }
                    }
                    break;

                case GripKind.PolyArcApex:
                    if (clone is CadPolyline pa && pvValidSegment(pa, grip.Index))
                    {
                        int i1 = grip.Index;
                        int i2 = (grip.Index + 1) % pa.Vertices.Count;
                        double bulge = ComputeBulgeThroughPoint(pa.Vertices[i1].Position, pa.Vertices[i2].Position, newWorldPos);
                        pa.Vertices[i1] = new PolylineVertex(pa.Vertices[i1].Position, bulge);
                    }
                    break;

                case GripKind.CircleQuadrant:
                    if (clone is CadCircle cq)
                    {
                        double newR = cq.Center.DistanceTo(newWorldPos);
                        if (newR > 1e-6)
                            cq.Radius = newR;
                    }
                    break;

                case GripKind.ArcStart:
                    if (clone is CadArc aStart && grip.Entity is CadArc origA1)
                    {
                        if (GeometryMath.TryArcFrom3Points(newWorldPos, origA1.MidPoint, origA1.EndPoint, out Point2D c, out double r, out double sDeg, out double eDeg))
                        {
                            aStart.Center = c;
                            aStart.Radius = r;
                            aStart.StartAngle = sDeg;
                            aStart.EndAngle = eDeg;
                        }
                        else if (aStart.Center.DistanceTo(newWorldPos) > 1e-6)
                        {
                            aStart.StartAngle = aStart.Center.AngleToDegrees(newWorldPos);
                        }
                    }
                    break;

                case GripKind.ArcMid:
                    if (clone is CadArc aMid && grip.Entity is CadArc origA2)
                    {
                        if (GeometryMath.TryArcFrom3Points(origA2.StartPoint, newWorldPos, origA2.EndPoint, out Point2D c, out double r, out double sDeg, out double eDeg))
                        {
                            aMid.Center = c;
                            aMid.Radius = r;
                            aMid.StartAngle = sDeg;
                            aMid.EndAngle = eDeg;
                        }
                    }
                    break;

                case GripKind.ArcEnd:
                    if (clone is CadArc aEnd && grip.Entity is CadArc origA3)
                    {
                        if (GeometryMath.TryArcFrom3Points(origA3.StartPoint, origA3.MidPoint, newWorldPos, out Point2D c, out double r, out double sDeg, out double eDeg))
                        {
                            aEnd.Center = c;
                            aEnd.Radius = r;
                            aEnd.StartAngle = sDeg;
                            aEnd.EndAngle = eDeg;
                        }
                        else if (aEnd.Center.DistanceTo(newWorldPos) > 1e-6)
                        {
                            aEnd.EndAngle = aEnd.Center.AngleToDegrees(newWorldPos);
                        }
                    }
                    break;

                case GripKind.DimFirst:
                    if (clone is CadDimension df) df.FirstPoint = newWorldPos;
                    break;

                case GripKind.DimSecond:
                    if (clone is CadDimension ds) ds.SecondPoint = newWorldPos;
                    break;

                case GripKind.DimLine:
                    if (clone is CadDimension dl) dl.DimensionLinePoint = newWorldPos;
                    break;

                case GripKind.ImageCornerResize:
                    if (clone is CadRasterImage imgClone && grip.Entity is CadRasterImage origImg)
                    {
                        origImg.GetWorldCorners(out Point2D bl, out Point2D br, out Point2D tr, out Point2D tl);
                        Point2D anchor = grip.Index == 0 ? tr
                            : grip.Index == 1 ? tl
                            : grip.Index == 2 ? bl
                            : br;
                        double oldDiag = Math.Max(1e-6, anchor.DistanceTo(grip.WorldPosition));
                        double newDiag = Math.Max(0.2, anchor.DistanceTo(newWorldPos));
                        double factor = newDiag / oldDiag;
                        EntityTransformService.ScaleInPlace(imgClone, anchor, factor);
                    }
                    break;
            }

            clone.InvalidateCache();
            return clone;
        }

        private static bool pvValidSegment(CadPolyline poly, int segIndex)
        {
            return segIndex >= 0 && segIndex < poly.SegmentCount;
        }

        public static double ComputeBulgeThroughPoint(Point2D p1, Point2D p2, Point2D apexPt)
        {
            if (!GeometryMath.TryArcFrom3Points(p1, apexPt, p2, out Point2D center, out _, out double sDeg, out double eDeg))
                return 0.0;

            double sweepRad = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg) * Math.PI / 180.0;
            double a1 = center.AngleToDegrees(p1);
            // Yay p1 -> apex -> p2 yönünde CCW ise pozitif, CW ise negatif bulge
            bool isCcwFromP1 = Math.Abs(GeometryMath.NormalizeAngleDegrees(a1 - sDeg)) < 1e-2;
            return (isCcwFromP1 ? 1.0 : -1.0) * Math.Tan(sweepRad * 0.25);
        }

        public static CadPolyline InsertVertexClone(CadPolyline poly, GripHandle grip, out int insertedIndex)
        {
            insertedIndex = 0;
            var clone = (CadPolyline)poly.Clone();
            clone.IsSelected = true;

            if (grip.Kind == GripKind.PolySegmentMid)
            {
                int insertAt = grip.Index + 1;
                var prev = clone.Vertices[grip.Index];
                clone.Vertices[grip.Index] = new PolylineVertex(prev.Position, 0.0);
                if (insertAt >= clone.Vertices.Count)
                {
                    clone.Vertices.Add(new PolylineVertex(grip.WorldPosition, 0.0));
                    insertedIndex = clone.Vertices.Count - 1;
                }
                else
                {
                    clone.Vertices.Insert(insertAt, new PolylineVertex(grip.WorldPosition, 0.0));
                    insertedIndex = insertAt;
                }
            }
            else
            {
                int vIdx = Math.Max(0, Math.Min(clone.Vertices.Count - 1, grip.Index));
                int nextIdx = (vIdx + 1) % clone.Vertices.Count;
                Point2D mid = clone.Vertices.Count > 1
                    ? Point2D.Midpoint(clone.Vertices[vIdx].Position, clone.Vertices[nextIdx].Position)
                    : clone.Vertices[vIdx].Position + new Point2D(10.0, 0.0);

                if (vIdx + 1 >= clone.Vertices.Count)
                {
                    clone.Vertices.Add(new PolylineVertex(mid, 0.0));
                    insertedIndex = clone.Vertices.Count - 1;
                }
                else
                {
                    clone.Vertices.Insert(vIdx + 1, new PolylineVertex(mid, 0.0));
                    insertedIndex = vIdx + 1;
                }
            }
            clone.InvalidateCache();
            return clone;
        }

        public static CadPolyline RemoveVertexClone(CadPolyline poly, int vertexIndex)
        {
            int minVerts = poly.IsClosed ? 3 : 2;
            if (poly.Vertices.Count <= minVerts) return null;
            if (vertexIndex < 0 || vertexIndex >= poly.Vertices.Count) return null;

            var clone = (CadPolyline)poly.Clone();
            clone.IsSelected = true;
            clone.Vertices.RemoveAt(vertexIndex);
            clone.InvalidateCache();
            return clone;
        }
    }
}
