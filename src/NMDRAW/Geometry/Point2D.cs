using System;
using System.Globalization;

namespace NMDRAW.Geometry
{
    public readonly struct Point2D : IEquatable<Point2D>
    {
        public static readonly Point2D Zero = new Point2D(0.0, 0.0);

        public double X { get; }
        public double Y { get; }

        public Point2D(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double DistanceTo(Point2D other)
        {
            double dx = other.X - X;
            double dy = other.Y - Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public double DistanceSquaredTo(Point2D other)
        {
            double dx = other.X - X;
            double dy = other.Y - Y;
            return dx * dx + dy * dy;
        }

        public static Point2D Midpoint(Point2D a, Point2D b)
        {
            return new Point2D((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
        }

        public static Point2D Polar(Point2D origin, double distance, double angleDegrees)
        {
            double rad = angleDegrees * Math.PI / 180.0;
            return new Point2D(
                origin.X + distance * Math.Cos(rad),
                origin.Y + distance * Math.Sin(rad));
        }

        public double AngleToDegrees(Point2D target)
        {
            double rad = Math.Atan2(target.Y - Y, target.X - X);
            double deg = rad * 180.0 / Math.PI;
            if (deg < 0.0)
                deg += 360.0;
            return deg;
        }

        public static Point2D operator +(Point2D a, Point2D b) => new Point2D(a.X + b.X, a.Y + b.Y);
        public static Point2D operator -(Point2D a, Point2D b) => new Point2D(a.X - b.X, a.Y - b.Y);
        public static Point2D operator *(Point2D p, double s) => new Point2D(p.X * s, p.Y * s);
        public static Point2D operator /(Point2D p, double s) => new Point2D(p.X / s, p.Y / s);

        public bool Equals(Point2D other) => X.Equals(other.X) && Y.Equals(other.Y);
        public override bool Equals(object obj) => obj is Point2D other && Equals(other);
        public override int GetHashCode() => unchecked((X.GetHashCode() * 397) ^ Y.GetHashCode());
        public static bool operator ==(Point2D left, Point2D right) => left.Equals(right);
        public static bool operator !=(Point2D left, Point2D right) => !left.Equals(right);

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F2}, {1:F2}", X, Y);
        }
    }
}
