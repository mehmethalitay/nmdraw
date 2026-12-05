using System;
using System.IO;
using NMDRAW.Geometry;
using SkiaSharp;

namespace NMDRAW.Core.Entities
{
    /// <summary>
    /// Bellek dostu paylaşımlı görsel tamponu:
    /// Undo/Redo, Move, Copy ve canlı önizleme klonlarında piksel verisi kopyalanmaz, tek örnek paylaşılır.
    /// </summary>
    public sealed class SharedImageResource
    {
        private readonly object _sync = new object();
        private SKBitmap _decodedBitmap;

        public byte[] EncodedBytes { get; }
        public string SourceFilePath { get; set; }
        public int PixelWidth { get; private set; }
        public int PixelHeight { get; private set; }

        public SharedImageResource(byte[] encodedBytes, string sourceFilePath = null)
        {
            EncodedBytes = encodedBytes ?? throw new ArgumentNullException(nameof(encodedBytes));
            SourceFilePath = sourceFilePath;
            EnsureDecoded();
        }

        public static SharedImageResource FromFile(string filePath)
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            return new SharedImageResource(bytes, filePath);
        }

        public static SharedImageResource FromBitmap(SKBitmap bitmap, string optionalSavePath = null)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            using (var image = SKImage.FromBitmap(bitmap))
            using (var data = image.Encode(SKEncodedImageFormat.Png, 95))
            {
                byte[] bytes = data.ToArray();
                if (!string.IsNullOrWhiteSpace(optionalSavePath))
                {
                    try
                    {
                        string dir = Path.GetDirectoryName(optionalSavePath);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                            Directory.CreateDirectory(dir);
                        File.WriteAllBytes(optionalSavePath, bytes);
                    }
                    catch
                    {
                        optionalSavePath = null;
                    }
                }
                return new SharedImageResource(bytes, optionalSavePath);
            }
        }

        public SKBitmap GetBitmap()
        {
            return EnsureDecoded();
        }

        public string EnsurePersistentPngFile()
        {
            if (!string.IsNullOrWhiteSpace(SourceFilePath) && File.Exists(SourceFilePath))
                return SourceFilePath;

            try
            {
                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "NMDRAW",
                    "ImageCache");
                if (!Directory.Exists(cacheDir))
                    Directory.CreateDirectory(cacheDir);

                string filePath = Path.Combine(cacheDir, "img_" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".png");
                File.WriteAllBytes(filePath, EncodedBytes);
                SourceFilePath = filePath;
                return filePath;
            }
            catch
            {
                return null;
            }
        }

        private SKBitmap EnsureDecoded()
        {
            if (_decodedBitmap != null)
                return _decodedBitmap;

            lock (_sync)
            {
                if (_decodedBitmap == null)
                {
                    _decodedBitmap = SKBitmap.Decode(EncodedBytes);
                    if (_decodedBitmap != null)
                    {
                        PixelWidth = Math.Max(1, _decodedBitmap.Width);
                        PixelHeight = Math.Max(1, _decodedBitmap.Height);
                    }
                    else
                    {
                        PixelWidth = 100;
                        PixelHeight = 100;
                    }
                }
                return _decodedBitmap;
            }
        }
    }

    /// <summary>
    /// Tuval üzerinde üzerinden çizim yapmak (altlık / trace) veya sonradan DXF vektöre dönüştürmek için
    /// kullanılan referans görsel varlığı (PNG, JPG, BMP, WebP, Pano Görseli).
    /// </summary>
    public class CadRasterImage : CadEntity
    {
        public SharedImageResource Resource { get; set; }

        /// <summary>Görselin sol-alt dünya koordinatı (mm).</summary>
        public Point2D Position { get; set; }

        /// <summary>Dünya birimi cinsinden genişlik (mm).</summary>
        public double WidthMm { get; set; }

        /// <summary>Dünya birimi cinsinden yükseklik (mm).</summary>
        public double HeightMm { get; set; }

        /// <summary>CCW dönüş açısı (derece).</summary>
        public double RotationDegrees { get; set; }

        /// <summary>Görünürlük / saydamlık (0.05 .. 1.0, varsayılan 0.65).</summary>
        public double Opacity { get; set; } = 0.65;

        public bool FlipHorizontal { get; set; }
        public bool FlipVertical { get; set; }

        public override string EntityTypeName => "Altlık Görsel (Image)";

        public double AspectRatio => HeightMm > 1e-6 ? WidthMm / HeightMm : 1.0;

        public CadRasterImage(SharedImageResource resource, Point2D position, double widthMm, double heightMm, double opacity = 0.65)
        {
            Resource = resource ?? throw new ArgumentNullException(nameof(resource));
            Position = position;
            WidthMm = Math.Max(0.1, widthMm);
            HeightMm = Math.Max(0.1, heightMm);
            Opacity = Math.Max(0.05, Math.Min(1.0, opacity));
        }

        public void GetWorldCorners(out Point2D bottomLeft, out Point2D bottomRight, out Point2D topRight, out Point2D topLeft)
        {
            double rad = RotationDegrees * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            Point2D ux = new Point2D(cos * WidthMm, sin * WidthMm);
            Point2D uy = new Point2D(-sin * HeightMm, cos * HeightMm);

            bottomLeft = Position;
            bottomRight = Position + ux;
            topRight = Position + ux + uy;
            topLeft = Position + uy;
        }

        public Point2D Center
        {
            get
            {
                GetWorldCorners(out Point2D bl, out _, out Point2D tr, out _);
                return Point2D.Midpoint(bl, tr);
            }
        }

        public override BoundingBox2D GetBounds()
        {
            GetWorldCorners(out Point2D bl, out Point2D br, out Point2D tr, out Point2D tl);
            var box = new BoundingBox2D(bl, br);
            box.Include(tr);
            box.Include(tl);
            return box;
        }

        public override double DistanceTo(Point2D point, out Point2D closestPoint)
        {
            // AutoCAD IMAGE davranışı: Üzerinden çizim yapılırken orta alana tıklamaları engellememek için
            // görsel çerçeve kenarlarından seçilir!
            GetWorldCorners(out Point2D bl, out Point2D br, out Point2D tr, out Point2D tl);

            double best = GeometryMath.DistancePointToSegment(point, bl, br, out closestPoint);

            double d2 = GeometryMath.DistancePointToSegment(point, br, tr, out Point2D cp2);
            if (d2 < best) { best = d2; closestPoint = cp2; }

            double d3 = GeometryMath.DistancePointToSegment(point, tr, tl, out Point2D cp3);
            if (d3 < best) { best = d3; closestPoint = cp3; }

            double d4 = GeometryMath.DistancePointToSegment(point, tl, bl, out Point2D cp4);
            if (d4 < best) { best = d4; closestPoint = cp4; }

            return best;
        }

        public override CadEntity Clone()
        {
            var copy = new CadRasterImage(Resource, Position, WidthMm, HeightMm, Opacity)
            {
                RotationDegrees = RotationDegrees,
                FlipHorizontal = FlipHorizontal,
                FlipVertical = FlipVertical
            };
            CopyBaseTo(copy);
            return copy;
        }
    }
}
