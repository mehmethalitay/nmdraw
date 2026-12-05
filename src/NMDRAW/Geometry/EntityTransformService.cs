using System;
using System.Collections.Generic;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public static class EntityTransformService
    {
        public static CadEntity TranslateClone(CadEntity source, double dx, double dy)
        {
            var clone = source.Clone();
            TranslateInPlace(clone, dx, dy);
            return clone;
        }

        public static void TranslateInPlace(CadEntity entity, double dx, double dy)
        {
            Point2D delta = new Point2D(dx, dy);
            switch (entity)
            {
                case CadLine line:
                    line.Start += delta;
                    line.End += delta;
                    break;

                case CadPolyline poly:
                    for (int i = 0; i < poly.Vertices.Count; i++)
                    {
                        var v = poly.Vertices[i];
                        poly.Vertices[i] = new PolylineVertex(v.Position + delta, v.Bulge);
                    }
                    break;

                case CadCircle circle:
                    circle.Center += delta;
                    break;

                case CadArc arc:
                    arc.Center += delta;
                    break;

                case CadText text:
                    text.Position += delta;
                    break;

                case CadDimension dim:
                    dim.FirstPoint += delta;
                    dim.SecondPoint += delta;
                    dim.DimensionLinePoint += delta;
                    break;
            }
        }

        public static CadEntity RotateClone(CadEntity source, Point2D center, double angleDegreesCCW)
        {
            var clone = source.Clone();
            RotateInPlace(clone, center, angleDegreesCCW);
            return clone;
        }

        public static void RotateInPlace(CadEntity entity, Point2D center, double angleDegreesCCW)
        {
            double rad = angleDegreesCCW * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            Point2D Rot(Point2D p)
            {
                double rx = p.X - center.X;
                double ry = p.Y - center.Y;
                return new Point2D(
                    center.X + rx * cos - ry * sin,
                    center.Y + rx * sin + ry * cos);
            }

            switch (entity)
            {
                case CadLine line:
                    line.Start = Rot(line.Start);
                    line.End = Rot(line.End);
                    break;

                case CadPolyline poly:
                    for (int i = 0; i < poly.Vertices.Count; i++)
                    {
                        var v = poly.Vertices[i];
                        poly.Vertices[i] = new PolylineVertex(Rot(v.Position), v.Bulge);
                    }
                    break;

                case CadCircle circle:
                    circle.Center = Rot(circle.Center);
                    break;

                case CadArc arc:
                    arc.Center = Rot(arc.Center);
                    arc.StartAngle = GeometryMath.NormalizeAngleDegrees(arc.StartAngle + angleDegreesCCW);
                    arc.EndAngle = GeometryMath.NormalizeAngleDegrees(arc.EndAngle + angleDegreesCCW);
                    break;

                case CadText text:
                    text.Position = Rot(text.Position);
                    text.RotationDegrees = GeometryMath.NormalizeAngleDegrees(text.RotationDegrees + angleDegreesCCW);
                    break;

                case CadDimension dim:
                    dim.FirstPoint = Rot(dim.FirstPoint);
                    dim.SecondPoint = Rot(dim.SecondPoint);
                    dim.DimensionLinePoint = Rot(dim.DimensionLinePoint);
                    // 90 veya 270 derece civarı dönüşlerde yatay/dikey yönü değiştir
                    double normRot = GeometryMath.NormalizeAngleDegrees(angleDegreesCCW);
                    if ((normRot >= 45.0 && normRot < 135.0) || (normRot >= 225.0 && normRot < 315.0))
                        dim.IsVertical = !dim.IsVertical;
                    break;
            }
        }

        public static CadEntity MirrorClone(CadEntity source, Point2D axisP1, Point2D axisP2)
        {
            var clone = source.Clone();
            MirrorInPlace(clone, axisP1, axisP2);
            return clone;
        }

        public static void MirrorInPlace(CadEntity entity, Point2D axisP1, Point2D axisP2)
        {
            double dx = axisP2.X - axisP1.X;
            double dy = axisP2.Y - axisP1.Y;
            double lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-12) return;

            double axisAngleDeg = axisP1.AngleToDegrees(axisP2);

            Point2D Refl(Point2D p)
            {
                double t = ((p.X - axisP1.X) * dx + (p.Y - axisP1.Y) * dy) / lenSq;
                double projX = axisP1.X + t * dx;
                double projY = axisP1.Y + t * dy;
                return new Point2D(2.0 * projX - p.X, 2.0 * projY - p.Y);
            }

            switch (entity)
            {
                case CadLine line:
                    line.Start = Refl(line.Start);
                    line.End = Refl(line.End);
                    break;

                case CadPolyline poly:
                    for (int i = 0; i < poly.Vertices.Count; i++)
                    {
                        var v = poly.Vertices[i];
                        // Yansımada yay yönü (bulge işareti) tersine döner
                        poly.Vertices[i] = new PolylineVertex(Refl(v.Position), -v.Bulge);
                    }
                    break;

                case CadCircle circle:
                    circle.Center = Refl(circle.Center);
                    break;

                case CadArc arc:
                    arc.Center = Refl(arc.Center);
                    // Yansımada CCW yönünü korumak için başlangıç ve bitiş açıları yer değiştirir
                    double newStart = GeometryMath.NormalizeAngleDegrees(2.0 * axisAngleDeg - arc.EndAngle);
                    double newEnd = GeometryMath.NormalizeAngleDegrees(2.0 * axisAngleDeg - arc.StartAngle);
                    arc.StartAngle = newStart;
                    arc.EndAngle = newEnd;
                    break;

                case CadText text:
                    text.Position = Refl(text.Position);
                    text.RotationDegrees = GeometryMath.NormalizeAngleDegrees(2.0 * axisAngleDeg - text.RotationDegrees);
                    break;

                case CadDimension dim:
                    dim.FirstPoint = Refl(dim.FirstPoint);
                    dim.SecondPoint = Refl(dim.SecondPoint);
                    dim.DimensionLinePoint = Refl(dim.DimensionLinePoint);
                    break;
            }
        }

        public static CadEntity ScaleClone(CadEntity source, Point2D basePoint, double scaleFactor)
        {
            var clone = source.Clone();
            ScaleInPlace(clone, basePoint, scaleFactor);
            return clone;
        }

        public static void ScaleInPlace(CadEntity entity, Point2D basePoint, double scaleFactor)
        {
            if (scaleFactor <= 1e-6) return;

            Point2D Scl(Point2D p) => new Point2D(
                basePoint.X + (p.X - basePoint.X) * scaleFactor,
                basePoint.Y + (p.Y - basePoint.Y) * scaleFactor);

            switch (entity)
            {
                case CadLine line:
                    line.Start = Scl(line.Start);
                    line.End = Scl(line.End);
                    break;

                case CadPolyline poly:
                    for (int i = 0; i < poly.Vertices.Count; i++)
                    {
                        var v = poly.Vertices[i];
                        poly.Vertices[i] = new PolylineVertex(Scl(v.Position), v.Bulge);
                    }
                    break;

                case CadCircle circle:
                    circle.Center = Scl(circle.Center);
                    circle.Radius *= scaleFactor;
                    break;

                case CadArc arc:
                    arc.Center = Scl(arc.Center);
                    arc.Radius *= scaleFactor;
                    break;

                case CadText text:
                    text.Position = Scl(text.Position);
                    text.Height *= scaleFactor;
                    break;

                case CadDimension dim:
                    dim.FirstPoint = Scl(dim.FirstPoint);
                    dim.SecondPoint = Scl(dim.SecondPoint);
                    dim.DimensionLinePoint = Scl(dim.DimensionLinePoint);
                    break;
            }
        }

        public static List<CadEntity> ExplodeEntity(CadEntity entity)
        {
            var parts = new List<CadEntity>();
            switch (entity)
            {
                case CadPolyline poly:
                    int segs = poly.SegmentCount;
                    for (int s = 0; s < segs; s++)
                    {
                        poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                        if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                        {
                            parts.Add(new CadArc(c, r, sDeg, eDeg) { Layer = poly.Layer, Color = poly.Color });
                        }
                        else if (p1.DistanceTo(p2) > 1e-6)
                        {
                            parts.Add(new CadLine(p1, p2) { Layer = poly.Layer, Color = poly.Color });
                        }
                    }
                    break;

                case CadDimension dim:
                    dim.ComputeGeometry(out Point2D ext1Start, out Point2D ext1End, out Point2D ext2Start, out Point2D ext2End, out Point2D dimLineA, out Point2D dimLineB, out Point2D textPos);
                    if (ext1Start.DistanceTo(ext1End) > 1e-6)
                        parts.Add(new CadLine(ext1Start, ext1End) { Layer = dim.Layer, Color = dim.Color });
                    if (ext2Start.DistanceTo(ext2End) > 1e-6)
                        parts.Add(new CadLine(ext2Start, ext2End) { Layer = dim.Layer, Color = dim.Color });
                    if (dimLineA.DistanceTo(dimLineB) > 1e-6)
                    {
                        parts.Add(new CadLine(dimLineA, dimLineB) { Layer = dim.Layer, Color = dim.Color });
                        // Ok ucu çizgilerini de bileşen olarak ekle
                        double span = dimLineA.DistanceTo(dimLineB);
                        double arrowLen = Math.Max(0.5, dim.ArrowSize);
                        if (span > 1e-6)
                        {
                            Point2D u = (dimLineB - dimLineA) / span;
                            Point2D n = new Point2D(-u.Y, u.X);
                            double sign = span >= arrowLen * 2.4 ? 1.0 : -1.0;
                            double hw = arrowLen * 0.32;

                            Point2D bA = dimLineA + u * (sign * arrowLen);
                            parts.Add(new CadLine(dimLineA, bA + n * hw) { Layer = dim.Layer, Color = dim.Color });
                            parts.Add(new CadLine(dimLineA, bA - n * hw) { Layer = dim.Layer, Color = dim.Color });

                            Point2D bB = dimLineB - u * (sign * arrowLen);
                            parts.Add(new CadLine(dimLineB, bB + n * hw) { Layer = dim.Layer, Color = dim.Color });
                            parts.Add(new CadLine(dimLineB, bB - n * hw) { Layer = dim.Layer, Color = dim.Color });
                        }
                    }
                    parts.Add(new CadText(textPos, dim.MeasuredLength.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), dim.TextHeight, dim.IsVertical ? 90.0 : 0.0)
                    {
                        Layer = dim.Layer,
                        Color = dim.Color
                    });
                    break;
            }
            return parts;
        }
    }
}
