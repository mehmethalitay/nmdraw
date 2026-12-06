using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Clipper2Lib;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public sealed class ShapePresetDefinition
    {
        public string Id { get; }
        public string Name { get; }
        public string Category { get; }
        public string Keywords { get; }
        public double DefaultWidthMm { get; }
        public double DefaultHeightMm { get; }
        public int EmojiCodepoint { get; }
        private readonly Func<double, double, List<CadEntity>> _builder;

        public double DefaultAspectRatio => DefaultHeightMm > 1e-6 ? DefaultWidthMm / DefaultHeightMm : 1.0;

        public ShapePresetDefinition(
            string id,
            string name,
            string category,
            string keywords,
            double defaultWidthMm,
            double defaultHeightMm,
            Func<double, double, List<CadEntity>> builder,
            int emojiCodepoint = 0)
        {
            Id = id;
            Name = name;
            Category = category;
            Keywords = keywords ?? string.Empty;
            DefaultWidthMm = defaultWidthMm;
            DefaultHeightMm = defaultHeightMm;
            EmojiCodepoint = emojiCodepoint;
            _builder = builder ?? throw new ArgumentNullException(nameof(builder));
        }

        public List<CadEntity> BuildEntities(Point2D origin, double widthMm, double heightMm, double rotationDeg = 0.0)
        {
            double w = Math.Max(0.1, widthMm);
            double h = Math.Max(0.1, heightMm);
            var raw = _builder(w, h) ?? new List<CadEntity>();
            return ShapeLibraryService.NormalizeAndPlace(raw, origin, w, h, rotationDeg);
        }
    }

    /// <summary>
    /// ~400 adet parametrik CAD şekli ve vektörel Unicode Emoji/Sembol içeren kapalı kontur (0 açık uç) hazır şekil kütüphanesi.
    /// </summary>
    public static class ShapeLibraryService
    {
        private const double ClipperScale = 10000.0;
        private static readonly object _catalogLock = new object();
        private static List<ShapePresetDefinition> _presets;
        private static List<string> _categories;

        public static IReadOnlyList<ShapePresetDefinition> AllPresets
        {
            get
            {
                if (_presets != null) return _presets;
                lock (_catalogLock)
                {
                    if (_presets == null) _presets = BuildCatalog();
                    return _presets;
                }
            }
        }

        public static IReadOnlyList<string> Categories
        {
            get
            {
                if (_categories != null) return _categories;
                lock (_catalogLock)
                {
                    if (_categories == null)
                    {
                        var cats = new List<string> { "Tümü" };
                        foreach (var p in AllPresets)
                        {
                            if (!cats.Any(c => string.Equals(c, p.Category, StringComparison.OrdinalIgnoreCase)))
                                cats.Add(p.Category);
                        }
                        _categories = cats;
                    }
                    return _categories;
                }
            }
        }

        public static void WarmupCatalog()
        {
            var all = AllPresets;
            var cats = Categories;
            if (all.Count > 0)
            {
                all[0].BuildEntities(Point2D.Zero, 40.0, 40.0);
                var emojiSample = all.FirstOrDefault(p => p.EmojiCodepoint != 0);
                emojiSample?.BuildEntities(Point2D.Zero, 40.0, 40.0);
            }
        }

        public static ShapePresetDefinition FindById(string id)
        {
            var all = AllPresets;
            if (string.IsNullOrWhiteSpace(id)) return all[0];
            return all.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? all[0];
        }

        public static ShapePresetDefinition CreateCustomEmojiPreset(string emojiOrSymbolText)
        {
            string clean = (emojiOrSymbolText ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean))
                return null;

            var sample = EmojiGlyphContourProvider.BuildCadEntitiesFromEmojiText(clean);
            if (sample == null || sample.Count == 0)
                return null;

            var box = BoundingBox2D.Empty;
            foreach (var e in sample) box.Include(e.GetBounds());
            if (box.IsEmpty || box.Width < 1e-6 || box.Height < 1e-6)
                return null;

            double ratio = Math.Max(0.2, Math.Min(5.0, box.Width / box.Height));
            double defW = ratio >= 1.0 ? 100.0 : Math.Round(100.0 * ratio, 1);
            double defH = ratio >= 1.0 ? Math.Round(100.0 / ratio, 1) : 100.0;

            return new ShapePresetDefinition(
                "custom_emoji_" + clean.GetHashCode().ToString("X8", CultureInfo.InvariantCulture),
                "Özel Emoji: " + clean,
                "Özel Emoji",
                clean,
                defW,
                defH,
                (w, h) => EmojiGlyphContourProvider.BuildCadEntitiesFromEmojiText(clean));
        }

        public static IReadOnlyList<ShapePresetDefinition> Filter(string category, string searchQuery)
        {
            IEnumerable<ShapePresetDefinition> q = AllPresets;
            if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "Tümü", StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(p => string.Equals(p.Category, category, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                string normTerm = NormalizeSearchText(searchQuery.Trim());
                string rawTerm = searchQuery.Trim();
                q = q.Where(p =>
                    NormalizeSearchText(p.Name).Contains(normTerm) ||
                    NormalizeSearchText(p.Category).Contains(normTerm) ||
                    NormalizeSearchText(p.Keywords).Contains(normTerm) ||
                    p.Name.IndexOf(rawTerm, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Keywords.IndexOf(rawTerm, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            return q.ToList();
        }

        private static string NormalizeSearchText(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            char[] arr = s.ToLowerInvariant().ToCharArray();
            for (int i = 0; i < arr.Length; i++)
            {
                switch (arr[i])
                {
                    case 'ı': arr[i] = 'i'; break;
                    case 'ğ': arr[i] = 'g'; break;
                    case 'ü': arr[i] = 'u'; break;
                    case 'ş': arr[i] = 's'; break;
                    case 'ö': arr[i] = 'o'; break;
                    case 'ç': arr[i] = 'c'; break;
                    case 'â': arr[i] = 'a'; break;
                    case 'î': arr[i] = 'i'; break;
                    case 'û': arr[i] = 'u'; break;
                }
            }
            return new string(arr);
        }

        internal static List<CadEntity> NormalizeAndPlace(
            List<CadEntity> entities,
            Point2D origin,
            double targetWidth,
            double targetHeight,
            double rotationDeg)
        {
            var result = new List<CadEntity>();
            if (entities == null || entities.Count == 0)
                return result;

            var box = BoundingBox2D.Empty;
            foreach (var e in entities)
            {
                if (e != null)
                    box.Include(e.GetBounds());
            }

            if (box.IsEmpty || box.Width < 1e-9 || box.Height < 1e-9)
                return result;

            Point2D center = box.Center;
            double sx = targetWidth / box.Width;
            double sy = targetHeight / box.Height;
            bool uniform = Math.Abs(sx - sy) <= 1e-4;

            foreach (var e in entities)
            {
                if (e == null) continue;

                if (uniform)
                {
                    double s = 0.5 * (sx + sy);
                    switch (e)
                    {
                        case CadCircle c:
                        {
                            Point2D nc = new Point2D((c.Center.X - center.X) * s, (c.Center.Y - center.Y) * s);
                            result.Add(new CadCircle(nc, c.Radius * s));
                            break;
                        }
                        case CadPolyline pl:
                        {
                            var np = new CadPolyline { IsClosed = pl.IsClosed };
                            foreach (var v in pl.Vertices)
                            {
                                Point2D p = new Point2D((v.Position.X - center.X) * s, (v.Position.Y - center.Y) * s);
                                np.Vertices.Add(new PolylineVertex(p, v.Bulge));
                            }
                            np.InvalidateCache();
                            result.Add(np);
                            break;
                        }
                    }
                }
                else
                {
                    switch (e)
                    {
                        case CadCircle c:
                        {
                            var np = new CadPolyline { IsClosed = true };
                            const int steps = 64;
                            for (int i = 0; i < steps; i++)
                            {
                                double a = 2.0 * Math.PI * i / steps;
                                double px = (c.Center.X + c.Radius * Math.Cos(a) - center.X) * sx;
                                double py = (c.Center.Y + c.Radius * Math.Sin(a) - center.Y) * sy;
                                np.Vertices.Add(new PolylineVertex(new Point2D(px, py)));
                            }
                            np.InvalidateCache();
                            result.Add(np);
                            break;
                        }
                        case CadPolyline pl:
                        {
                            var np = new CadPolyline { IsClosed = pl.IsClosed };
                            int segs = pl.SegmentCount;
                            for (int i = 0; i < segs; i++)
                            {
                                pl.GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                                np.Vertices.Add(new PolylineVertex(new Point2D((p1.X - center.X) * sx, (p1.Y - center.Y) * sy)));

                                if (Math.Abs(bulge) > 1e-6 &&
                                    GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D ac, out double ar, out double sDeg, out double eDeg))
                                {
                                    double a1 = ac.AngleToDegrees(p1);
                                    double sweepSigned = bulge > 0
                                        ? GeometryMath.GetSweepDegreesCCW(sDeg, eDeg)
                                        : -GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                                    int sub = Math.Max(6, (int)Math.Ceiling(Math.Abs(sweepSigned) / 7.5));
                                    for (int k = 1; k < sub; k++)
                                    {
                                        double ang = a1 + sweepSigned * k / sub;
                                        Point2D m = Point2D.Polar(ac, ar, ang);
                                        np.Vertices.Add(new PolylineVertex(new Point2D((m.X - center.X) * sx, (m.Y - center.Y) * sy)));
                                    }
                                }
                            }
                            if (!pl.IsClosed && pl.Vertices.Count > 0)
                            {
                                Point2D last = pl.Vertices[pl.Vertices.Count - 1].Position;
                                np.Vertices.Add(new PolylineVertex(new Point2D((last.X - center.X) * sx, (last.Y - center.Y) * sy)));
                            }
                            np.InvalidateCache();
                            result.Add(np);
                            break;
                        }
                    }
                }
            }

            foreach (var ent in result)
            {
                if (Math.Abs(rotationDeg) > 1e-7)
                    EntityTransformService.RotateInPlace(ent, Point2D.Zero, rotationDeg);
                if (Math.Abs(origin.X) > 1e-9 || Math.Abs(origin.Y) > 1e-9)
                    EntityTransformService.TranslateInPlace(ent, origin.X, origin.Y);
            }

            return result;
        }

        private static double BulgeViaMid(Point2D pStart, Point2D pMid, Point2D pEnd)
        {
            if (!GeometryMath.TryArcFrom3Points(pStart, pMid, pEnd, out Point2D c, out _, out _, out _))
                return 0.0;

            double a1 = c.AngleToDegrees(pStart);
            double aMid = c.AngleToDegrees(pMid);
            double a2 = c.AngleToDegrees(pEnd);

            if (GeometryMath.IsAngleInSweepCCW(aMid, a1, a2))
            {
                double sweepDeg = GeometryMath.GetSweepDegreesCCW(a1, a2);
                return Math.Tan(sweepDeg * Math.PI / 720.0);
            }
            else
            {
                double sweepDeg = GeometryMath.GetSweepDegreesCCW(a2, a1);
                return -Math.Tan(sweepDeg * Math.PI / 720.0);
            }
        }

        private static CadPolyline ClosedPoly(params Point2D[] pts)
        {
            var pl = new CadPolyline { IsClosed = true };
            foreach (var p in pts)
                pl.Vertices.Add(new PolylineVertex(p));
            pl.InvalidateCache();
            return pl;
        }

        private static List<CadEntity> Single(CadEntity e) => new List<CadEntity> { e };

        private static List<CadEntity> RegularPolygon(int sides, double startAngleDeg = 90.0)
        {
            var pl = new CadPolyline { IsClosed = true };
            for (int i = 0; i < sides; i++)
            {
                double ang = (startAngleDeg + 360.0 * i / sides) * Math.PI / 180.0;
                pl.Vertices.Add(new PolylineVertex(new Point2D(Math.Cos(ang), Math.Sin(ang))));
            }
            pl.InvalidateCache();
            return Single(pl);
        }

        private static List<CadEntity> StarPolygon(int points, double innerRatio, double startAngleDeg = 90.0)
        {
            var pl = new CadPolyline { IsClosed = true };
            int total = points * 2;
            for (int i = 0; i < total; i++)
            {
                double r = (i % 2 == 0) ? 1.0 : innerRatio;
                double ang = (startAngleDeg + 360.0 * i / total) * Math.PI / 180.0;
                pl.Vertices.Add(new PolylineVertex(new Point2D(r * Math.Cos(ang), r * Math.Sin(ang))));
            }
            pl.InvalidateCache();
            return Single(pl);
        }

        private static List<CadEntity> GearShape(int teeth, double rRoot, double rTip, double holeRadius)
        {
            double step = 360.0 / teeth;
            var pl = new CadPolyline { IsClosed = true };
            for (int i = 0; i < teeth; i++)
            {
                double bAng = i * step;
                pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, rRoot, bAng)));
                pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, rRoot, bAng + step * 0.22)));
                pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, rTip, bAng + step * 0.34)));
                pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, rTip, bAng + step * 0.66)));
                pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, rRoot, bAng + step * 0.78)));
            }
            pl.InvalidateCache();
            return new List<CadEntity> { pl, new CadCircle(Point2D.Zero, holeRadius) };
        }

        private static Path64 CirclePath64(double cx, double cy, double r, int steps = 64)
        {
            var path = new Path64(steps);
            for (int i = 0; i < steps; i++)
            {
                double a = 2.0 * Math.PI * i / steps;
                long x = (long)Math.Round((cx + r * Math.Cos(a)) * ClipperScale);
                long y = (long)Math.Round((cy + r * Math.Sin(a)) * ClipperScale);
                path.Add(new Point64(x, y));
            }
            return path;
        }

        private static Path64 PointsToPath64(IEnumerable<Point2D> pts)
        {
            var path = new Path64();
            foreach (var p in pts)
            {
                path.Add(new Point64(
                    (long)Math.Round(p.X * ClipperScale),
                    (long)Math.Round(p.Y * ClipperScale)));
            }
            return path;
        }

        private static List<CadEntity> Paths64ToEntities(Paths64 paths, double simplifyEpsMm = 0.08)
        {
            var list = new List<CadEntity>();
            if (paths == null || paths.Count == 0) return list;

            var cleaned = Clipper.SimplifyPaths(paths, simplifyEpsMm * ClipperScale);
            foreach (var path in cleaned)
            {
                if (path == null || path.Count < 3) continue;
                var pl = new CadPolyline { IsClosed = true };
                for (int i = 0; i < path.Count; i++)
                {
                    Point2D pt = new Point2D(path[i].X / ClipperScale, path[i].Y / ClipperScale);
                    if (pl.Vertices.Count == 0 || pl.Vertices[pl.Vertices.Count - 1].Position.DistanceTo(pt) > 1e-4)
                        pl.Vertices.Add(new PolylineVertex(pt));
                }
                if (pl.Vertices.Count >= 3 && pl.Vertices[0].Position.DistanceTo(pl.Vertices[pl.Vertices.Count - 1].Position) <= 1e-4)
                    pl.Vertices.RemoveAt(pl.Vertices.Count - 1);

                if (pl.Vertices.Count >= 3)
                {
                    pl.InvalidateCache();
                    list.Add(pl);
                }
            }
            return list;
        }

        private static void AddEmojiIfAvailable(
            List<ShapePresetDefinition> target,
            HashSet<int> usedCodepoints,
            int codepoint,
            string turkishName,
            string category,
            string extraKeywords)
        {
            if (!usedCodepoints.Add(codepoint))
                return;

            if (!EmojiGlyphContourProvider.TryGetRawGlyphGeometry(codepoint, out var geo))
                return;

            var b = geo.Bounds;
            double ratio = b.Height > 1e-4 ? Math.Max(0.25, Math.Min(4.0, b.Width / b.Height)) : 1.0;
            double defW = ratio >= 1.0 ? 100.0 : Math.Round(100.0 * ratio, 1);
            double defH = ratio >= 1.0 ? Math.Round(100.0 / ratio, 1) : 100.0;

            string emojiChar = string.Empty;
            try { emojiChar = char.ConvertFromUtf32(codepoint); } catch { }

            string displayName = string.IsNullOrEmpty(emojiChar)
                ? turkishName
                : (emojiChar + " " + turkishName);

            int cpCapture = codepoint;
            target.Add(new ShapePresetDefinition(
                "emj_" + codepoint.ToString("X5", CultureInfo.InvariantCulture),
                displayName,
                category,
                "emoji " + emojiChar + " " + turkishName + " " + (extraKeywords ?? string.Empty),
                defW,
                defH,
                (w, h) => EmojiGlyphContourProvider.BuildCadEntitiesFromCodepoint(cpCapture),
                emojiCodepoint: cpCapture));
        }

        private static List<ShapePresetDefinition> BuildCatalog()
        {
            const string CatSym  = "CAD: Sembol & Dekoratif";
            const string CatPoly = "CAD: Temel & Çokgenler";
            const string CatProf = "CAD: Profiller & Flanşlar";
            const string CatArr  = "CAD: Oklar & İşaretler";
            const string CatNat  = "CAD: Doğa & Kemerler";

            const string CatEmjFace   = "Emoji: Yüzler & İfadeler";
            const string CatEmjHand   = "Emoji: Eller, Kalp & İnsan";
            const string CatEmjAnimal = "Emoji: Hayvanlar";
            const string CatEmjNature = "Emoji: Bitki, Hava & Gökyüzü";
            const string CatEmjFood   = "Emoji: Yiyecek & İçecek";
            const string CatEmjTravel = "Emoji: Araçlar & Mekan";
            const string CatEmjObject = "Emoji: Eşya, Müzik, Spor & Burç";

            var list = new List<ShapePresetDefinition>(430)
            {
                // ==================== 1. CAD: SEMBOL & DEKORATİF (16) ====================
                new ShapePresetDefinition("heart_classic", "Klasik Kalp", CatSym, "kalp heart sevgi", 100, 92, (w, h) =>
                {
                    var pl = new CadPolyline { IsClosed = true };
                    const int n = 88;
                    for (int i = 0; i < n; i++)
                    {
                        double t = 2.0 * Math.PI * i / n;
                        double s = Math.Sin(t);
                        double x = 16.0 * s * s * s;
                        double y = 13.0 * Math.Cos(t) - 5.0 * Math.Cos(2 * t) - 2.0 * Math.Cos(3 * t) - Math.Cos(4 * t);
                        pl.Vertices.Add(new PolylineVertex(new Point2D(x, y)));
                    }
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("heart_plump", "Dolgun Kalp", CatSym, "kalp heart dolgun", 100, 95, (w, h) =>
                {
                    Point2D topCusp = new Point2D(0.0, 0.35);
                    Point2D leftTan = new Point2D(-0.88, -0.10);
                    Point2D botTip = new Point2D(0.0, -1.05);
                    Point2D rightTan = new Point2D(0.88, -0.10);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(topCusp, BulgeViaMid(topCusp, new Point2D(-0.55, 0.92), leftTan)));
                    pl.Vertices.Add(new PolylineVertex(leftTan, 0.0));
                    pl.Vertices.Add(new PolylineVertex(botTip, 0.0));
                    pl.Vertices.Add(new PolylineVertex(rightTan, BulgeViaMid(rightTan, new Point2D(0.55, 0.92), topCusp)));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("star_4", "4 Köşeli Pusula Yıldızı", CatSym, "yildiz star 4 pusula", 100, 100,
                    (w, h) => StarPolygon(4, 0.28)),
                new ShapePresetDefinition("star_5", "5 Köşeli Yıldız", CatSym, "yildiz star bes 5", 100, 95,
                    (w, h) => StarPolygon(5, 0.381966)),
                new ShapePresetDefinition("star_6", "6 Köşeli Yıldız", CatSym, "yildiz star alti 6", 100, 100,
                    (w, h) => StarPolygon(6, 0.577350)),
                new ShapePresetDefinition("star_7", "7 Köşeli Yıldız", CatSym, "yildiz star yedi 7", 100, 98,
                    (w, h) => StarPolygon(7, 0.50)),
                new ShapePresetDefinition("star_8", "8 Köşeli Selçuklu Yıldızı", CatSym, "yildiz star sekiz 8 selcuklu", 100, 100,
                    (w, h) => StarPolygon(8, 0.707107)),
                new ShapePresetDefinition("star_10", "10 Köşeli Yıldız", CatSym, "yildiz star on 10", 100, 100,
                    (w, h) => StarPolygon(10, 0.55)),
                new ShapePresetDefinition("star_12", "12 Köşeli Güneş Yıldızı", CatSym, "yildiz gunes 12", 100, 100,
                    (w, h) => StarPolygon(12, 0.60)),
                new ShapePresetDefinition("star_16", "16 Köşeli Işıltı Yıldızı", CatSym, "yildiz gunes 16", 100, 100,
                    (w, h) => StarPolygon(16, 0.68)),

                new ShapePresetDefinition("crescent", "Hilal (Ay)", CatSym, "hilal ay moon crescent", 85, 100, (w, h) =>
                {
                    double tipAng = 55.0 * Math.PI / 180.0;
                    Point2D pTop = new Point2D(Math.Cos(tipAng), Math.Sin(tipAng));
                    Point2D pBot = new Point2D(Math.Cos(tipAng), -Math.Sin(tipAng));
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(pTop, BulgeViaMid(pTop, new Point2D(-1.0, 0.0), pBot)));
                    pl.Vertices.Add(new PolylineVertex(pBot, BulgeViaMid(pBot, new Point2D(-0.34, 0.0), pTop)));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("moon_star", "Ay-Yıldız", CatSym, "ay yildiz hilal bayrak", 125, 100, (w, h) =>
                {
                    var res = new List<CadEntity>();
                    double tipAng = 52.0 * Math.PI / 180.0;
                    Point2D pTop = new Point2D(Math.Cos(tipAng), Math.Sin(tipAng));
                    Point2D pBot = new Point2D(Math.Cos(tipAng), -Math.Sin(tipAng));
                    var moon = new CadPolyline { IsClosed = true };
                    moon.Vertices.Add(new PolylineVertex(pTop, BulgeViaMid(pTop, new Point2D(-1.0, 0.0), pBot)));
                    moon.Vertices.Add(new PolylineVertex(pBot, BulgeViaMid(pBot, new Point2D(-0.38, 0.0), pTop)));
                    moon.InvalidateCache();
                    res.Add(moon);

                    var star = (CadPolyline)StarPolygon(5, 0.381966, 18.0)[0];
                    for (int i = 0; i < star.Vertices.Count; i++)
                    {
                        Point2D p = star.Vertices[i].Position;
                        star.Vertices[i] = new PolylineVertex(new Point2D(0.92 + p.X * 0.42, p.Y * 0.42));
                    }
                    star.InvalidateCache();
                    res.Add(star);
                    return res;
                }),

                new ShapePresetDefinition("teardrop", "Su Damlası", CatSym, "damla su drop teardrop", 72, 100, (w, h) =>
                {
                    double a = 30.0 * Math.PI / 180.0;
                    Point2D pRight = new Point2D(Math.Cos(a), Math.Sin(a));
                    Point2D pLeft = new Point2D(-Math.Cos(a), Math.Sin(a));
                    Point2D apex = new Point2D(0.0, 1.0 / Math.Sin(a));
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(apex, 0.0));
                    pl.Vertices.Add(new PolylineVertex(pLeft, BulgeViaMid(pLeft, new Point2D(0.0, -1.0), pRight)));
                    pl.Vertices.Add(new PolylineVertex(pRight, 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("diamond_sparkle", "İç Bükey Parlak Yıldız (Karo)", CatSym, "karo elmas parlak sparkle 4", 100, 100, (w, h) =>
                {
                    Point2D n = new Point2D(0, 1), wPt = new Point2D(-1, 0), s = new Point2D(0, -1), e = new Point2D(1, 0);
                    double c = 0.28;
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(n, BulgeViaMid(n, new Point2D(-c, c), wPt)));
                    pl.Vertices.Add(new PolylineVertex(wPt, BulgeViaMid(wPt, new Point2D(-c, -c), s)));
                    pl.Vertices.Add(new PolylineVertex(s, BulgeViaMid(s, new Point2D(c, -c), e)));
                    pl.Vertices.Add(new PolylineVertex(e, BulgeViaMid(e, new Point2D(c, c), n)));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("diamond_gem", "Pırlanta / Elmas Kesim", CatSym, "pirlanta elmas gem diamond", 110, 90,
                    (w, h) => Single(ClosedPoly(
                        new Point2D(-32, 45), new Point2D(32, 45),
                        new Point2D(55, 18), new Point2D(0, -45),
                        new Point2D(-55, 18)))),

                new ShapePresetDefinition("clover_4", "4 Yapraklı Yonca", CatSym, "yonca clover sans", 100, 100, (w, h) =>
                {
                    var lobes = new Paths64
                    {
                        CirclePath64(-42, 42, 48), CirclePath64(42, 42, 48),
                        CirclePath64(-42, -42, 48), CirclePath64(42, -42, 48)
                    };
                    return Paths64ToEntities(Clipper.Union(lobes, FillRule.NonZero), 0.12);
                }),

                new ShapePresetDefinition("infinity", "Sonsuzluk Sembolü", CatSym, "sonsuzluk infinity sekiz", 140, 70, (w, h) =>
                {
                    var outer = Clipper.Union(new Paths64 { CirclePath64(-42, 0, 50, 72), CirclePath64(42, 0, 50, 72) }, FillRule.NonZero);
                    var holes = new Paths64 { CirclePath64(-45, 0, 26, 56), CirclePath64(45, 0, 26, 56) };
                    return Paths64ToEntities(Clipper.Difference(outer, holes, FillRule.NonZero), 0.10);
                }),

                // ==================== 2. CAD: TEMEL & ÇOKGENLER (18) ====================
                new ShapePresetDefinition("tri_equilateral", "Eşkenar Üçgen", CatPoly, "ucgen eskenar triangle 3", 100, 86.6,
                    (w, h) => RegularPolygon(3, 90.0)),
                new ShapePresetDefinition("tri_right", "Dik Üçgen", CatPoly, "dik ucgen right triangle", 100, 100,
                    (w, h) => Single(ClosedPoly(new Point2D(0, 0), new Point2D(w, 0), new Point2D(0, h)))),
                new ShapePresetDefinition("trapezoid_iso", "İkizkenar Yamuk", CatPoly, "yamuk trapezoid", 120, 80,
                    (w, h) => Single(ClosedPoly(new Point2D(-w * 0.5, -h * 0.5), new Point2D(w * 0.5, -h * 0.5), new Point2D(w * 0.28, h * 0.5), new Point2D(-w * 0.28, h * 0.5)))),
                new ShapePresetDefinition("trapezoid_right", "Dik Yamuk", CatPoly, "dik yamuk", 120, 80,
                    (w, h) => Single(ClosedPoly(new Point2D(0, 0), new Point2D(w, 0), new Point2D(w * 0.65, h), new Point2D(0, h)))),
                new ShapePresetDefinition("parallelogram", "Paralelkenar", CatPoly, "paralelkenar", 130, 80, (w, h) =>
                {
                    double skew = w * 0.22;
                    return Single(ClosedPoly(new Point2D(-w * 0.5, -h * 0.5), new Point2D(w * 0.5 - skew, -h * 0.5), new Point2D(w * 0.5, h * 0.5), new Point2D(-w * 0.5 + skew, h * 0.5)));
                }),
                new ShapePresetDefinition("rhombus", "Eşkenar Dörtgen (Baklava)", CatPoly, "baklava eskenar dortgen rhombus", 80, 120,
                    (w, h) => Single(ClosedPoly(new Point2D(0, h * 0.5), new Point2D(-w * 0.5, 0), new Point2D(0, -h * 0.5), new Point2D(w * 0.5, 0)))),
                new ShapePresetDefinition("kite", "Deltoid (Uçurtma)", CatPoly, "deltoid ucurtma kite", 85, 120,
                    (w, h) => Single(ClosedPoly(new Point2D(0, 60), new Point2D(-42, 18), new Point2D(0, -60), new Point2D(42, 18)))),
                new ShapePresetDefinition("pentagon", "Düzgün Beşgen", CatPoly, "besgen pentagon 5", 100, 95.1, (w, h) => RegularPolygon(5, 90.0)),
                new ShapePresetDefinition("hexagon", "Düzgün Altıgen (Somun)", CatPoly, "altigen hexagon 6 somun", 100, 86.6, (w, h) => RegularPolygon(6, 0.0)),
                new ShapePresetDefinition("heptagon", "Düzgün Yedigen", CatPoly, "yedigen heptagon 7", 100, 97.5, (w, h) => RegularPolygon(7, 90.0)),
                new ShapePresetDefinition("octagon", "Düzgün Sekizgen", CatPoly, "sekizgen octagon 8", 100, 100, (w, h) => RegularPolygon(8, 22.5)),
                new ShapePresetDefinition("nonagon", "Düzgün Dokuzgen", CatPoly, "dokuzgen nonagon 9", 100, 98.5, (w, h) => RegularPolygon(9, 90.0)),
                new ShapePresetDefinition("decagon", "Düzgün Ongen", CatPoly, "ongen decagon 10", 100, 100, (w, h) => RegularPolygon(10, 18.0)),
                new ShapePresetDefinition("dodecagon", "Düzgün Onikigen", CatPoly, "onikigen dodecagon 12", 100, 100, (w, h) => RegularPolygon(12, 15.0)),

                new ShapePresetDefinition("rounded_rect", "Yuvarlatılmış Dikdörtgen", CatPoly, "yuvarlatilmis kare dikdortgen r kose", 120, 80, (w, h) =>
                {
                    double r = Math.Min(w, h) * 0.22;
                    double b = Math.Tan(Math.PI / 8.0);
                    double hx = w * 0.5, hy = h * 0.5;
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-hx + r, -hy), 0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(hx - r, -hy), b));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(hx, -hy + r), 0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(hx, hy - r), b));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(hx - r, hy), 0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-hx + r, hy), b));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-hx, hy - r), 0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-hx, -hy + r), b));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("chamfer_rect", "Pah Kırılmış Dikdörtgen (Chamfer)", CatPoly, "pah chamfer dikdortgen kose", 120, 80, (w, h) =>
                {
                    double c = Math.Min(w, h) * 0.20;
                    double hx = w * 0.5, hy = h * 0.5;
                    return Single(ClosedPoly(
                        new Point2D(-hx + c, -hy), new Point2D(hx - c, -hy),
                        new Point2D(hx, -hy + c), new Point2D(hx, hy - c),
                        new Point2D(hx - c, hy), new Point2D(-hx + c, hy),
                        new Point2D(-hx, hy - c), new Point2D(-hx, -hy + c)));
                }),

                new ShapePresetDefinition("semicircle", "Yarım Daire", CatPoly, "yarim daire kubbe semicircle", 120, 60, (w, h) =>
                {
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(new Point2D(50, 0), 1.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-50, 0), 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("ring_washer", "Halka / Pul (İç-Dış Çember)", CatPoly, "halka pul rondela ring washer", 100, 100,
                    (w, h) => new List<CadEntity> { new CadCircle(Point2D.Zero, 50.0), new CadCircle(Point2D.Zero, 26.0) }),

                // ==================== 3. CAD: PROFİLLER & FLANŞLAR (17) ====================
                new ShapePresetDefinition("slot_straight", "Düz Kapsül Slot (Obround)", CatProf, "slot kapsul obround delik oval", 120, 50, (w, h) =>
                {
                    if (w >= h)
                    {
                        double r = h * 0.5, dx = Math.Max(0.01, w * 0.5 - r);
                        var pl = new CadPolyline { IsClosed = true };
                        pl.Vertices.Add(new PolylineVertex(new Point2D(-dx, -r), 0.0));
                        pl.Vertices.Add(new PolylineVertex(new Point2D(dx, -r), 1.0));
                        pl.Vertices.Add(new PolylineVertex(new Point2D(dx, r), 0.0));
                        pl.Vertices.Add(new PolylineVertex(new Point2D(-dx, r), 1.0));
                        pl.InvalidateCache();
                        return Single(pl);
                    }
                    else
                    {
                        double r = w * 0.5, dy = Math.Max(0.01, h * 0.5 - r);
                        var pl = new CadPolyline { IsClosed = true };
                        pl.Vertices.Add(new PolylineVertex(new Point2D(r, -dy), 0.0));
                        pl.Vertices.Add(new PolylineVertex(new Point2D(r, dy), 1.0));
                        pl.Vertices.Add(new PolylineVertex(new Point2D(-r, dy), 0.0));
                        pl.Vertices.Add(new PolylineVertex(new Point2D(-r, -dy), 1.0));
                        pl.InvalidateCache();
                        return Single(pl);
                    }
                }),

                new ShapePresetDefinition("slot_curved", "Kavisli Slot (Yay Kanal)", CatProf, "kavisli yay slot kanal arc", 120, 70, (w, h) =>
                {
                    double rMid = 100.0, halfT = 18.0, rIn = rMid - halfT, rOut = rMid + halfT, a1 = 40.0, a2 = 140.0;
                    Point2D pIn1 = Point2D.Polar(Point2D.Zero, rIn, a1), pOut1 = Point2D.Polar(Point2D.Zero, rOut, a1);
                    Point2D pOut2 = Point2D.Polar(Point2D.Zero, rOut, a2), pIn2 = Point2D.Polar(Point2D.Zero, rIn, a2);
                    Point2D cap1Mid = Point2D.Polar(Point2D.Midpoint(pIn1, pOut1), halfT, a1 - 90.0);
                    Point2D cap2Mid = Point2D.Polar(Point2D.Midpoint(pIn2, pOut2), halfT, a2 + 90.0);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(pIn1, BulgeViaMid(pIn1, cap1Mid, pOut1)));
                    pl.Vertices.Add(new PolylineVertex(pOut1, BulgeViaMid(pOut1, Point2D.Polar(Point2D.Zero, rOut, 90.0), pOut2)));
                    pl.Vertices.Add(new PolylineVertex(pOut2, BulgeViaMid(pOut2, cap2Mid, pIn2)));
                    pl.Vertices.Add(new PolylineVertex(pIn2, BulgeViaMid(pIn2, Point2D.Polar(Point2D.Zero, rIn, 90.0), pIn1)));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("keyhole", "Anahtar Deliği", CatProf, "anahtar deligi kilit keyhole", 65, 100, (w, h) =>
                {
                    var paths = new Paths64
                    {
                        CirclePath64(0, 22, 32, 64),
                        CirclePath64(0, -32, 16, 48),
                        PointsToPath64(new[] { new Point2D(-16, -32), new Point2D(16, -32), new Point2D(16, 20), new Point2D(-16, 20) })
                    };
                    return Paths64ToEntities(Clipper.Union(paths, FillRule.NonZero), 0.08);
                }),

                new ShapePresetDefinition("d_hole", "D-Deliği (Mil Yuvası)", CatProf, "d delik mil yuvasi d-hole", 85, 100, (w, h) =>
                {
                    double ang = 52.0;
                    Point2D pTop = Point2D.Polar(Point2D.Zero, 50.0, ang), pBot = Point2D.Polar(Point2D.Zero, 50.0, -ang);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(pTop, BulgeViaMid(pTop, new Point2D(-50.0, 0.0), pBot)));
                    pl.Vertices.Add(new PolylineVertex(pBot, 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("double_d_hole", "Çift D-Deliği", CatProf, "cift d delik mil", 76, 100, (w, h) =>
                {
                    double ang = 40.0;
                    Point2D tr = Point2D.Polar(Point2D.Zero, 50.0, ang), tl = Point2D.Polar(Point2D.Zero, 50.0, 180.0 - ang);
                    Point2D bl = Point2D.Polar(Point2D.Zero, 50.0, 180.0 + ang), br = Point2D.Polar(Point2D.Zero, 50.0, -ang);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(tr, BulgeViaMid(tr, new Point2D(0, 50), tl)));
                    pl.Vertices.Add(new PolylineVertex(tl, 0.0));
                    pl.Vertices.Add(new PolylineVertex(bl, BulgeViaMid(bl, new Point2D(0, -50), br)));
                    pl.Vertices.Add(new PolylineVertex(br, 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("cross_plus", "Artı / Haç Profil", CatProf, "arti hac plus cross", 100, 100, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, tx = w * 0.18, ty = h * 0.18;
                    return Single(ClosedPoly(
                        new Point2D(-tx, -hy), new Point2D(tx, -hy), new Point2D(tx, -ty), new Point2D(hx, -ty),
                        new Point2D(hx, ty), new Point2D(tx, ty), new Point2D(tx, hy), new Point2D(-tx, hy),
                        new Point2D(-tx, ty), new Point2D(-hx, ty), new Point2D(-hx, -ty), new Point2D(-tx, -ty)));
                }),

                new ShapePresetDefinition("profile_l", "L-Profil (Köşebent)", CatProf, "l profil kosebent", 100, 100, (w, h) =>
                {
                    double t = Math.Min(w, h) * 0.22;
                    return Single(ClosedPoly(new Point2D(0, 0), new Point2D(w, 0), new Point2D(w, t), new Point2D(t, t), new Point2D(t, h), new Point2D(0, h)));
                }),

                new ShapePresetDefinition("profile_t", "T-Profil", CatProf, "t profil kanal", 100, 100, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, tw = w * 0.24, tf = h * 0.24;
                    return Single(ClosedPoly(
                        new Point2D(-tw * 0.5, -hy), new Point2D(tw * 0.5, -hy),
                        new Point2D(tw * 0.5, hy - tf), new Point2D(hx, hy - tf),
                        new Point2D(hx, hy), new Point2D(-hx, hy),
                        new Point2D(-hx, hy - tf), new Point2D(-tw * 0.5, hy - tf)));
                }),

                new ShapePresetDefinition("profile_u", "U-Profil (Kanal)", CatProf, "u profil kanal", 100, 80, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, t = Math.Min(w, h) * 0.22;
                    return Single(ClosedPoly(
                        new Point2D(-hx, -hy), new Point2D(hx, -hy), new Point2D(hx, hy), new Point2D(hx - t, hy),
                        new Point2D(hx - t, -hy + t), new Point2D(-hx + t, -hy + t), new Point2D(-hx + t, hy), new Point2D(-hx, hy)));
                }),

                new ShapePresetDefinition("profile_i", "I / H-Profil", CatProf, "i h profil kiris", 90, 110, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, tw = w * 0.22, tf = h * 0.18;
                    return Single(ClosedPoly(
                        new Point2D(-hx, -hy), new Point2D(hx, -hy), new Point2D(hx, -hy + tf), new Point2D(tw * 0.5, -hy + tf),
                        new Point2D(tw * 0.5, hy - tf), new Point2D(hx, hy - tf), new Point2D(hx, hy), new Point2D(-hx, hy),
                        new Point2D(-hx, hy - tf), new Point2D(-tw * 0.5, hy - tf), new Point2D(-tw * 0.5, -hy + tf), new Point2D(-hx, -hy + tf)));
                }),

                new ShapePresetDefinition("profile_z", "Z-Profil", CatProf, "z profil sac", 100, 100, (w, h) =>
                {
                    double t = 18.0;
                    return Single(ClosedPoly(
                        new Point2D(-50, 50), new Point2D(9, 50), new Point2D(9, -50 + t),
                        new Point2D(50, -50 + t), new Point2D(50, -50), new Point2D(-9, -50),
                        new Point2D(-9, 50 - t), new Point2D(-50, 50 - t)));
                }),

                new ShapePresetDefinition("flange_square_4", "4 Delikli Kare Flanş", CatProf, "kare flans plaka delikli civata", 120, 120, (w, h) =>
                {
                    var res = new List<CadEntity>();
                    double minDim = Math.Min(w, h), cr = minDim * 0.15, b = Math.Tan(Math.PI / 8.0), hx = w * 0.5, hy = h * 0.5;
                    var outer = new CadPolyline { IsClosed = true };
                    outer.Vertices.Add(new PolylineVertex(new Point2D(-hx + cr, -hy), 0));
                    outer.Vertices.Add(new PolylineVertex(new Point2D(hx - cr, -hy), b));
                    outer.Vertices.Add(new PolylineVertex(new Point2D(hx, -hy + cr), 0));
                    outer.Vertices.Add(new PolylineVertex(new Point2D(hx, hy - cr), b));
                    outer.Vertices.Add(new PolylineVertex(new Point2D(hx - cr, hy), 0));
                    outer.Vertices.Add(new PolylineVertex(new Point2D(-hx + cr, hy), b));
                    outer.Vertices.Add(new PolylineVertex(new Point2D(-hx, hy - cr), 0));
                    outer.Vertices.Add(new PolylineVertex(new Point2D(-hx, -hy + cr), b));
                    outer.InvalidateCache();
                    res.Add(outer);
                    res.Add(new CadCircle(Point2D.Zero, minDim * 0.22));
                    double bx = hx - minDim * 0.16, by = hy - minDim * 0.16, boltR = minDim * 0.055;
                    res.Add(new CadCircle(new Point2D(-bx, -by), boltR));
                    res.Add(new CadCircle(new Point2D(bx, -by), boltR));
                    res.Add(new CadCircle(new Point2D(bx, by), boltR));
                    res.Add(new CadCircle(new Point2D(-bx, by), boltR));
                    return res;
                }),

                new ShapePresetDefinition("flange_round_6", "6 Delikli Dairesel Flanş", CatProf, "daire flans 6 delikli", 120, 120, (w, h) =>
                {
                    var res = new List<CadEntity> { new CadCircle(Point2D.Zero, 60.0), new CadCircle(Point2D.Zero, 26.0) };
                    for (int i = 0; i < 6; i++) res.Add(new CadCircle(Point2D.Polar(Point2D.Zero, 44.0, 60.0 * i), 6.0));
                    return res;
                }),

                new ShapePresetDefinition("flange_round_8", "8 Delikli Ağır Flanş", CatProf, "daire flans 8 delikli", 140, 140, (w, h) =>
                {
                    var res = new List<CadEntity> { new CadCircle(Point2D.Zero, 70.0), new CadCircle(Point2D.Zero, 34.0) };
                    for (int i = 0; i < 8; i++) res.Add(new CadCircle(Point2D.Polar(Point2D.Zero, 53.0, 45.0 * i), 6.5));
                    return res;
                }),

                new ShapePresetDefinition("flange_oval_2", "2 Kulaklı Oval Flanş", CatProf, "oval flans 2 kulakli egzoz", 140, 86, (w, h) =>
                {
                    var body = new Paths64
                    {
                        CirclePath64(0, 0, 42, 64),
                        CirclePath64(-46, 0, 20, 48),
                        CirclePath64(46, 0, 20, 48),
                        PointsToPath64(new[] { new Point2D(-46, -20), new Point2D(46, -20), new Point2D(46, 20), new Point2D(-46, 20) })
                    };
                    var res = Paths64ToEntities(Clipper.Union(body, FillRule.NonZero), 0.10);
                    res.Add(new CadCircle(Point2D.Zero, 22.0));
                    res.Add(new CadCircle(new Point2D(-46, 0), 7.5));
                    res.Add(new CadCircle(new Point2D(46, 0), 7.5));
                    return res;
                }),

                new ShapePresetDefinition("gear_8", "8 Dişli Pinyon Çark", CatProf, "disli cark pinyon gear 8", 90, 90,
                    (w, h) => GearShape(8, 32.0, 45.0, 13.0)),
                new ShapePresetDefinition("gear_12", "12 Dişli Çark", CatProf, "disli cark gear 12", 110, 110,
                    (w, h) => GearShape(12, 40.0, 52.0, 16.0)),
                new ShapePresetDefinition("gear_18", "18 Dişli Hassas Çark", CatProf, "disli cark gear 18", 130, 130,
                    (w, h) => GearShape(18, 48.0, 58.0, 18.0)),

                // ==================== 4. CAD: OKLAR & İŞARETLER (12) ====================
                new ShapePresetDefinition("arrow_right", "Sağ Ok", CatArr, "ok sag arrow yon", 120, 70, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sy = h * 0.22, headX = w * 0.08;
                    return Single(ClosedPoly(new Point2D(-hx, -sy), new Point2D(headX, -sy), new Point2D(headX, -hy), new Point2D(hx, 0), new Point2D(headX, hy), new Point2D(headX, sy), new Point2D(-hx, sy)));
                }),
                new ShapePresetDefinition("arrow_left", "Sol Ok", CatArr, "ok sol arrow yon", 120, 70, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sy = h * 0.22, headX = -w * 0.08;
                    return Single(ClosedPoly(new Point2D(hx, -sy), new Point2D(headX, -sy), new Point2D(headX, -hy), new Point2D(-hx, 0), new Point2D(headX, hy), new Point2D(headX, sy), new Point2D(hx, sy)));
                }),
                new ShapePresetDefinition("arrow_up", "Yukarı Ok", CatArr, "ok yukari kuzey arrow", 70, 120, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sx = w * 0.22, headY = h * 0.08;
                    return Single(ClosedPoly(new Point2D(-sx, -hy), new Point2D(sx, -hy), new Point2D(sx, headY), new Point2D(hx, headY), new Point2D(0, hy), new Point2D(-hx, headY), new Point2D(-sx, headY)));
                }),
                new ShapePresetDefinition("arrow_down", "Aşağı Ok", CatArr, "ok asagi guney arrow", 70, 120, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sx = w * 0.22, headY = -h * 0.08;
                    return Single(ClosedPoly(new Point2D(-sx, hy), new Point2D(sx, hy), new Point2D(sx, headY), new Point2D(hx, headY), new Point2D(0, -hy), new Point2D(-hx, headY), new Point2D(-sx, headY)));
                }),
                new ShapePresetDefinition("arrow_double", "Çift Yönlü Ok", CatArr, "cift ok iki yonlu", 140, 65, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sy = h * 0.20, neck = w * 0.24;
                    return Single(ClosedPoly(new Point2D(-hx, 0), new Point2D(-neck, -hy), new Point2D(-neck, -sy), new Point2D(neck, -sy), new Point2D(neck, -hy), new Point2D(hx, 0), new Point2D(neck, hy), new Point2D(neck, sy), new Point2D(-neck, sy), new Point2D(-neck, hy)));
                }),
                new ShapePresetDefinition("arrow_quad", "4 Yönlü Taşıma Oku", CatArr, "4 yon ok arti", 110, 110, (w, h) =>
                {
                    var hBar = PointsToPath64(new[] { new Point2D(-55, 0), new Point2D(-32, -20), new Point2D(-32, -8), new Point2D(32, -8), new Point2D(32, -20), new Point2D(55, 0), new Point2D(32, 20), new Point2D(32, 8), new Point2D(-32, 8), new Point2D(-32, 20) });
                    var vBar = PointsToPath64(new[] { new Point2D(0, -55), new Point2D(20, -32), new Point2D(8, -32), new Point2D(8, 32), new Point2D(20, 32), new Point2D(0, 55), new Point2D(-20, 32), new Point2D(-8, 32), new Point2D(-8, -32), new Point2D(-20, -32) });
                    return Paths64ToEntities(Clipper.Union(new Paths64 { hBar, vBar }, FillRule.NonZero), 0.08);
                }),
                new ShapePresetDefinition("chevron_right", "Çavuş / Chevron Ok", CatArr, "chevron cavus ok serit", 90, 100, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, t = w * 0.45;
                    return Single(ClosedPoly(new Point2D(-hx, -hy), new Point2D(-hx + t, -hy), new Point2D(hx, 0), new Point2D(-hx + t, hy), new Point2D(-hx, hy), new Point2D(hx - t, 0)));
                }),
                new ShapePresetDefinition("pin_location", "Konum İğnesi (Harita Pin)", CatArr, "konum pin harita adres map", 74, 105, (w, h) =>
                {
                    double a = 28.0 * Math.PI / 180.0;
                    Point2D pR = new Point2D(50.0 * Math.Cos(-a), 50.0 * Math.Sin(-a));
                    Point2D pL = new Point2D(-50.0 * Math.Cos(-a), 50.0 * Math.Sin(-a));
                    var outer = new CadPolyline { IsClosed = true };
                    outer.Vertices.Add(new PolylineVertex(new Point2D(0.0, -92.0), 0.0));
                    outer.Vertices.Add(new PolylineVertex(pR, BulgeViaMid(pR, new Point2D(0.0, 50.0), pL)));
                    outer.Vertices.Add(new PolylineVertex(pL, 0.0));
                    outer.InvalidateCache();
                    return new List<CadEntity> { outer, new CadCircle(Point2D.Zero, 21.0) };
                }),
                new ShapePresetDefinition("shield_crest", "Kalkan / Arma", CatArr, "kalkan arma shield logo", 86, 105, (w, h) =>
                {
                    Point2D tl = new Point2D(-43, 50), tc = new Point2D(0, 44), tr = new Point2D(43, 50), mr = new Point2D(43, 6), tip = new Point2D(0, -55), ml = new Point2D(-43, 6);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(tl, BulgeViaMid(tl, new Point2D(-22, 45), tc)));
                    pl.Vertices.Add(new PolylineVertex(tc, BulgeViaMid(tc, new Point2D(22, 45), tr)));
                    pl.Vertices.Add(new PolylineVertex(tr, 0.0));
                    pl.Vertices.Add(new PolylineVertex(mr, BulgeViaMid(mr, new Point2D(30, -30), tip)));
                    pl.Vertices.Add(new PolylineVertex(tip, BulgeViaMid(tip, new Point2D(-30, -30), ml)));
                    pl.Vertices.Add(new PolylineVertex(ml, 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),
                new ShapePresetDefinition("tag_label", "Delikli Etiket Künyesi", CatArr, "etiket kunye fiyat tag", 130, 70, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, nose = Math.Min(w * 0.30, hy);
                    var body = ClosedPoly(new Point2D(-hx, -hy), new Point2D(hx - nose, -hy), new Point2D(hx, 0), new Point2D(hx - nose, hy), new Point2D(-hx, hy));
                    return new List<CadEntity> { body, new CadCircle(new Point2D(hx - nose * 0.72, 0), Math.Min(w, h) * 0.09) };
                }),
                new ShapePresetDefinition("speech_bubble", "Konuşma Balonu", CatArr, "konusma balon mesaj sohbet", 120, 95, (w, h) =>
                {
                    var pl = ClosedPoly(
                        new Point2D(-55, -20), new Point2D(-28, -20), new Point2D(-38, -46),
                        new Point2D(-8, -20), new Point2D(55, -20), new Point2D(55, 44), new Point2D(-55, 44));
                    return Single(pl);
                }),
                new ShapePresetDefinition("banner_flag", "Kırlangıç Flama / Bayrak", CatArr, "flama bayrak banner", 75, 115,
                    (w, h) => Single(ClosedPoly(new Point2D(-38, 56), new Point2D(38, 56), new Point2D(38, -56), new Point2D(0, -26), new Point2D(-38, -56)))),

                // ==================== 5. CAD: DOĞA, MOTİF & KEMERLER (13) ====================
                new ShapePresetDefinition("leaf_pointed", "Sivri Yaprak (Badem)", CatNat, "yaprak badem goz leaf", 60, 110, (w, h) =>
                {
                    Point2D bot = new Point2D(0, -55), top = new Point2D(0, 55);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(bot, BulgeViaMid(bot, new Point2D(30, 0), top)));
                    pl.Vertices.Add(new PolylineVertex(top, BulgeViaMid(top, new Point2D(-30, 0), bot)));
                    pl.InvalidateCache();
                    return Single(pl);
                }),
                new ShapePresetDefinition("leaf_maple", "Çınar Yaprağı", CatNat, "cinar akcaagac yaprak sonbahar", 105, 110, (w, h) =>
                {
                    var rightPts = new[]
                    {
                        new Point2D(0, 55), new Point2D(10, 34), new Point2D(24, 42), new Point2D(18, 18),
                        new Point2D(46, 26), new Point2D(38, 6), new Point2D(52, 2), new Point2D(30, -14),
                        new Point2D(36, -28), new Point2D(12, -24), new Point2D(4, -32), new Point2D(4, -55)
                    };
                    var all = new List<Point2D>(rightPts);
                    for (int i = rightPts.Length - 1; i >= 1; i--) all.Add(new Point2D(-rightPts[i].X, rightPts[i].Y));
                    return Single(ClosedPoly(all.ToArray()));
                }),
                new ShapePresetDefinition("flower_5", "5 Yapraklı Papatya", CatNat, "cicek papatya 5 flower", 100, 100, (w, h) =>
                {
                    var petals = new Paths64();
                    for (int i = 0; i < 5; i++)
                    {
                        Point2D pc = Point2D.Polar(Point2D.Zero, 28.0, 90.0 + 72.0 * i);
                        petals.Add(CirclePath64(pc.X, pc.Y, 24.0, 48));
                    }
                    petals.Add(CirclePath64(0, 0, 22.0, 48));
                    var res = Paths64ToEntities(Clipper.Union(petals, FillRule.NonZero), 0.10);
                    res.Add(new CadCircle(Point2D.Zero, 13.0));
                    return res;
                }),
                new ShapePresetDefinition("flower_8", "8 Yapraklı Rozet Çiçek", CatNat, "cicek rozet 8 motif", 100, 100, (w, h) =>
                {
                    var petals = new Paths64 { CirclePath64(0, 0, 30.0, 48) };
                    for (int i = 0; i < 8; i++)
                    {
                        Point2D pc = Point2D.Polar(Point2D.Zero, 34.0, 45.0 * i);
                        petals.Add(CirclePath64(pc.X, pc.Y, 17.5, 44));
                    }
                    var res = Paths64ToEntities(Clipper.Union(petals, FillRule.NonZero), 0.10);
                    res.Add(new CadCircle(Point2D.Zero, 15.0));
                    return res;
                }),
                new ShapePresetDefinition("tulip", "Lale Motifi", CatNat, "lale cicek turk motif tulip", 78, 110, (w, h) =>
                {
                    Point2D bot = new Point2D(0, -52), rSide = new Point2D(36, -6), rTip = new Point2D(32, 44), rVal = new Point2D(12, 16);
                    Point2D cTip = new Point2D(0, 55), lVal = new Point2D(-12, 16), lTip = new Point2D(-32, 44), lSide = new Point2D(-36, -6);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(bot, BulgeViaMid(bot, new Point2D(28, -36), rSide)));
                    pl.Vertices.Add(new PolylineVertex(rSide, BulgeViaMid(rSide, new Point2D(39, 20), rTip)));
                    pl.Vertices.Add(new PolylineVertex(rTip, BulgeViaMid(rTip, new Point2D(20, 28), rVal)));
                    pl.Vertices.Add(new PolylineVertex(rVal, BulgeViaMid(rVal, new Point2D(9, 36), cTip)));
                    pl.Vertices.Add(new PolylineVertex(cTip, BulgeViaMid(cTip, new Point2D(-9, 36), lVal)));
                    pl.Vertices.Add(new PolylineVertex(lVal, BulgeViaMid(lVal, new Point2D(-20, 28), lTip)));
                    pl.Vertices.Add(new PolylineVertex(lTip, BulgeViaMid(lTip, new Point2D(-39, 20), lSide)));
                    pl.Vertices.Add(new PolylineVertex(lSide, BulgeViaMid(lSide, new Point2D(-28, -36), bot)));
                    pl.InvalidateCache();
                    return Single(pl);
                }),
                new ShapePresetDefinition("cloud", "Bulut", CatNat, "bulut gokyuzu hava cloud", 130, 82, (w, h) =>
                {
                    var puffs = new Paths64
                    {
                        CirclePath64(-36, -8, 24, 48), CirclePath64(-14, 12, 29, 56),
                        CirclePath64(18, 16, 31, 56), CirclePath64(42, -6, 23, 48),
                        PointsToPath64(new[] { new Point2D(-36, -32), new Point2D(42, -32), new Point2D(42, -4), new Point2D(-36, -4) })
                    };
                    return Paths64ToEntities(Clipper.Union(puffs, FillRule.NonZero), 0.12);
                }),
                new ShapePresetDefinition("lightning", "Şimşek / Yıldırım", CatNat, "simsek yildirim enerji elektrik", 72, 120,
                    (w, h) => Single(ClosedPoly(new Point2D(10, 60), new Point2D(-34, 4), new Point2D(-4, 4), new Point2D(-16, -60), new Point2D(34, 2), new Point2D(4, 2)))),
                new ShapePresetDefinition("butterfly", "Kelebek", CatNat, "kelebek kanat doga butterfly", 120, 96, (w, h) =>
                {
                    var parts = new Paths64
                    {
                        CirclePath64(-32, 18, 29, 52), CirclePath64(32, 18, 29, 52),
                        CirclePath64(-24, -22, 21, 48), CirclePath64(24, -22, 21, 48),
                        PointsToPath64(new[] { new Point2D(-6, -38), new Point2D(6, -38), new Point2D(7, 36), new Point2D(-7, 36) })
                    };
                    return Paths64ToEntities(Clipper.Union(parts, FillRule.NonZero), 0.12);
                }),
                new ShapePresetDefinition("arch_round", "Yuvarlak Kemer (Pencere)", CatNat, "kemer pencere kapi arch", 80, 120, (w, h) =>
                {
                    double r = w * 0.5, wallH = Math.Max(h * 0.25, h - r), yBot = -(wallH + r) * 0.5, ySpring = yBot + wallH;
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-r, yBot), 0.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(r, yBot), 0.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(r, ySpring), 1.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-r, ySpring), 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),
                new ShapePresetDefinition("arch_pointed", "Sivri Kemer", CatNat, "sivri kemer osmanli gotik pencere", 84, 125, (w, h) =>
                {
                    Point2D bl = new Point2D(-42, -60), br = new Point2D(42, -60), sr = new Point2D(42, 8), apex = new Point2D(0, 62), sl = new Point2D(-42, 8);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(bl, 0.0));
                    pl.Vertices.Add(new PolylineVertex(br, 0.0));
                    pl.Vertices.Add(new PolylineVertex(sr, BulgeViaMid(sr, new Point2D(28, 40), apex)));
                    pl.Vertices.Add(new PolylineVertex(apex, BulgeViaMid(apex, new Point2D(-28, 40), sl)));
                    pl.Vertices.Add(new PolylineVertex(sl, 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),
                new ShapePresetDefinition("plaque_scallop", "İç Bükey Köşeli Plaka (Çerçeve)", CatNat, "plaka bilet cerceve tabela", 130, 85, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, r = Math.Min(w, h) * 0.18, b = -Math.Tan(Math.PI / 8.0);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-hx + r, -hy), 0.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(hx - r, -hy), b));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(hx, -hy + r), 0.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(hx, hy - r), b));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(hx - r, hy), 0.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-hx + r, hy), b));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-hx, hy - r), 0.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-hx, -hy + r), b));
                    pl.InvalidateCache();
                    return Single(pl);
                }),
                new ShapePresetDefinition("badge_12", "12 Dilimli Rozet / Mühür", CatNat, "rozet muhur arma dilimli", 100, 100, (w, h) =>
                {
                    const int n = 12;
                    var pl = new CadPolyline { IsClosed = true };
                    for (int i = 0; i < n; i++)
                    {
                        double a1 = 360.0 * i / n, a2 = 360.0 * (i + 1) / n, aMid = 0.5 * (a1 + a2);
                        Point2D p1 = Point2D.Polar(Point2D.Zero, 42.0, a1), p2 = Point2D.Polar(Point2D.Zero, 42.0, a2), pm = Point2D.Polar(Point2D.Zero, 50.0, aMid);
                        pl.Vertices.Add(new PolylineVertex(p1, BulgeViaMid(p1, pm, p2)));
                    }
                    pl.InvalidateCache();
                    return Single(pl);
                }),
                new ShapePresetDefinition("maltese_cross", "Malta Yıldızı / Pervane", CatNat, "malta yildiz pervane hac", 100, 100, (w, h) =>
                {
                    var pl = new CadPolyline { IsClosed = true };
                    for (int arm = 0; arm < 4; arm++)
                    {
                        double baseDeg = arm * 90.0;
                        pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, 14.0, baseDeg - 45.0)));
                        pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, 52.0, baseDeg - 24.0)));
                        pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, 38.0, baseDeg)));
                        pl.Vertices.Add(new PolylineVertex(Point2D.Polar(Point2D.Zero, 52.0, baseDeg + 24.0)));
                    }
                    pl.InvalidateCache();
                    return Single(pl);
                })
            };

            // ==================== EMOJİ KÜTÜPHANESİ (~330 VEKTÖR EMOJİ & SEMBOL) ====================
            var usedCp = new HashSet<int>();
            void E(int cp, string name, string cat, string kw = "") => AddEmojiIfAvailable(list, usedCp, cp, name, cat, kw);

            // --- 6. EMOJİ: YÜZLER & İFADELER (52) ---
            E(0x1F600, "Gülen Yüz", CatEmjFace, "gulen yuz smile");
            E(0x1F603, "Neşeli Gülen Yüz", CatEmjFace, "neseli mutlu");
            E(0x1F604, "Gözleri Gülen Yüz", CatEmjFace, "mutlu gulen");
            E(0x1F601, "Sırıtan Yüz", CatEmjFace, "siritan dis");
            E(0x1F606, "Kahkaha Atan Yüz", CatEmjFace, "kahkaha xd");
            E(0x1F605, "Terleyerek Gülen Yüz", CatEmjFace, "ter gulen");
            E(0x1F602, "Sevinç Gözyaşlı Yüz", CatEmjFace, "gozyasi komik");
            E(0x1F923, "Gülmekten Yıkılan Yüz", CatEmjFace, "rofl kahkaha");
            E(0x1F60A, "Utangaç Tebessüm", CatEmjFace, "tebessum tatli");
            E(0x1F607, "Melek Halesi Yüz", CatEmjFace, "melek masum");
            E(0x1F642, "Hafif Gülümseyen Yüz", CatEmjFace, "gulumseme");
            E(0x1F643, "Ters Gülümseyen Yüz", CatEmjFace, "ters saka");
            E(0x1F609, "Göz Kırpan Yüz", CatEmjFace, "goz kirpma wink");
            E(0x1F60C, "Huzurlu Yüz", CatEmjFace, "huzur rahat");
            E(0x1F60D, "Kalp Gözlü Yüz", CatEmjFace, "kalp ask sevgi");
            E(0x1F970, "Kalplerle Sevgi Dolu Yüz", CatEmjFace, "ask tatli");
            E(0x1F618, "Öpücük Atan Yüz", CatEmjFace, "opucuk kalp kiss");
            E(0x1F617, "Islık / Öpücük Yüzü", CatEmjFace, "opucuk");
            E(0x1F60B, "Lezzetli Dil Çıkaran Yüz", CatEmjFace, "dil lezzet");
            E(0x1F61B, "Dil Çıkaran Yüz", CatEmjFace, "dil saka");
            E(0x1F61C, "Göz Kırpıp Dil Çıkaran", CatEmjFace, "dil cilgin");
            E(0x1F92A, "Çılgın Şakacı Yüz", CatEmjFace, "cilgin eglence");
            E(0x1F911, "Para Gözlü Yüz", CatEmjFace, "para dolar zengin");
            E(0x1F917, "Sarılan Gülen Yüz", CatEmjFace, "sarilma kucak");
            E(0x1F92B, "Sus İşareti Yapan Yüz", CatEmjFace, "sus sessiz");
            E(0x1F914, "Düşünen Yüz", CatEmjFace, "dusunen merak");
            E(0x1F910, "Fermuar Ağızlı Yüz", CatEmjFace, "fermuar sir");
            E(0x1F60E, "Güneş Gözlüklü Havalı Yüz", CatEmjFace, "gozluk havali cool");
            E(0x1F929, "Yıldız Gözlü Hayran Yüz", CatEmjFace, "yildiz harika");
            E(0x1F973, "Parti Kutlama Yüzü", CatEmjFace, "parti kutlama dogum gunu");
            E(0x1F60F, "Çapkın Gülümseme", CatEmjFace, "capkin");
            E(0x1F612, "Memnuniyetsiz Yüz", CatEmjFace, "sikilmis");
            E(0x1F644, "Göz Deviren Yüz", CatEmjFace, "goz devirme");
            E(0x1F634, "Uyuyan Yüz (Zzz)", CatEmjFace, "uyku zzz");
            E(0x1F637, "Maskeli Yüz", CatEmjFace, "maske saglik");
            E(0x1F920, "Kovboy Şapkalı Yüz", CatEmjFace, "kovboy sapka");
            E(0x1F913, "Gözlüklü Zeki Yüz", CatEmjFace, "zeki gozluk nerd");
            E(0x1F9D0, "Tek Gözlüklü İnceleyen Yüz", CatEmjFace, "monokl dikkat");
            E(0x1F62E, "Şaşırmış Açık Ağızlı Yüz", CatEmjFace, "sasirma wow");
            E(0x1F631, "Çığlık Atan Şok Yüz", CatEmjFace, "sok korku ciglik");
            E(0x1F622, "Ağlayan Üzgün Yüz", CatEmjFace, "uzgun gozyasi");
            E(0x1F62D, "Hüngür Hüngür Ağlayan", CatEmjFace, "aglama huzun");
            E(0x1F624, "Burnundan Soluyan Kararlı", CatEmjFace, "hirs kararli");
            E(0x1F621, "Kızgın Yüz", CatEmjFace, "kizgin ofke");
            E(0x1F608, "Boynuzlu Gülümseyen Yüz", CatEmjFace, "boynuz yaramaz");
            E(0x1F480, "Kafatası", CatEmjFace, "kafatasi kuru kafa skull");
            E(0x2620,  "Korsan Kuru Kafa", CatEmjFace, "korsan tehlike");
            E(0x1F47B, "Sevimli Hayalet", CatEmjFace, "hayalet ghost");
            E(0x1F47D, "Uzaylı (Alien)", CatEmjFace, "uzayli ufo alien");
            E(0x1F47E, "Retro Oyun Canavarı", CatEmjFace, "atari oyun piksel");
            E(0x1F916, "Robot Başı", CatEmjFace, "robot yapay zeka");
            E(0x1F383, "Oyma Balkabağı", CatEmjFace, "kabak cadilar bayrami");
            E(0x1F63A, "Gülen Kedi Yüzü", CatEmjFace, "kedi gulen");
            E(0x1F63B, "Kalp Gözlü Kedi", CatEmjFace, "kedi kalp");

            // --- 7. EMOJİ: ELLER, KALP & İNSAN (40) ---
            E(0x1F44D, "Başparmak Yukarı (Beğeni)", CatEmjHand, "begeni like tamam el");
            E(0x1F44E, "Başparmak Aşağı", CatEmjHand, "dislike el");
            E(0x1F44C, "Tamam (OK) El İşareti", CatEmjHand, "ok tamam kusursuz");
            E(0x270C,  "Zafer / Barış Eli (V)", CatEmjHand, "zafer baris v el");
            E(0x1F91E, "Şans Parmakları", CatEmjHand, "sans dilek");
            E(0x1F91F, "Seni Seviyorum El İşareti", CatEmjHand, "sevgi el");
            E(0x1F918, "Rock / Metal El İşareti", CatEmjHand, "rock muzik el");
            E(0x1F919, "Beni Ara / Sörf Eli", CatEmjHand, "selam sorf");
            E(0x1F44B, "El Sallama (Merhaba)", CatEmjHand, "merhaba selam el");
            E(0x1F590, "Açık El (5 Parmak)", CatEmjHand, "bes parmak avuc el");
            E(0x270B,  "Dur / Havada El", CatEmjHand, "dur el");
            E(0x1F44F, "Alkışlayan Eller", CatEmjHand, "alkis tebrik bravo");
            E(0x1F64C, "Kutlayan Havada Eller", CatEmjHand, "kutlama basari");
            E(0x1F64F, "Dua / Teşekkür Elleri", CatEmjHand, "dua tesekkur rica");
            E(0x1F91D, "Tokalaşma (Anlaşma)", CatEmjHand, "tokalasma anlasma dostluk");
            E(0x1F4AA, "Güçlü Kol / Pazu", CatEmjHand, "guc spor kas kuvvet");
            E(0x1F44A, "Yumruk Selamı", CatEmjHand, "yumruk guc");
            E(0x270A,  "Kalkık Yumruk", CatEmjHand, "yumruk birlik");
            E(0x1F449, "Sağı Gösteren Parmak", CatEmjHand, "sag isaret parmak");
            E(0x1F448, "Solu Gösteren Parmak", CatEmjHand, "sol isaret parmak");
            E(0x1F446, "Yukarı Gösteren Parmak", CatEmjHand, "yukari isaret parmak");
            E(0x1F447, "Aşağı Gösteren Parmak", CatEmjHand, "asagi isaret parmak");
            E(0x270D,  "Yazı Yazan El", CatEmjHand, "imza kalem yazi");
            E(0x2764,  "Emoji Kalp", CatEmjHand, "kalp sevgi heart");
            E(0x1F494, "Kırık Kalp", CatEmjHand, "kirik kalp ayrilik");
            E(0x1F495, "İkili Kalp", CatEmjHand, "cift kalp sevgi");
            E(0x1F496, "Işıldayan Kalp", CatEmjHand, "parlak kalp");
            E(0x1F498, "Ok Saplanmış Kalp", CatEmjHand, "ask oku kalp eros");
            E(0x1F49D, "Kurdeleli Hediye Kalp", CatEmjHand, "hediye kalp");
            E(0x1F49E, "Dönen Kalpler", CatEmjHand, "donen kalpler");
            E(0x2763,  "Kalp Ünlem İşareti", CatEmjHand, "kalp unlem");
            E(0x1F48B, "Öpücük Dudak İzi", CatEmjHand, "dudak opucuk ruj");
            E(0x1F463, "Ayak İzleri", CatEmjHand, "ayak izi adim bebek");
            E(0x1F441, "Göz Sembolü", CatEmjHand, "goz bakis nazar");
            E(0x1F9E0, "Beyin", CatEmjHand, "beyin zeka fikir");
            E(0x1F9B7, "Diş", CatEmjHand, "dis hekim klinik");
            E(0x1F464, "Kişi Silueti", CatEmjHand, "kisi kullanici profil");
            E(0x1F465, "İkili Kişi Silueti", CatEmjHand, "ekip grup insan");
            E(0x1F3C3, "Koşan Sporcu", CatEmjHand, "kosu spor atlet");
            E(0x1F483, "Dans Eden Figür", CatEmjHand, "dans muzik bale");
            E(0x1F6B6, "Yürüyen Yaya", CatEmjHand, "yaya yuruyus");

            // --- 8. EMOJİ: HAYVANLAR (62) ---
            E(0x1F436, "Köpek Yüzü", CatEmjAnimal, "kopek yavru pati dog");
            E(0x1F415, "Köpek Silueti", CatEmjAnimal, "kopek evcil");
            E(0x1F429, "Kaniş Köpek", CatEmjAnimal, "kanis kopek");
            E(0x1F43A, "Kurt Başı", CatEmjAnimal, "kurt bozkurt wolf");
            E(0x1F98A, "Tilki Yüzü", CatEmjAnimal, "tilki fox");
            E(0x1F431, "Kedi Yüzü", CatEmjAnimal, "kedi miyav cat");
            E(0x1F408, "Kedi Silueti", CatEmjAnimal, "kedi evcil");
            E(0x1F981, "Aslan Yüzü", CatEmjAnimal, "aslan kral lion");
            E(0x1F42F, "Kaplan Yüzü", CatEmjAnimal, "kaplan tiger");
            E(0x1F405, "Kaplan", CatEmjAnimal, "kaplan");
            E(0x1F406, "Leopar / Panter", CatEmjAnimal, "leopar panter");
            E(0x1F434, "At Başı", CatEmjAnimal, "at binek horse");
            E(0x1F40E, "Koşan At", CatEmjAnimal, "kosan at yaris");
            E(0x1F984, "Tek Boynuzlu At (Unicorn)", CatEmjAnimal, "unicorn masal at");
            E(0x1F993, "Zebra", CatEmjAnimal, "zebra");
            E(0x1F98C, "Geyik (Boynuzlu)", CatEmjAnimal, "geyik orman noel");
            E(0x1F42E, "İnek Yüzü", CatEmjAnimal, "inek ciftlik");
            E(0x1F402, "Boğa", CatEmjAnimal, "boga guc");
            E(0x1F411, "Koyun / Kuzu", CatEmjAnimal, "koyun kuzu");
            E(0x1F410, "Keçi", CatEmjAnimal, "keci dag");
            E(0x1F42B, "Çift Hörgüçlü Deve", CatEmjAnimal, "deve kervan");
            E(0x1F992, "Zürafa", CatEmjAnimal, "zurafa");
            E(0x1F418, "Fil", CatEmjAnimal, "fil sans");
            E(0x1F98F, "Gergedan", CatEmjAnimal, "gergedan");
            E(0x1F42D, "Fare Yüzü", CatEmjAnimal, "fare mouse");
            E(0x1F430, "Tavşan Yüzü", CatEmjAnimal, "tavsan kulak rabbit");
            E(0x1F407, "Tavşan", CatEmjAnimal, "tavsan");
            E(0x1F43F, "Sincap", CatEmjAnimal, "sincap mese");
            E(0x1F994, "Kirpi", CatEmjAnimal, "kirpi");
            E(0x1F987, "Yarasa", CatEmjAnimal, "yarasa gece bat");
            E(0x1F43B, "Ayı Yüzü", CatEmjAnimal, "ayi oyuncak teddy bear");
            E(0x1F43C, "Sevimli Panda", CatEmjAnimal, "panda bambu");
            E(0x1F428, "Koala", CatEmjAnimal, "koala");
            E(0x1F998, "Kanguru", CatEmjAnimal, "kanguru");
            E(0x1F43E, "Çift Pati İzi", CatEmjAnimal, "pati kedi kopek izi");
            E(0x1F413, "Horoz", CatEmjAnimal, "horoz ciftlik");
            E(0x1F425, "Sevimli Civciv", CatEmjAnimal, "civciv bebek kus");
            E(0x1F426, "Kuş", CatEmjAnimal, "kus serce");
            E(0x1F427, "Penguen", CatEmjAnimal, "penguen kutup");
            E(0x1F54A, "Barış Güvercini", CatEmjAnimal, "guvercin baris kus");
            E(0x1F985, "Kartal", CatEmjAnimal, "kartal pence kanat eagle");
            E(0x1F986, "Ördek", CatEmjAnimal, "ordek gol");
            E(0x1F9A2, "Kuğu", CatEmjAnimal, "kugu zarif");
            E(0x1F989, "Baykuş", CatEmjAnimal, "baykus bilge gece owl");
            E(0x1F99A, "Tavus Kuşu", CatEmjAnimal, "tavus kusu");
            E(0x1F99C, "Papağan", CatEmjAnimal, "papagan tropik");
            E(0x1F438, "Kurbağa Yüzü", CatEmjAnimal, "kurbaga");
            E(0x1F40A, "Timsah", CatEmjAnimal, "timsah");
            E(0x1F422, "Kaplumbağa", CatEmjAnimal, "kaplumbaga deniz");
            E(0x1F40D, "Yılan", CatEmjAnimal, "yilan kobra");
            E(0x1F409, "Ejderha", CatEmjAnimal, "ejderha dragon");
            E(0x1F995, "Dinozor (Brachiosaurus)", CatEmjAnimal, "dinozor cocuk");
            E(0x1F996, "T-Rex Dinozor", CatEmjAnimal, "trex dinozor");
            E(0x1F433, "Su Püskürten Balina", CatEmjAnimal, "balina okyanus");
            E(0x1F42C, "Yunus Balığı", CatEmjAnimal, "yunus deniz dolphin");
            E(0x1F41F, "Balık", CatEmjAnimal, "balik deniz akvaryum");
            E(0x1F420, "Tropikal Balık", CatEmjAnimal, "tropikal balik");
            E(0x1F988, "Köpekbalığı", CatEmjAnimal, "kopekbaligi shark");
            E(0x1F419, "Ahtapot", CatEmjAnimal, "ahtapot deniz");
            E(0x1F41A, "Deniz Kabuğu", CatEmjAnimal, "deniz kabugu plaj yaz");
            E(0x1F40C, "Salyangoz", CatEmjAnimal, "salyangoz");
            E(0x1F980, "Yengeç", CatEmjAnimal, "yengec plaj");
            E(0x1F98B, "Emoji Kelebek", CatEmjAnimal, "kelebek bahar");
            E(0x1F41D, "Bal Arısı", CatEmjAnimal, "ari bal petek");
            E(0x1F41E, "Uğur Böceği", CatEmjAnimal, "ugur bocegi sans");
            E(0x1F577, "Örümcek", CatEmjAnimal, "orumcek");
            E(0x1F578, "Örümcek Ağı", CatEmjAnimal, "orumcek agi");
            E(0x1F982, "Akrep", CatEmjAnimal, "akrep");

            // --- 9. EMOJİ: BİTKİ, HAVA & GÖKYÜZÜ (44) ---
            E(0x1F490, "Çiçek Buketi", CatEmjNature, "buket cicek hediye");
            E(0x1F338, "Kiraz Çiçeği (Sakura)", CatEmjNature, "kiraz cicegi bahar sakura");
            E(0x1F3F5, "Rozet Çiçek", CatEmjNature, "rozet cicek");
            E(0x1F339, "Gül", CatEmjNature, "gul cicek ask rose");
            E(0x1F33A, "Hibiskus Çiçeği", CatEmjNature, "hibiskus tropik cicek");
            E(0x1F33B, "Ayçiçeği", CatEmjNature, "aycicegi gunebakan");
            E(0x1F33C, "Bahar Papatyası", CatEmjNature, "papatya cicek");
            E(0x1F337, "Emoji Lale", CatEmjNature, "lale bahar");
            E(0x1F331, "Yeşeren Filiz", CatEmjNature, "filiz tohum doga");
            E(0x1F332, "Çam Ağacı", CatEmjNature, "cam agaci yilbasi orman");
            E(0x1F333, "Yapraklı Çınar Ağacı", CatEmjNature, "agac doga orman");
            E(0x1F334, "Palmiye Ağacı", CatEmjNature, "palmiye tatil yaz ada");
            E(0x1F335, "Kaktüs", CatEmjNature, "kaktus col");
            E(0x1F33E, "Buğday Başağı", CatEmjNature, "basak bugday bereket");
            E(0x1F33F, "Yapraklı Dal", CatEmjNature, "dal yaprak zeytin");
            E(0x2618,  "Üç Yapraklı Yonca", CatEmjNature, "yonca 3 yaprak");
            E(0x1F340, "Dört Yapraklı Şans Yoncası", CatEmjNature, "yonca sans 4");
            E(0x1F341, "Akçaağaç Yaprağı", CatEmjNature, "yaprak sonbahar kanada");
            E(0x1F342, "Sonbahar Yaprakları", CatEmjNature, "yaprak dokumu");
            E(0x1F344, "Mantar", CatEmjNature, "mantar orman sirin");
            E(0x1F30D, "Dünya Küresi", CatEmjNature, "dunya kure harita");
            E(0x1F310, "Meridyenli Dünya Küresi", CatEmjNature, "dunya internet global");
            E(0x1F319, "Emoji Hilal Ay", CatEmjNature, "hilal gece ay");
            E(0x1F31B, "Yüzlü Hilal Ay", CatEmjNature, "ay dede masal");
            E(0x1F31E, "Yüzlü Güneş", CatEmjNature, "gunes yaz");
            E(0x2600,  "Işınlı Güneş", CatEmjNature, "gunes aydinlik yaz");
            E(0x2B50,  "Klasik Emoji Yıldız", CatEmjNature, "yildiz favori");
            E(0x1F31F, "Işıldayan Yıldız", CatEmjNature, "parlayan yildiz");
            E(0x1F320, "Kayan Yıldız", CatEmjNature, "kayan yildiz dilek");
            E(0x2728,  "Üçlü Pırıltı Yıldızlar", CatEmjNature, "pirilti isilti temiz");
            E(0x2601,  "Emoji Bulut", CatEmjNature, "bulut hava");
            E(0x26C5,  "Bulutlu Güneş", CatEmjNature, "parcali bulutlu hava");
            E(0x1F327, "Yağmur Bulutu", CatEmjNature, "yagmur bulut");
            E(0x26C8,  "Şimşekli Fırtına Bulutu", CatEmjNature, "firtina simsek bulut");
            E(0x1F308, "Gökkuşağı", CatEmjNature, "gokkusagi renk");
            E(0x2602,  "Açık Şemsiye", CatEmjNature, "semsiye yagmur");
            E(0x2614,  "Yağmur Damlalı Şemsiye", CatEmjNature, "semsiye yagmur");
            E(0x26A1,  "Yüksek Gerilim / Şimşek", CatEmjNature, "simsek elektrik enerji");
            E(0x2744,  "Kar Tanesi", CatEmjNature, "kar tanesi kis yilbasi");
            E(0x2603,  "Kardan Adam", CatEmjNature, "kardan adam kis");
            E(0x2604,  "Kuyruklu Yıldız", CatEmjNature, "kuyruklu yildiz uzay");
            E(0x1F525, "Alev / Ateş", CatEmjNature, "ates alev sicak fire");
            E(0x1F4A7, "Emoji Su Damlası", CatEmjNature, "su damlasi");
            E(0x1F30A, "Deniz Dalgası", CatEmjNature, "dalga deniz okyanus");

            // --- 10. EMOJİ: YİYECEK & İÇECEK (38) ---
            E(0x1F347, "Üzüm Salkımı", CatEmjFood, "uzum meyve bag");
            E(0x1F349, "Karpuz Dilimi", CatEmjFood, "karpuz yaz meyve");
            E(0x1F34A, "Portakal / Mandalina", CatEmjFood, "portakal narenciye");
            E(0x1F34B, "Limon", CatEmjFood, "limon narenciye");
            E(0x1F34C, "Muz", CatEmjFood, "muz meyve");
            E(0x1F34D, "Ananas", CatEmjFood, "ananas tropik");
            E(0x1F34E, "Elma", CatEmjFood, "elma meyve saglik");
            E(0x1F350, "Armut", CatEmjFood, "armut meyve");
            E(0x1F351, "Şeftali", CatEmjFood, "seftali meyve");
            E(0x1F352, "Çift Kiraz", CatEmjFood, "kiraz meyve yaz");
            E(0x1F353, "Çilek", CatEmjFood, "cilek meyve tatli");
            E(0x1F95D, "Kivi", CatEmjFood, "kivi meyve");
            E(0x1F951, "Avokado", CatEmjFood, "avokado");
            E(0x1F336, "Acı Biber", CatEmjFood, "biber aci mutfak");
            E(0x1F33D, "Mısır Koçanı", CatEmjFood, "misir tarim");
            E(0x1F955, "Havuç", CatEmjFood, "havuc sebze");
            E(0x1F950, "Kruvasan", CatEmjFood, "kruvasan firin kahvalti");
            E(0x1F35E, "Somun Ekmek", CatEmjFood, "ekmek firin unlu");
            E(0x1F956, "Baget Ekmek", CatEmjFood, "baget ekmek firin");
            E(0x1F9C0, "Peynir Dilimi", CatEmjFood, "peynir kahvalti");
            E(0x1F357, "Tavuk Baget", CatEmjFood, "tavuk baget restoran");
            E(0x1F354, "Hamburger", CatEmjFood, "burger hamburger kafe");
            E(0x1F35F, "Patates Kızartması", CatEmjFood, "patates fastfood");
            E(0x1F355, "Pizza Dilimi", CatEmjFood, "pizza italyan restoran");
            E(0x1F32E, "Tako", CatEmjFood, "tako yemek");
            E(0x1F366, "Külah Dondurma", CatEmjFood, "dondurma yaz tatli");
            E(0x1F369, "Donut Çörek", CatEmjFood, "donut tatli pastane");
            E(0x1F36A, "Damla Çikolatalı Kurabiye", CatEmjFood, "kurabiye cookie pastane");
            E(0x1F382, "Doğum Günü Pastası", CatEmjFood, "pasta dogum gunu mum");
            E(0x1F370, "Dilim Pasta", CatEmjFood, "pasta pastane kafe");
            E(0x1F9C1, "Cupcake Kek", CatEmjFood, "cupcake kek pastane");
            E(0x1F36B, "Çikolata Barı", CatEmjFood, "cikolata tatli");
            E(0x1F36C, "Paketli Şeker", CatEmjFood, "seker bayram");
            E(0x1F36D, "Lolipop Şeker", CatEmjFood, "lolipop seker cocuk");
            E(0x2615,  "Sıcak Kahve / Çay Fincanı", CatEmjFood, "kahve cay kafe fincan coffee");
            E(0x1F379, "Tropikal İçecek Bardağı", CatEmjFood, "icecek kokteyl yaz");
            E(0x1F374, "Çatal ve Bıçak", CatEmjFood, "catal bicak lokanta restoran mutfak");
            E(0x1F37D, "Tabak, Çatal ve Bıçak", CatEmjFood, "tabak yemek restoran mutfak");

            // --- 11. EMOJİ: ARAÇLAR, BİNA & SEYAHAT (40) ---
            E(0x1F697, "Otomobil", CatEmjTravel, "araba otomobil arac");
            E(0x1F695, "Taksi", CatEmjTravel, "taksi ulasim");
            E(0x1F699, "SUV / Arazi Aracı", CatEmjTravel, "suv cip araba");
            E(0x1F68C, "Otobüs", CatEmjTravel, "otobus seyahat");
            E(0x1F3CE, "Yarış Arabası", CatEmjTravel, "yaris arabasi hiz");
            E(0x1F693, "Polis Arabası", CatEmjTravel, "polis ekip");
            E(0x1F691, "Ambulans", CatEmjTravel, "ambulans acil saglik");
            E(0x1F692, "İtfaiye Aracı", CatEmjTravel, "itfaiye");
            E(0x1F69A, "Kamyonet / Kargo Aracı", CatEmjTravel, "kamyon nakliye kargo");
            E(0x1F69C, "Traktör", CatEmjTravel, "traktor tarim ciftlik");
            E(0x1F3CD, "Motosiklet", CatEmjTravel, "motosiklet motor hiz");
            E(0x1F6F5, "Scooter Motor", CatEmjTravel, "scooter kurye");
            E(0x1F6B2, "Bisiklet", CatEmjTravel, "bisiklet spor pedal");
            E(0x1F682, "Buharlı Lokomotif Tren", CatEmjTravel, "tren lokomotif nostalji");
            E(0x1F684, "Hızlı Tren", CatEmjTravel, "hizli tren metro");
            E(0x1F681, "Helikopter", CatEmjTravel, "helikopter hava");
            E(0x2708,  "Yolcu Uçağı", CatEmjTravel, "ucak havayolu seyahat");
            E(0x1F6E9, "Küçük Uçak", CatEmjTravel, "ucak havacilik");
            E(0x1F680, "Uzay Roketi", CatEmjTravel, "roket uzay basari");
            E(0x1F6F8, "Uçan Daire (UFO)", CatEmjTravel, "ufo uzay");
            E(0x26F5,  "Yelkenli Tekne", CatEmjTravel, "yelkenli tekne deniz yat");
            E(0x1F6A4, "Sürat Teknesi", CatEmjTravel, "tekne deniz");
            E(0x1F6A2, "Yolcu Gemisi", CatEmjTravel, "gemi vapur deniz");
            E(0x2693,  "Denizci Çapası", CatEmjTravel, "capa denizci gemi liman anchor");
            E(0x26FD,  "Akaryakıt Pompası", CatEmjTravel, "benzin istasyon yakit");
            E(0x1F6A6, "Trafik Lambası", CatEmjTravel, "trafik isik");
            E(0x1F3E0, "Müstakil Ev", CatEmjTravel, "ev konut emlak yuva");
            E(0x1F3E1, "Bahçeli Ev", CatEmjTravel, "bahceli ev villa");
            E(0x1F3E2, "Çok Katlı Ofis Binası", CatEmjTravel, "bina apartman is merkezi");
            E(0x1F3E5, "Hastane Binası", CatEmjTravel, "hastane saglik");
            E(0x1F3F0, "Şato / Kale", CatEmjTravel, "kale sato masal");
            E(0x1F54C, "Cami Silueti", CatEmjTravel, "cami kubbe minare");
            E(0x1F5FC, "Kule", CatEmjTravel, "kule eyfel");
            E(0x1F5FD, "Özgürlük Heykeli", CatEmjTravel, "heykel anit");
            E(0x26FA,  "Kamp Çadırı", CatEmjTravel, "kamp cadir doga");
            E(0x1F3A1, "Dönme Dolap", CatEmjTravel, "lunapark donme dolap");
            E(0x1F9ED, "Pusula", CatEmjTravel, "pusula yon kesif");
            E(0x1F3D4, "Karlı Dağ Zirvesi", CatEmjTravel, "dag zirve doga");
            E(0x1F3DD, "Issız Palmiyeli Ada", CatEmjTravel, "ada tatil plaj");
            E(0x26F2,  "Süs Havuzu / Fıskiye", CatEmjTravel, "fiskiye park");

            // --- 12. EMOJİ: EŞYA, MÜZİK, SPOR, SEMBOL & BURÇLAR (86) ---
            E(0x26BD,  "Futbol Topu", CatEmjObject, "futbol top mac spor");
            E(0x1F3C0, "Basketbol Topu", CatEmjObject, "basketbol top spor");
            E(0x1F3D0, "Voleybol Topu", CatEmjObject, "voleybol top spor");
            E(0x1F3BE, "Tenis Topu", CatEmjObject, "tenis spor");
            E(0x1F3B1, "Bilardo 8 Top", CatEmjObject, "bilardo oyun 8");
            E(0x1F3C6, "Şampiyonluk Kupası", CatEmjObject, "kupa sampiyon odul birincilik");
            E(0x1F3C5, "Spor Madalyası", CatEmjObject, "madalya odul");
            E(0x1F947, "Birincilik Madalyası", CatEmjObject, "birinci altin madalya");
            E(0x1F3AF, "Hedef Tahtası (Tam İsabet)", CatEmjObject, "hedef dart ok");
            E(0x1F3AE, "Oyun Kolu (Gamepad)", CatEmjObject, "oyun konsol gamer");
            E(0x1F3B2, "Oyun Zarı", CatEmjObject, "zar sans oyun");
            E(0x1F9E9, "Yapboz Parçası (Puzzle)", CatEmjObject, "puzzle yapboz parca");
            E(0x1F3A8, "Ressam Boya Paleti", CatEmjObject, "sanat resim boya palet");
            E(0x1F3AD, "Tiyatro Maskeleri", CatEmjObject, "tiyatro sahne sanat");
            E(0x1F3B5, "Tekli Müzik Notası", CatEmjObject, "muzik nota sarki");
            E(0x1F3B6, "Çoklu Müzik Notaları", CatEmjObject, "muzik notalar melodi");
            E(0x1F3BC, "Sol Anahtarı & Portre", CatEmjObject, "sol anahtari muzik");
            E(0x1F3A4, "Sahne Mikrofonu", CatEmjObject, "mikrofon sarki karaoke");
            E(0x1F3A7, "Müzik Kulaklığı", CatEmjObject, "kulaklik muzik dj");
            E(0x1F3B7, "Saksafon", CatEmjObject, "saksafon caz muzik");
            E(0x1F3B8, "Gitar", CatEmjObject, "gitar rock muzik");
            E(0x1F3B9, "Piyano Tuşları", CatEmjObject, "piyano muzik tus");
            E(0x1F3BA, "Trompet", CatEmjObject, "trompet muzik");
            E(0x1F3BB, "Keman", CatEmjObject, "keman klasik muzik");
            E(0x1F941, "Trampet / Davul", CatEmjObject, "davul ritim muzik");
            E(0x1F4F1, "Akıllı Telefon", CatEmjObject, "telefon mobil iletisim");
            E(0x260E,  "Klasik Ahizeli Telefon", CatEmjObject, "telefon cagri iletisim");
            E(0x1F4BB, "Dizüstü Bilgisayar", CatEmjObject, "bilgisayar laptop teknoloji");
            E(0x1F4F7, "Fotoğraf Makinesi", CatEmjObject, "kamera fotograf studyo");
            E(0x1F3A5, "Sinema Kamerası", CatEmjObject, "sinema film kamera");
            E(0x1F50D, "Büyüteç", CatEmjObject, "buyutec arama detay");
            E(0x1F4A1, "Ampul (Parlak Fikir)", CatEmjObject, "ampul isik fikir elektrik");
            E(0x1F56F, "Yanan Mum", CatEmjObject, "mum isik");
            E(0x1F4D6, "Açık Kitap", CatEmjObject, "kitap egitim okuma okul");
            E(0x1F393, "Mezuniyet Kepi", CatEmjObject, "mezuniyet okul universite kep");
            E(0x2709,  "Mektup Zarfı", CatEmjObject, "zarf mektup eposta mesaj");
            E(0x270F,  "Kurşun Kalem", CatEmjObject, "kalem cizim yazi");
            E(0x2712,  "Dolma Kalem Ucu", CatEmjObject, "dolma kalem hat yazi");
            E(0x2702,  "Makas", CatEmjObject, "makas terzi kuafor");
            E(0x1F512, "Kapalı Asma Kilit", CatEmjObject, "kilit guvenlik sifre");
            E(0x1F513, "Açık Asma Kilit", CatEmjObject, "acik kilit");
            E(0x1F511, "Anahtar", CatEmjObject, "anahtar emlak kilit");
            E(0x1F5DD, "Antika Anahtar", CatEmjObject, "eski antika anahtar");
            E(0x1F528, "Çekiç", CatEmjObject, "cekic usta tamir");
            E(0x1F527, "İngiliz Anahtarı", CatEmjObject, "anahtar servis tamir");
            E(0x1F6E0, "Çekiç ve Anahtar", CatEmjObject, "tamir servis bakim");
            E(0x2699,  "Emoji Dişli Çark", CatEmjObject, "ayar disli cark muhendislik");
            E(0x2696,  "Adalet Terazisi", CatEmjObject, "terazi adalet hukuk avukat");
            E(0x23F0,  "Çalar Saat", CatEmjObject, "saat zaman alarm");
            E(0x23F3,  "Kum Saati", CatEmjObject, "kum saati zaman");
            E(0x1F514, "Çan / Bildirim Zili", CatEmjObject, "zil can bildirim");
            E(0x1F381, "Kurdeleli Hediye Paketi", CatEmjObject, "hediye paket surpriz");
            E(0x1F388, "Uçan Balon", CatEmjObject, "balon parti cocuk");
            E(0x1F380, "Fiyonk / Kurdele", CatEmjObject, "fiyonk kurdele sus");
            E(0x1F451, "Kraliyet Tacı", CatEmjObject, "tac kral kralice prenses crown");
            E(0x1F48E, "Pırlanta / Değerli Taş", CatEmjObject, "pirlanta elmas mucevher");
            E(0x1F48D, "Tektaş Yüzük", CatEmjObject, "yuzuk nisan dugun evlilik");
            E(0x1F453, "Gözlük Çerçevesi", CatEmjObject, "gozluk optik");
            E(0x1F455, "Tişört", CatEmjObject, "tisort giyim tekstil");
            E(0x1F6D2, "Alışveriş Arabası", CatEmjObject, "market alisveris sepet");
            E(0x1F6E1, "Emoji Kalkan", CatEmjObject, "kalkan koruma guvenlik");
            E(0x2694,  "Çapraz Kılıçlar", CatEmjObject, "kilic savas tarih");
            E(0x267B,  "Geri Dönüşüm Sembolü", CatEmjObject, "geri donusum cevre doga");
            E(0x2622,  "Radyasyon Uyarı Sembolü", CatEmjObject, "radyasyon uyari");
            E(0x2623,  "Biyolojik Tehlike Sembolü", CatEmjObject, "biohazard tehlike");
            E(0x26A0,  "Ünlem Uyarı Üçgeni", CatEmjObject, "uyari dikkat ikaz");
            E(0x26D4,  "Girilmez Levhası", CatEmjObject, "girilmez yasak");
            E(0x1F6AD, "Sigara İçilmez Sembolü", CatEmjObject, "sigara icilmez yasak");
            E(0x267F,  "Engelli Erişim Sembolü", CatEmjObject, "engelli erisim tabela");
            E(0x262F,  "Yin Yang Denge Sembolü", CatEmjObject, "yinyang denge");
            E(0x262E,  "Barış Sembolü", CatEmjObject, "baris peace");
            E(0x262A,  "Hilal ve Yıldız Sembolü", CatEmjObject, "hilal yildiz");
            E(0x2721,  "Altı Köşeli Yıldız Sembolü", CatEmjObject, "alti koseli yildiz");
            E(0x2660,  "Maça Sembolü", CatEmjObject, "maca iskambil oyun");
            E(0x2665,  "Kupa Kalp Sembolü", CatEmjObject, "kupa kalp iskambil");
            E(0x2666,  "Karo Sembolü", CatEmjObject, "karo elmas iskambil");
            E(0x2663,  "Sinek Sembolü", CatEmjObject, "sinek yonca iskambil");
            E(0x265F,  "Satranç Piyonu", CatEmjObject, "satranc piyon");
            E(0x265E,  "Satranç Atı", CatEmjObject, "satranc at");
            E(0x265B,  "Satranç Veziri", CatEmjObject, "satranc vezir tac");
            E(0x265A,  "Satranç Şahı", CatEmjObject, "satranc sah");
            E(0x2648,  "Koç Burcu", CatEmjObject, "koc burc astroloji");
            E(0x2649,  "Boğa Burcu", CatEmjObject, "boga burc astroloji");
            E(0x264A,  "İkizler Burcu", CatEmjObject, "ikizler burc astroloji");
            E(0x264B,  "Yengeç Burcu", CatEmjObject, "yengec burc astroloji");
            E(0x264C,  "Aslan Burcu", CatEmjObject, "aslan burc astroloji");
            E(0x264D,  "Başak Burcu", CatEmjObject, "basak burc astroloji");
            E(0x264E,  "Terazi Burcu", CatEmjObject, "terazi burc astroloji");
            E(0x264F,  "Akrep Burcu", CatEmjObject, "akrep burc astroloji");
            E(0x2650,  "Yay Burcu", CatEmjObject, "yay burc astroloji");
            E(0x2651,  "Oğlak Burcu", CatEmjObject, "oglak burc astroloji");
            E(0x2652,  "Kova Burcu", CatEmjObject, "kova burc astroloji");
            E(0x2653,  "Balık Burcu", CatEmjObject, "balik burc astroloji");

            return list;
        }
    }
}
