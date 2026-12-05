using System;
using NMDRAW.Geometry;

namespace NMDRAW.Core.Entities
{
    public class CadDimension : CadEntity
    {
        public Point2D FirstPoint { get; set; }
        public Point2D SecondPoint { get; set; }
        public Point2D DimensionLinePoint { get; set; }
        public bool IsVertical { get; set; }
        public double TextHeight { get; set; } = 6.0;
        public double ArrowSize { get; set; } = 3.5;
        public int Precision { get; set; } = 2;
        public double LinearScale { get; set; } = 1.0;
        public string Suffix { get; set; } = string.Empty;
        public string TextOverride { get; set; } = string.Empty;

        public override string EntityTypeName => "DIMENSION";

        public double MeasuredLength => IsVertical
            ? Math.Abs(SecondPoint.Y - FirstPoint.Y)
            : Math.Abs(SecondPoint.X - FirstPoint.X);

        public string FormatDisplayText()
        {
            if (!string.IsNullOrWhiteSpace(TextOverride))
                return TextOverride.Trim();

            double scale = LinearScale > 1e-6 ? LinearScale : 1.0;
            double scaledVal = MeasuredLength * scale;
            int prec = Math.Max(0, Math.Min(4, Precision));
            string fmt = "F" + prec.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string numStr = scaledVal.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);
            return string.IsNullOrEmpty(Suffix) ? numStr : (numStr + Suffix);
        }

        public CadDimension() { }

        public CadDimension(Point2D firstPoint, Point2D secondPoint, Point2D dimLinePoint, bool isVertical)
        {
            FirstPoint = firstPoint;
            SecondPoint = secondPoint;
            DimensionLinePoint = dimLinePoint;
            IsVertical = isVertical;
        }

        public static bool DetermineIsVertical(Point2D p1, Point2D p2, Point2D cursor)
        {
            double dx = Math.Abs(p2.X - p1.X);
            double dy = Math.Abs(p2.Y - p1.Y);

            if (dx <= 1e-6 && dy > 1e-6) return true;
            if (dy <= 1e-6 && dx > 1e-6) return false;

            double minX = Math.Min(p1.X, p2.X);
            double maxX = Math.Max(p1.X, p2.X);
            double minY = Math.Min(p1.Y, p2.Y);
            double maxY = Math.Max(p1.Y, p2.Y);

            double outX = 0.0;
            if (cursor.X < minX) outX = minX - cursor.X;
            else if (cursor.X > maxX) outX = cursor.X - maxX;

            double outY = 0.0;
            if (cursor.Y < minY) outY = minY - cursor.Y;
            else if (cursor.Y > maxY) outY = cursor.Y - maxY;

            if (outX > 0.0 || outY > 0.0)
                return outX > outY;

            Point2D mid = Point2D.Midpoint(p1, p2);
            double relX = Math.Abs(cursor.X - mid.X) / Math.Max(dx, 1.0);
            double relY = Math.Abs(cursor.Y - mid.Y) / Math.Max(dy, 1.0);
            return relX > relY;
        }

