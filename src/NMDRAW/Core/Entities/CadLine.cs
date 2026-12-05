using NMDRAW.Geometry;

namespace NMDRAW.Core.Entities
{
    public class CadLine : CadEntity
    {
        public Point2D Start { get; set; }
        public Point2D End { get; set; }

        public override string EntityTypeName => "LINE";

        public double Length => Start.DistanceTo(End);
        public double AngleDegrees => Start.AngleToDegrees(End);
        public Point2D Midpoint => Point2D.Midpoint(Start, End);

        public CadLine() { }

        public CadLine(Point2D start, Point2D end)
        {
            Start = start;
            End = end;
        }

        public override BoundingBox2D GetBounds()
        {
            return new BoundingBox2D(Start, End);
        }

        public override double DistanceTo(Point2D point, out Point2D closestPoint)
        {
            return GeometryMath.DistancePointToSegment(point, Start, End, out closestPoint);
        }

        public override bool HitTestWindow(BoundingBox2D selectionBox, bool crossing)
        {
            if (!crossing)
                return selectionBox.Contains(Start) && selectionBox.Contains(End);

            return GeometryMath.SegmentIntersectsBox(Start, End, selectionBox);
        }

        public override CadEntity Clone()
        {
            var clone = new CadLine(Start, End);
            CopyBaseTo(clone);
            return clone;
        }
    }
}
