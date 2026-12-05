using System;
using System.Collections.Generic;
using NMDRAW.Geometry;

namespace NMDRAW.Core.Entities
{
    public struct PolylineVertex
    {
        public Point2D Position { get; set; }
        public double Bulge { get; set; }

        public PolylineVertex(Point2D position, double bulge = 0.0)
        {
            Position = position;
            Bulge = bulge;
        }
    }

    public class CadPolyline : CadEntity
    {
        public List<PolylineVertex> Vertices { get; } = new List<PolylineVertex>();
        public bool IsClosed { get; set; }

        public override string EntityTypeName => "LWPOLYLINE";

        public CadPolyline() { }

        public CadPolyline(IEnumerable<PolylineVertex> vertices, bool isClosed = false)
        {
            if (vertices != null)
                Vertices.AddRange(vertices);
            IsClosed = isClosed;
        }

        public int SegmentCount
        {
            get
            {
                if (Vertices.Count < 2) return 0;
                return IsClosed ? Vertices.Count : Vertices.Count - 1;
            }
        }

        public void GetSegment(int index, out Point2D p1, out Point2D p2, out double bulge)
        {
            var v1 = Vertices[index];
            var v2 = Vertices[(index + 1) % Vertices.Count];
            p1 = v1.Position;
            p2 = v2.Position;
            bulge = v1.Bulge;
        }

        public double TotalLength
        {
            get
            {
                double total = 0.0;
                int segs = SegmentCount;
                for (int i = 0; i < segs; i++)
                {
                    GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                    if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out _, out double radius, out double sDeg, out double eDeg))
                    {
                        double sweepRad = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg) * Math.PI / 180.0;
                        total += radius * sweepRad;
                    }
                    else
                    {
                        total += p1.DistanceTo(p2);
                    }
                }
                return total;
            }
        }

        public override BoundingBox2D GetBounds()
        {
            var box = BoundingBox2D.Empty;
            if (Vertices.Count == 0) return box;
            if (Vertices.Count == 1)
            {
                box.Include(Vertices[0].Position);
                return box;
            }

            int segs = SegmentCount;
            for (int i = 0; i < segs; i++)
            {
                GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                {
                    box.Include(GeometryMath.GetArcBoundingBox(c, r, sDeg, eDeg));
                }
                else
                {
                    box.Include(p1);
                    box.Include(p2);
                }
            }
            return box;
        }

        public override double DistanceTo(Point2D point, out Point2D closestPoint)
        {
            closestPoint = Point2D.Zero;
            if (Vertices.Count == 0) return double.PositiveInfinity;
            if (Vertices.Count == 1)
            {
                closestPoint = Vertices[0].Position;
                return point.DistanceTo(closestPoint);
            }

            double minDist = double.PositiveInfinity;
            int segs = SegmentCount;
            for (int i = 0; i < segs; i++)
            {
                GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                double d;
                Point2D cp;
                if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                {
                    d = GeometryMath.DistancePointToArc(point, c, r, sDeg, eDeg, out cp);
                }
                else
                {
                    d = GeometryMath.DistancePointToSegment(point, p1, p2, out cp);
                }

                if (d < minDist)
                {
                    minDist = d;
                    closestPoint = cp;
                }
            }
            return minDist;
        }

        public override bool HitTestWindow(BoundingBox2D selectionBox, bool crossing)
        {
            var bounds = GetBounds();
            if (bounds.IsEmpty) return false;
            if (!crossing)
                return selectionBox.Contains(bounds);

            if (!selectionBox.Intersects(bounds))
                return false;

            int segs = SegmentCount;
            for (int i = 0; i < segs; i++)
            {
                GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                if (Math.Abs(bulge) < 1e-6)
                {
                    if (GeometryMath.SegmentIntersectsBox(p1, p2, selectionBox))
                        return true;
                }
                else if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                {
                    if (selectionBox.Intersects(GeometryMath.GetArcBoundingBox(c, r, sDeg, eDeg)))
                        return true;
                }
            }
            return false;
        }

        public override CadEntity Clone()
        {
            var clone = new CadPolyline(Vertices, IsClosed);
            CopyBaseTo(clone);
            return clone;
        }
    }
}
