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

        private BoundingBox2D _cachedBounds;
        private double _cachedTotalLength;
        private bool _hasValidBounds;
        private bool _hasValidLength;
        private int _cachedCount = -1;
        private bool _cachedClosed;
        private Point2D _cachedFirstPos;
        private Point2D _cachedMidPos;
        private Point2D _cachedLastPos;
        private double _cachedFirstBulge;
        private double _cachedMidBulge;

        public override string EntityTypeName => "LWPOLYLINE";

        public CadPolyline() { }

        public CadPolyline(IEnumerable<PolylineVertex> vertices, bool isClosed = false)
        {
            if (vertices != null)
                Vertices.AddRange(vertices);
            IsClosed = isClosed;
        }

        public override void InvalidateCache()
        {
            _hasValidBounds = false;
            _hasValidLength = false;
            _cachedCount = -1;
        }

        private bool IsStateSignatureMatching()
        {
            int cnt = Vertices.Count;
            if (cnt != _cachedCount || IsClosed != _cachedClosed)
                return false;
            if (cnt == 0)
                return true;

            var first = Vertices[0];
            var mid = Vertices[cnt >> 1];
            var last = Vertices[cnt - 1];
            return first.Position.X == _cachedFirstPos.X &&
                   first.Position.Y == _cachedFirstPos.Y &&
                   first.Bulge == _cachedFirstBulge &&
                   mid.Position.X == _cachedMidPos.X &&
                   mid.Position.Y == _cachedMidPos.Y &&
                   mid.Bulge == _cachedMidBulge &&
                   last.Position.X == _cachedLastPos.X &&
                   last.Position.Y == _cachedLastPos.Y;
        }

        private void CaptureStateSignature()
        {
            int cnt = Vertices.Count;
            _cachedCount = cnt;
            _cachedClosed = IsClosed;
            if (cnt > 0)
            {
                _cachedFirstPos = Vertices[0].Position;
                _cachedFirstBulge = Vertices[0].Bulge;
                _cachedMidPos = Vertices[cnt >> 1].Position;
                _cachedMidBulge = Vertices[cnt >> 1].Bulge;
                _cachedLastPos = Vertices[cnt - 1].Position;
            }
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
                if (_hasValidLength && IsStateSignatureMatching())
                    return _cachedTotalLength;

                double total = 0.0;
                int segs = SegmentCount;
                for (int i = 0; i < segs; i++)
                {
                    GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                    if (Math.Abs(bulge) > 1e-6 &&
                        GeometryMath.TryBulgeToArc(p1, p2, bulge, out _, out double radius, out double sDeg, out double eDeg))
                    {
                        double sweepRad = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg) * Math.PI / 180.0;
                        total += radius * sweepRad;
                    }
                    else
                    {
                        total += p1.DistanceTo(p2);
                    }
                }

                _cachedTotalLength = total;
                _hasValidLength = true;
                CaptureStateSignature();
                return total;
            }
        }

        public override BoundingBox2D GetBounds()
        {
            if (_hasValidBounds && IsStateSignatureMatching())
                return _cachedBounds;

            var box = BoundingBox2D.Empty;
            int vCount = Vertices.Count;
            if (vCount == 0)
            {
                _cachedBounds = box;
                _hasValidBounds = true;
                CaptureStateSignature();
                return box;
            }

            if (vCount == 1)
            {
                box.Include(Vertices[0].Position);
                _cachedBounds = box;
                _hasValidBounds = true;
                CaptureStateSignature();
                return box;
            }

            int segs = SegmentCount;
            for (int i = 0; i < segs; i++)
            {
                GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                if (Math.Abs(bulge) > 1e-6 &&
                    GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                {
                    box.Include(GeometryMath.GetArcBoundingBox(c, r, sDeg, eDeg));
                }
                else
                {
                    box.Include(p1);
                    box.Include(p2);
                }
            }

            _cachedBounds = box;
            _hasValidBounds = true;
            CaptureStateSignature();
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
            double minDistSq = double.PositiveInfinity;
            int segs = SegmentCount;

            for (int i = 0; i < segs; i++)
            {
                GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);

                // Düz segmentler için hızlı AABB ön-elemesi (çok köşeli polyline'larda 10x hız kazandırır)
                if (Math.Abs(bulge) <= 1e-6)
                {
                    double sMinX = p1.X < p2.X ? p1.X : p2.X;
                    double sMaxX = p1.X > p2.X ? p1.X : p2.X;
                    double sMinY = p1.Y < p2.Y ? p1.Y : p2.Y;
                    double sMaxY = p1.Y > p2.Y ? p1.Y : p2.Y;

                    double qx = point.X < sMinX ? (sMinX - point.X) : (point.X > sMaxX ? (point.X - sMaxX) : 0.0);
                    double qy = point.Y < sMinY ? (sMinY - point.Y) : (point.Y > sMaxY ? (point.Y - sMaxY) : 0.0);
                    if (qx * qx + qy * qy >= minDistSq)
                        continue;

                    double dSeg = GeometryMath.DistancePointToSegment(point, p1, p2, out Point2D cpSeg);
                    if (dSeg < minDist)
                    {
                        minDist = dSeg;
                        minDistSq = dSeg * dSeg;
                        closestPoint = cpSeg;
                    }
                }
                else
                {
                    double dArc;
                    Point2D cpArc;
                    if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                    {
                        dArc = GeometryMath.DistancePointToArc(point, c, r, sDeg, eDeg, out cpArc);
                    }
                    else
                    {
                        dArc = GeometryMath.DistancePointToSegment(point, p1, p2, out cpArc);
                    }

                    if (dArc < minDist)
                    {
                        minDist = dArc;
                        minDistSq = dArc * dArc;
                        closestPoint = cpArc;
                    }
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

            // Tüm poligon zaten seçim kutusunun içindeyse anında true döndür
            if (selectionBox.Contains(bounds))
                return true;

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
