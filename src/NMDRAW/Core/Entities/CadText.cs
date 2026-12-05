using System;
using NMDRAW.Geometry;

namespace NMDRAW.Core.Entities
{
    public class CadText : CadEntity
    {
        public Point2D Position { get; set; }
        public string Text { get; set; } = string.Empty;
        public string FontFamily { get; set; } = "Arial";
        public double Height { get; set; } = 10.0;
        public bool IsBold { get; set; } = false;
        public bool IsItalic { get; set; } = false;
        public double Rotation { get; set; } = 0.0;
        public double LetterSpacing { get; set; } = 1.0;

        /// <summary>Geriye dönük uyumluluk için Text takma adı.</summary>
        public string Value
        {
            get => Text;
            set => Text = value ?? string.Empty;
        }

        /// <summary>Geriye dönük uyumluluk için Rotation takma adı.</summary>
        public double RotationDegrees
        {
            get => Rotation;
            set => Rotation = value;
        }

        public override string EntityTypeName => "TEXT";

        public CadText() { }

        public CadText(
            Point2D position,
            string text,
            double height = 10.0,
            double rotation = 0.0,
            string fontFamily = "Arial",
            bool isBold = false,
            bool isItalic = false,
            double letterSpacing = 1.0)
        {
            Position = position;
            Text = text ?? string.Empty;
            Height = Math.Max(0.1, height);
            Rotation = rotation;
            FontFamily = string.IsNullOrWhiteSpace(fontFamily) ? "Arial" : fontFamily;
            IsBold = isBold;
            IsItalic = isItalic;
            LetterSpacing = Math.Max(0.2, letterSpacing);
        }

        public override BoundingBox2D GetBounds()
        {
            int charCount = Math.Max(1, (Text ?? string.Empty).Length);
            double spacing = Math.Max(0.2, LetterSpacing);
            double boldFactor = IsBold ? 1.08 : 1.0;
            double approxWidth = Math.Max(Height * 0.65, charCount * Height * 0.68 * spacing * boldFactor);
            double approxHeight = Height * 1.15;
            double descender = Height * 0.22;

            double rad = Rotation * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            Point2D TransformLocal(double lx, double ly)
            {
                return new Point2D(
                    Position.X + lx * cos - ly * sin,
                    Position.Y + lx * sin + ly * cos);
            }

            Point2D p0 = TransformLocal(0.0, -descender);
            Point2D p1 = TransformLocal(approxWidth, -descender);
            Point2D p2 = TransformLocal(approxWidth, approxHeight);
            Point2D p3 = TransformLocal(0.0, approxHeight);

            var box = new BoundingBox2D(p0, p1);
            box.Include(p2);
            box.Include(p3);
            return box;
        }

        public override double DistanceTo(Point2D point, out Point2D closestPoint)
        {
            // Metni kendi yerel döndürülmüş dikdörtgeninde test et (eğik yazılarda bile kusursuz seçim sağlar)
            int charCount = Math.Max(1, (Text ?? string.Empty).Length);
            double spacing = Math.Max(0.2, LetterSpacing);
            double boldFactor = IsBold ? 1.08 : 1.0;
            double width = Math.Max(Height * 0.65, charCount * Height * 0.68 * spacing * boldFactor);
            double minY = -Height * 0.22;
            double maxY = Height * 1.12;

            double rad = -Rotation * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            double dx = point.X - Position.X;
            double dy = point.Y - Position.Y;
            double lx = dx * cos - dy * sin;
            double ly = dx * sin + dy * cos;

            double cxLocal = Math.Max(0.0, Math.Min(lx, width));
            double cyLocal = Math.Max(minY, Math.Min(ly, maxY));

            double invCos = Math.Cos(Rotation * Math.PI / 180.0);
            double invSin = Math.Sin(Rotation * Math.PI / 180.0);
            closestPoint = new Point2D(
                Position.X + cxLocal * invCos - cyLocal * invSin,
                Position.Y + cxLocal * invSin + cyLocal * invCos);

            return point.DistanceTo(closestPoint);
        }

        public override CadEntity Clone()
        {
            var clone = new CadText(Position, Text, Height, Rotation, FontFamily, IsBold, IsItalic, LetterSpacing);
            CopyBaseTo(clone);
            return clone;
        }
    }
}
