using System;

namespace NMDRAW.Geometry
{
    public struct BoundingBox2D
    {
        public double MinX { get; private set; }
        public double MinY { get; private set; }
        public double MaxX { get; private set; }
        public double MaxY { get; private set; }
        public bool IsEmpty { get; private set; }

        public static BoundingBox2D Empty => new BoundingBox2D
        {
            MinX = double.PositiveInfinity,
            MinY = double.PositiveInfinity,
            MaxX = double.NegativeInfinity,
            MaxY = double.NegativeInfinity,
            IsEmpty = true
        };

        public BoundingBox2D(Point2D a, Point2D b)
        {
            MinX = Math.Min(a.X, b.X);
            MinY = Math.Min(a.Y, b.Y);
            MaxX = Math.Max(a.X, b.X);
            MaxY = Math.Max(a.Y, b.Y);
            IsEmpty = false;
        }

        public BoundingBox2D(double minX, double minY, double maxX, double maxY)
        {
            MinX = Math.Min(minX, maxX);
            MinY = Math.Min(minY, maxY);
            MaxX = Math.Max(minX, maxX);
            MaxY = Math.Max(minY, maxY);
            IsEmpty = false;
        }

        public double Width => IsEmpty ? 0.0 : MaxX - MinX;
        public double Height => IsEmpty ? 0.0 : MaxY - MinY;
        public Point2D Center => IsEmpty ? Point2D.Zero : new Point2D((MinX + MaxX) * 0.5, (MinY + MaxY) * 0.5);

        public void Include(Point2D p)
        {
            if (IsEmpty)
            {
                MinX = MaxX = p.X;
                MinY = MaxY = p.Y;
                IsEmpty = false;
            }
            else
            {
                if (p.X < MinX) MinX = p.X;
                if (p.Y < MinY) MinY = p.Y;
                if (p.X > MaxX) MaxX = p.X;
                if (p.Y > MaxY) MaxY = p.Y;
            }
        }

        public void Include(BoundingBox2D other)
        {
            if (other.IsEmpty) return;
            Include(new Point2D(other.MinX, other.MinY));
            Include(new Point2D(other.MaxX, other.MaxY));
        }

        public bool Contains(Point2D p)
        {
            if (IsEmpty) return false;
            return p.X >= MinX && p.X <= MaxX && p.Y >= MinY && p.Y <= MaxY;
        }

        public bool Contains(BoundingBox2D other)
        {
            if (IsEmpty || other.IsEmpty) return false;
            return other.MinX >= MinX && other.MaxX <= MaxX &&
                   other.MinY >= MinY && other.MaxY <= MaxY;
        }

        public bool Intersects(BoundingBox2D other)
        {
            if (IsEmpty || other.IsEmpty) return false;
            return !(other.MaxX < MinX || other.MinX > MaxX ||
                     other.MaxY < MinY || other.MinY > MaxY);
        }

        public BoundingBox2D Inflated(double margin)
        {
            if (IsEmpty) return this;
            return new BoundingBox2D(
                MinX - margin,
                MinY - margin,
                MaxX + margin,
                MaxY + margin);
        }

        public double DistanceSquaredToPoint(Point2D p)
        {
            if (IsEmpty) return double.PositiveInfinity;
            double dx = 0.0;
            if (p.X < MinX) dx = MinX - p.X;
            else if (p.X > MaxX) dx = p.X - MaxX;

            double dy = 0.0;
            if (p.Y < MinY) dy = MinY - p.Y;
            else if (p.Y > MaxY) dy = p.Y - MaxY;

            return dx * dx + dy * dy;
        }
    }
}
