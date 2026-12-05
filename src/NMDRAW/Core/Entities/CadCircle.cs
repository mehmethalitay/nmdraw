using System;
using NMDRAW.Geometry;

namespace NMDRAW.Core.Entities
{
    public class CadCircle : CadEntity
    {
        public Point2D Center { get; set; }
        public double Radius { get; set; }

        public override string EntityTypeName => "CIRCLE";

        public double Diameter => Radius * 2.0;
        public double Circumference => 2.0 * Math.PI * Radius;
        public double Area => Math.PI * Radius * Radius;

        public CadCircle() { }

        public CadCircle(Point2D center, double radius)
        {
            Center = center;
            Radius = Math.Max(1e-6, radius);
        }

        public override BoundingBox2D GetBounds()
        {
            return new BoundingBox2D(
                Center.X - Radius,
                Center.Y - Radius,
                Center.X + Radius,
                Center.Y + Radius);
        }

        public override double DistanceTo(Point2D point, out Point2D closestPoint)
        {
            double dist = Center.DistanceTo(point);
            if (dist < 1e-9)
            {
                closestPoint = new Point2D(Center.X + Radius, Center.Y);
                return Radius;
            }

            double scale = Radius / dist;
            closestPoint = new Point2D(
                Center.X + (point.X - Center.X) * scale,
                Center.Y + (point.Y - Center.Y) * scale);
            return Math.Abs(dist - Radius);
        }

        public override bool HitTestWindow(BoundingBox2D selectionBox, bool crossing)
        {
            var bounds = GetBounds();
            if (!crossing)
                return selectionBox.Contains(bounds);

            if (!selectionBox.Intersects(bounds))
                return false;

            double clampedX = Math.Max(selectionBox.MinX, Math.Min(Center.X, selectionBox.MaxX));
            double clampedY = Math.Max(selectionBox.MinY, Math.Min(Center.Y, selectionBox.MaxY));
            double dMin = Center.DistanceTo(new Point2D(clampedX, clampedY));

            double d1 = Center.DistanceTo(new Point2D(selectionBox.MinX, selectionBox.MinY));
            double d2 = Center.DistanceTo(new Point2D(selectionBox.MaxX, selectionBox.MinY));
            double d3 = Center.DistanceTo(new Point2D(selectionBox.MaxX, selectionBox.MaxY));
            double d4 = Center.DistanceTo(new Point2D(selectionBox.MinX, selectionBox.MaxY));
            double dMax = Math.Max(Math.Max(d1, d2), Math.Max(d3, d4));

            return dMin <= Radius && dMax >= Radius;
        }

        public override CadEntity Clone()
        {
            var clone = new CadCircle(Center, Radius);
            CopyBaseTo(clone);
            return clone;
        }
    }
}