        public void ComputeGeometry(
            out Point2D ext1Start,
            out Point2D ext1End,
            out Point2D ext2Start,
            out Point2D ext2End,
            out Point2D dimLineA,
            out Point2D dimLineB,
            out Point2D textCenter)
        {
            double gap = Math.Max(0.4, ArrowSize * 0.35);
            double overshoot = Math.Max(0.8, ArrowSize * 0.65);

            if (!IsVertical)
            {
                double dimY = DimensionLinePoint.Y;
                dimLineA = new Point2D(FirstPoint.X, dimY);
                dimLineB = new Point2D(SecondPoint.X, dimY);

                double dir1 = dimY >= FirstPoint.Y ? 1.0 : -1.0;
                double dir2 = dimY >= SecondPoint.Y ? 1.0 : -1.0;

                ext1Start = new Point2D(FirstPoint.X, FirstPoint.Y + dir1 * Math.Min(gap, Math.Abs(dimY - FirstPoint.Y)));
                ext1End = new Point2D(FirstPoint.X, dimY + dir1 * overshoot);

                ext2Start = new Point2D(SecondPoint.X, SecondPoint.Y + dir2 * Math.Min(gap, Math.Abs(dimY - SecondPoint.Y)));
                ext2End = new Point2D(SecondPoint.X, dimY + dir2 * overshoot);
            }
            else
            {
                double dimX = DimensionLinePoint.X;
                dimLineA = new Point2D(dimX, FirstPoint.Y);
                dimLineB = new Point2D(dimX, SecondPoint.Y);

                double dir1 = dimX >= FirstPoint.X ? 1.0 : -1.0;
                double dir2 = dimX >= SecondPoint.X ? 1.0 : -1.0;

                ext1Start = new Point2D(FirstPoint.X + dir1 * Math.Min(gap, Math.Abs(dimX - FirstPoint.X)), FirstPoint.Y);
                ext1End = new Point2D(dimX + dir1 * overshoot, FirstPoint.Y);

                ext2Start = new Point2D(SecondPoint.X + dir2 * Math.Min(gap, Math.Abs(dimX - SecondPoint.X)), SecondPoint.Y);
                ext2End = new Point2D(dimX + dir2 * overshoot, SecondPoint.Y);
            }

            textCenter = Point2D.Midpoint(dimLineA, dimLineB);
        }

        public override BoundingBox2D GetBounds()
        {
            ComputeGeometry(out Point2D e1s, out Point2D e1e, out Point2D e2s, out Point2D e2e, out Point2D dA, out Point2D dB, out Point2D tc);
            var box = new BoundingBox2D(FirstPoint, SecondPoint);
            box.Include(e1s);
            box.Include(e1e);
            box.Include(e2s);
            box.Include(e2e);
            box.Include(dA);
            box.Include(dB);
            box.Include(new Point2D(tc.X - TextHeight, tc.Y - TextHeight));
            box.Include(new Point2D(tc.X + TextHeight, tc.Y + TextHeight));
            return box;
        }

        public override double DistanceTo(Point2D point, out Point2D closestPoint)
        {
            ComputeGeometry(out Point2D e1s, out Point2D e1e, out Point2D e2s, out Point2D e2e, out Point2D dA, out Point2D dB, out _);

            double dMain = GeometryMath.DistancePointToSegment(point, dA, dB, out Point2D cMain);
            double dExt1 = GeometryMath.DistancePointToSegment(point, e1s, e1e, out Point2D cExt1);
            double dExt2 = GeometryMath.DistancePointToSegment(point, e2s, e2e, out Point2D cExt2);

            closestPoint = cMain;
            double best = dMain;
            if (dExt1 < best) { best = dExt1; closestPoint = cExt1; }
            if (dExt2 < best) { best = dExt2; closestPoint = cExt2; }
            return best;
        }

        public override bool HitTestWindow(BoundingBox2D selectionBox, bool crossing)
        {
            var bounds = GetBounds();
            if (!crossing)
                return selectionBox.Contains(bounds);

            if (!selectionBox.Intersects(bounds))
                return false;

            ComputeGeometry(out Point2D e1s, out Point2D e1e, out Point2D e2s, out Point2D e2e, out Point2D dA, out Point2D dB, out _);
            return GeometryMath.SegmentIntersectsBox(dA, dB, selectionBox) ||
                   GeometryMath.SegmentIntersectsBox(e1s, e1e, selectionBox) ||
                   GeometryMath.SegmentIntersectsBox(e2s, e2e, selectionBox);
        }

        public override CadEntity Clone()
        {
            var clone = new CadDimension(FirstPoint, SecondPoint, DimensionLinePoint, IsVertical)
            {
                TextHeight = TextHeight,
                ArrowSize = ArrowSize,
                Precision = Precision,
                LinearScale = LinearScale,
                Suffix = Suffix ?? string.Empty,
                TextOverride = TextOverride ?? string.Empty
            };
            CopyBaseTo(clone);
            return clone;
        }
    }
}
