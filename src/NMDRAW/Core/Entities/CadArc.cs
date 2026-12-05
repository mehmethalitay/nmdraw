using System;
using NMDRAW.Geometry;

namespace NMDRAW.Core.Entities
{
    public class CadArc : CadEntity
    {
        public Point2D Center { get; set; }
        public double Radius { get; set; }

        /// <summary>Saatin tersi (CCW) başlangıç açısı (derece).</summary>
        public double StartAngle { get; set; }

        /// <summary>Saatin tersi (CCW) bitiş açısı (derece).</summary>
        public double EndAngle { get; set; }

        public override string EntityTypeName => "ARC";

        public Point2D StartPoint => Point2D.Polar(Center, Radius, StartAngle);
        public Point2D EndPoint => Point2D.Polar(Center, Radius, EndAngle);
        public double SweepAngle => GeometryMath.GetSweepDegreesCCW(StartAngle, EndAngle);
        public Point2D MidPoint => Point2D.Polar(Center, Radius, StartAngle + SweepAngle * 0.5);
        public double ArcLength => Radius * SweepAngle * Math.PI / 180.0;

        public CadArc() { }

        public CadArc(Point2D center, double radius, double startAngle, double endAngle)
        {
            Center = center;
            Radius = Math.Max(1e-6, radius);
            StartAngle = GeometryMath.NormalizeAngleDegrees(startAngle);
            EndAngle = GeometryMath.NormalizeAngleDegrees(endAngle);
        }

        public override BoundingBox2D GetBounds()
        {
            return GeometryMath.GetArcBoundingBox(Center, Radius, StartAngle, EndAngle);
        }

        public override double DistanceTo(Point2D point, out Point2D closestPoint)
        {
            return GeometryMath.DistancePointToArc(point, Center, Radius, StartAngle, EndAngle, out closestPoint);
        }

        public override bool HitTestWindow(BoundingBox2D selectionBox, bool crossing)
        {
            var bounds = GetBounds();
            if (!crossing)
                return selectionBox.Contains(bounds);

            if (!selectionBox.Intersects(bounds))
                return false;

            if (selectionBox.Contains(StartPoint) || selectionBox.Contains(EndPoint) || selectionBox.Contains(MidPoint))
                return true;

            // Yay segman örneklemesi ile hassas crossing kontrolü
            int steps = 16;
            double sweep = SweepAngle;
            Point2D prev = StartPoint;
            for (int i = 1; i <= steps; i++)
            {
                double ang = StartAngle + sweep * i / steps;
                Point2D curr = Point2D.Polar(Center, Radius, ang);
                if (GeometryMath.SegmentIntersectsBox(prev, curr, selectionBox))
                    return true;
                prev = curr;
            }
            return false;
        }

        public override CadEntity Clone()
        {
            var clone = new CadArc(Center, Radius, StartAngle, EndAngle);
            CopyBaseTo(clone);
            return clone;
        }
    }
}
