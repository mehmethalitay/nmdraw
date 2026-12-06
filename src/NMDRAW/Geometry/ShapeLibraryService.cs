using System;
using System.Collections.Generic;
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
        private readonly Func<double, double, List<CadEntity>> _builder;

        public double DefaultAspectRatio => DefaultHeightMm > 1e-6 ? DefaultWidthMm / DefaultHeightMm : 1.0;

        public ShapePresetDefinition(
            string id,
            string name,
            string category,
            string keywords,
            double defaultWidthMm,
            double defaultHeightMm,
            Func<double, double, List<CadEntity>> builder)
        {
            Id = id;
            Name = name;
            Category = category;
            Keywords = keywords ?? string.Empty;
            DefaultWidthMm = defaultWidthMm;
            DefaultHeightMm = defaultHeightMm;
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
    /// 58 adet parametrik, kapalı kontur (0 açık uç) hazır 2D CAD şekil kütüphanesi.
    /// Kalp, Yıldız, Hilal, Ay-Yıldız, Damla, Yonca, Çokgenler, Slot/Flanş/Profiller, Oklar, Doğa Motifleri ve Kemerler içerir.
    /// </summary>
    public static class ShapeLibraryService
    {
        private const double ClipperScale = 10000.0;
        private static readonly List<ShapePresetDefinition> _presets = BuildCatalog();

        public static IReadOnlyList<ShapePresetDefinition> AllPresets => _presets;

        public static IReadOnlyList<string> Categories { get; } = new[]
        {
            "Tümü",
            "Sembol & Dekoratif",
            "Temel & Çokgenler",
            "Profiller & Flanşlar",
            "Oklar & İşaretler",
            "Doğa & Motifler",
            "Kemer, Çerçeve & Çark"
        };

        public static ShapePresetDefinition FindById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return _presets[0];
            return _presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? _presets[0];
        }

        public static IReadOnlyList<ShapePresetDefinition> Filter(string category, string searchQuery)
        {
            IEnumerable<ShapePresetDefinition> q = _presets;
            if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "Tümü", StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(p => string.Equals(p.Category, category, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                string term = searchQuery.Trim();
                q = q.Where(p =>
                    p.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Category.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Keywords.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Id.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            return q.ToList();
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
            bool uniform = Math.Abs(sx - sy) <= 1e-5;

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
                    // Orantısız (eliptik) esnetmede yayları pürüzsüz köşelere örnekleyerek sıfır bozulma sağla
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

        private static List<ShapePresetDefinition> BuildCatalog()
        {
            const string CatSym = "Sembol & Dekoratif";
            const string CatPoly = "Temel & Çokgenler";
            const string CatProf = "Profiller & Flanşlar";
            const string CatArr = "Oklar & İşaretler";
            const string CatNat = "Doğa & Motifler";
            const string CatArch = "Kemer, Çerçeve & Çark";

            var list = new List<ShapePresetDefinition>(60)
            {
                // ==================== 1. SEMBOL & DEKORATİF (12) ====================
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
                    // İki üst dairesel lob + alt teğet V ucu (yalnızca 3 köşe ve tam yay Bulge!)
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

                new ShapePresetDefinition("star_5", "5 Köşeli Yıldız", CatSym, "yildiz yıldız star bes 5", 100, 95,
                    (w, h) => StarPolygon(5, 0.381966)),

                new ShapePresetDefinition("star_6", "6 Köşeli Yıldız", CatSym, "yildiz yıldız star alti 6 davut", 100, 100,
                    (w, h) => StarPolygon(6, 0.577350)),

                new ShapePresetDefinition("star_8", "8 Köşeli Selçuklu Yıldızı", CatSym, "yildiz yıldız star sekiz 8 selcuklu", 100, 100,
                    (w, h) => StarPolygon(8, 0.707107)),

                new ShapePresetDefinition("star_12", "12 Köşeli Güneş Yıldızı", CatSym, "yildiz yıldız gunes güneş 12", 100, 100,
                    (w, h) => StarPolygon(12, 0.60)),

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

                new ShapePresetDefinition("moon_star", "Ay-Yıldız", CatSym, "ay yildiz yıldız hilal bayrak", 125, 100, (w, h) =>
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
                    // Alt yarım daire (R=1, merkez 0,0) + üst tepe (0, 2.0); teğet açısı 30°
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

                new ShapePresetDefinition("clover_4", "4 Yapraklı Yonca", CatSym, "yonca clover şans sans", 100, 100, (w, h) =>
                {
                    var lobes = new Paths64
                    {
                        CirclePath64(-42, 42, 48),
                        CirclePath64(42, 42, 48),
                        CirclePath64(-42, -42, 48),
                        CirclePath64(42, -42, 48)
                    };
                    var united = Clipper.Union(lobes, FillRule.NonZero);
                    return Paths64ToEntities(united, 0.12);
                }),

                new ShapePresetDefinition("infinity", "Sonsuzluk Sembolü", CatSym, "sonsuzluk infinity sekiz", 140, 70, (w, h) =>
                {
                    // Kesişimsiz şerit sonsuzluk: iki halkalı birleşim (dış kontur + 2 iç göz konturu)
                    var outer = Clipper.Union(new Paths64
                    {
                        CirclePath64(-42, 0, 50, 72),
                        CirclePath64(42, 0, 50, 72)
                    }, FillRule.NonZero);
                    var holes = new Paths64
                    {
                        CirclePath64(-45, 0, 26, 56),
                        CirclePath64(45, 0, 26, 56)
                    };
                    var diff = Clipper.Difference(outer, holes, FillRule.NonZero);
                    return Paths64ToEntities(diff, 0.10);
                }),

                // ==================== 2. TEMEL & ÇOKGENLER (12) ====================
                new ShapePresetDefinition("tri_equilateral", "Eşkenar Üçgen", CatPoly, "ucgen üçgen eskenar triangle 3", 100, 86.6,
                    (w, h) => RegularPolygon(3, 90.0)),

                new ShapePresetDefinition("tri_right", "Dik Üçgen", CatPoly, "dik ucgen üçgen right triangle", 100, 100,
                    (w, h) => Single(ClosedPoly(new Point2D(0, 0), new Point2D(w, 0), new Point2D(0, h)))),

                new ShapePresetDefinition("trapezoid_iso", "İkizkenar Yamuk", CatPoly, "yamuk trapezoid", 120, 80,
                    (w, h) => Single(ClosedPoly(
                        new Point2D(-w * 0.5, -h * 0.5),
                        new Point2D(w * 0.5, -h * 0.5),
                        new Point2D(w * 0.28, h * 0.5),
                        new Point2D(-w * 0.28, h * 0.5)))),

                new ShapePresetDefinition("parallelogram", "Paralelkenar", CatPoly, "paralelkenar", 130, 80, (w, h) =>
                {
                    double skew = w * 0.22;
                    return Single(ClosedPoly(
                        new Point2D(-w * 0.5, -h * 0.5),
                        new Point2D(w * 0.5 - skew, -h * 0.5),
                        new Point2D(w * 0.5, h * 0.5),
                        new Point2D(-w * 0.5 + skew, h * 0.5)));
                }),

                new ShapePresetDefinition("rhombus", "Eşkenar Dörtgen (Baklava)", CatPoly, "baklava eskenar dortgen dörtgen rhombus", 80, 120,
                    (w, h) => Single(ClosedPoly(
                        new Point2D(0, h * 0.5),
                        new Point2D(-w * 0.5, 0),
                        new Point2D(0, -h * 0.5),
                        new Point2D(w * 0.5, 0)))),

                new ShapePresetDefinition("pentagon", "Düzgün Beşgen", CatPoly, "besgen beşgen pentagon 5", 100, 95.1,
                    (w, h) => RegularPolygon(5, 90.0)),

                new ShapePresetDefinition("hexagon", "Düzgün Altıgen (Somun)", CatPoly, "altigen altıgen hexagon 6 somun", 100, 86.6,
                    (w, h) => RegularPolygon(6, 0.0)),

                new ShapePresetDefinition("heptagon", "Düzgün Yedigen", CatPoly, "yedigen heptagon 7", 100, 97.5,
                    (w, h) => RegularPolygon(7, 90.0)),

                new ShapePresetDefinition("octagon", "Düzgün Sekizgen", CatPoly, "sekizgen octagon 8", 100, 100,
                    (w, h) => RegularPolygon(8, 22.5)),

                new ShapePresetDefinition("decagon", "Düzgün Ongen", CatPoly, "ongen decagon 10", 100, 100,
                    (w, h) => RegularPolygon(10, 18.0)),

                new ShapePresetDefinition("dodecagon", "Düzgün Onikigen", CatPoly, "onikigen dodecagon 12", 100, 100,
                    (w, h) => RegularPolygon(12, 15.0)),

                new ShapePresetDefinition("rounded_rect", "Yuvarlatılmış Dikdörtgen", CatPoly, "yuvarlatilmis kare dikdortgen r köşe", 120, 80, (w, h) =>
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

                // ==================== 3. PROFİLLER & FLANŞLAR (12) ====================
                new ShapePresetDefinition("slot_straight", "Düz Kapsül Slot (Obround)", CatProf, "slot kapsul obround delik oval", 120, 50, (w, h) =>
                {
                    if (w >= h)
                    {
                        double r = h * 0.5;
                        double dx = Math.Max(0.01, w * 0.5 - r);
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
                        double r = w * 0.5;
                        double dy = Math.Max(0.01, h * 0.5 - r);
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
                    double rMid = 100.0;
                    double halfT = 18.0;
                    double rIn = rMid - halfT;
                    double rOut = rMid + halfT;
                    double a1 = 40.0, a2 = 140.0;

                    Point2D pIn1 = Point2D.Polar(Point2D.Zero, rIn, a1);
                    Point2D pOut1 = Point2D.Polar(Point2D.Zero, rOut, a1);
                    Point2D pOut2 = Point2D.Polar(Point2D.Zero, rOut, a2);
                    Point2D pIn2 = Point2D.Polar(Point2D.Zero, rIn, a2);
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

                new ShapePresetDefinition("keyhole", "Anahtar Deliği", CatProf, "anahtar deligi deliği kilit keyhole", 65, 100, (w, h) =>
                {
                    var paths = new Paths64
                    {
                        CirclePath64(0, 22, 32, 64),
                        CirclePath64(0, -32, 16, 48),
                        PointsToPath64(new[]
                        {
                            new Point2D(-16, -32), new Point2D(16, -32),
                            new Point2D(16, 20), new Point2D(-16, 20)
                        })
                    };
                    return Paths64ToEntities(Clipper.Union(paths, FillRule.NonZero), 0.08);
                }),

                new ShapePresetDefinition("d_hole", "D-Deliği (Mil Yuvası)", CatProf, "d delik mil yuvasi d-hole", 85, 100, (w, h) =>
                {
                    // Sağ kenarı düz kesilmiş daire (2 köşe!)
                    double ang = 52.0;
                    Point2D pTop = Point2D.Polar(Point2D.Zero, 50.0, ang);
                    Point2D pBot = Point2D.Polar(Point2D.Zero, 50.0, -ang);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(pTop, BulgeViaMid(pTop, new Point2D(-50.0, 0.0), pBot)));
                    pl.Vertices.Add(new PolylineVertex(pBot, 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("double_d_hole", "Çift D-Deliği", CatProf, "cift çift d delik mil", 76, 100, (w, h) =>
                {
                    double ang = 40.0;
                    Point2D tr = Point2D.Polar(Point2D.Zero, 50.0, ang);
                    Point2D tl = Point2D.Polar(Point2D.Zero, 50.0, 180.0 - ang);
                    Point2D bl = Point2D.Polar(Point2D.Zero, 50.0, 180.0 + ang);
                    Point2D br = Point2D.Polar(Point2D.Zero, 50.0, -ang);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(tr, BulgeViaMid(tr, new Point2D(0, 50), tl)));
                    pl.Vertices.Add(new PolylineVertex(tl, 0.0));
                    pl.Vertices.Add(new PolylineVertex(bl, BulgeViaMid(bl, new Point2D(0, -50), br)));
                    pl.Vertices.Add(new PolylineVertex(br, 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("cross_plus", "Artı / Haç Profil", CatProf, "arti artı hac haç plus cross", 100, 100, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5;
                    double tx = w * 0.18, ty = h * 0.18;
                    return Single(ClosedPoly(
                        new Point2D(-tx, -hy), new Point2D(tx, -hy),
                        new Point2D(tx, -ty), new Point2D(hx, -ty),
                        new Point2D(hx, ty), new Point2D(tx, ty),
                        new Point2D(tx, hy), new Point2D(-tx, hy),
                        new Point2D(-tx, ty), new Point2D(-hx, ty),
                        new Point2D(-hx, -ty), new Point2D(-tx, -ty)));
                }),

                new ShapePresetDefinition("profile_l", "L-Profil (Köşebent)", CatProf, "l profil kosebent köşebent", 100, 100, (w, h) =>
                {
                    double t = Math.Min(w, h) * 0.22;
                    return Single(ClosedPoly(
                        new Point2D(0, 0), new Point2D(w, 0),
                        new Point2D(w, t), new Point2D(t, t),
                        new Point2D(t, h), new Point2D(0, h)));
                }),

                new ShapePresetDefinition("profile_t", "T-Profil", CatProf, "t profil kanal", 100, 100, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5;
                    double tw = w * 0.24, tf = h * 0.24;
                    return Single(ClosedPoly(
                        new Point2D(-tw * 0.5, -hy), new Point2D(tw * 0.5, -hy),
                        new Point2D(tw * 0.5, hy - tf), new Point2D(hx, hy - tf),
                        new Point2D(hx, hy), new Point2D(-hx, hy),
                        new Point2D(-hx, hy - tf), new Point2D(-tw * 0.5, hy - tf)));
                }),

                new ShapePresetDefinition("profile_u", "U-Profil (Kanal)", CatProf, "u profil kanal", 100, 80, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5;
                    double t = Math.Min(w, h) * 0.22;
                    return Single(ClosedPoly(
                        new Point2D(-hx, -hy), new Point2D(hx, -hy),
                        new Point2D(hx, hy), new Point2D(hx - t, hy),
                        new Point2D(hx - t, -hy + t), new Point2D(-hx + t, -hy + t),
                        new Point2D(-hx + t, hy), new Point2D(-hx, hy)));
                }),

                new ShapePresetDefinition("profile_i", "I / H-Profil", CatProf, "i h profil kiris kiriş", 90, 110, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5;
                    double tw = w * 0.22, tf = h * 0.18;
                    return Single(ClosedPoly(
                        new Point2D(-hx, -hy), new Point2D(hx, -hy),
                        new Point2D(hx, -hy + tf), new Point2D(tw * 0.5, -hy + tf),
                        new Point2D(tw * 0.5, hy - tf), new Point2D(hx, hy - tf),
                        new Point2D(hx, hy), new Point2D(-hx, hy),
                        new Point2D(-hx, hy - tf), new Point2D(-tw * 0.5, hy - tf),
                        new Point2D(-tw * 0.5, -hy + tf), new Point2D(-hx, -hy + tf)));
                }),

                new ShapePresetDefinition("flange_square_4", "4 Delikli Kare Flanş", CatProf, "kare flans flanş plaka delikli civata", 120, 120, (w, h) =>
                {
                    var res = new List<CadEntity>();
                    double minDim = Math.Min(w, h);
                    double cr = minDim * 0.15;
                    double b = Math.Tan(Math.PI / 8.0);
                    double hx = w * 0.5, hy = h * 0.5;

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
                    double bx = hx - minDim * 0.16;
                    double by = hy - minDim * 0.16;
                    double boltR = minDim * 0.055;
                    res.Add(new CadCircle(new Point2D(-bx, -by), boltR));
                    res.Add(new CadCircle(new Point2D(bx, -by), boltR));
                    res.Add(new CadCircle(new Point2D(bx, by), boltR));
                    res.Add(new CadCircle(new Point2D(-bx, by), boltR));
                    return res;
                }),

                new ShapePresetDefinition("flange_round_6", "6 Delikli Dairesel Flanş", CatProf, "daire flans flanş 6 delikli", 120, 120, (w, h) =>
                {
                    var res = new List<CadEntity>
                    {
                        new CadCircle(Point2D.Zero, 60.0),
                        new CadCircle(Point2D.Zero, 26.0)
                    };
                    for (int i = 0; i < 6; i++)
                    {
                        Point2D bc = Point2D.Polar(Point2D.Zero, 44.0, 60.0 * i);
                        res.Add(new CadCircle(bc, 6.0));
                    }
                    return res;
                }),

                // ==================== 4. OKLAR & İŞARETLER (8) ====================
                new ShapePresetDefinition("arrow_right", "Sağ Ok", CatArr, "ok sag sağ arrow yon yön", 120, 70, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sy = h * 0.22, headX = w * 0.08;
                    return Single(ClosedPoly(
                        new Point2D(-hx, -sy), new Point2D(headX, -sy),
                        new Point2D(headX, -hy), new Point2D(hx, 0),
                        new Point2D(headX, hy), new Point2D(headX, sy),
                        new Point2D(-hx, sy)));
                }),

                new ShapePresetDefinition("arrow_left", "Sol Ok", CatArr, "ok sol arrow yon yön", 120, 70, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sy = h * 0.22, headX = -w * 0.08;
                    return Single(ClosedPoly(
                        new Point2D(hx, -sy), new Point2D(headX, -sy),
                        new Point2D(headX, -hy), new Point2D(-hx, 0),
                        new Point2D(headX, hy), new Point2D(headX, sy),
                        new Point2D(hx, sy)));
                }),

                new ShapePresetDefinition("arrow_up", "Yukarı Ok", CatArr, "ok yukari yukarı kuzey arrow", 70, 120, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sx = w * 0.22, headY = h * 0.08;
                    return Single(ClosedPoly(
                        new Point2D(-sx, -hy), new Point2D(sx, -hy),
                        new Point2D(sx, headY), new Point2D(hx, headY),
                        new Point2D(0, hy), new Point2D(-hx, headY),
                        new Point2D(-sx, headY)));
                }),

                new ShapePresetDefinition("arrow_double", "Çift Yönlü Ok", CatArr, "cift çift ok iki yonlu yönlü", 140, 65, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, sy = h * 0.20, neck = w * 0.24;
                    return Single(ClosedPoly(
                        new Point2D(-hx, 0), new Point2D(-neck, -hy),
                        new Point2D(-neck, -sy), new Point2D(neck, -sy),
                        new Point2D(neck, -hy), new Point2D(hx, 0),
                        new Point2D(neck, hy), new Point2D(neck, sy),
                        new Point2D(-neck, sy), new Point2D(-neck, hy)));
                }),

                new ShapePresetDefinition("chevron_right", "Çavuş / Chevron Ok", CatArr, "chevron cavus çavuş ok serit", 90, 100, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5, t = w * 0.45;
                    return Single(ClosedPoly(
                        new Point2D(-hx, -hy), new Point2D(-hx + t, -hy),
                        new Point2D(hx, 0), new Point2D(-hx + t, hy),
                        new Point2D(-hx, hy), new Point2D(hx - t, 0)));
                }),

                new ShapePresetDefinition("pin_location", "Konum İğnesi (Harita Pin)", CatArr, "konum pin harita adres map", 74, 105, (w, h) =>
                {
                    double a = 28.0 * Math.PI / 180.0;
                    Point2D pR = new Point2D(50.0 * Math.Cos(-a), 50.0 * Math.Sin(-a));
                    Point2D pL = new Point2D(-50.0 * Math.Cos(-a), 50.0 * Math.Sin(-a));
                    Point2D tip = new Point2D(0.0, -92.0);

                    var outer = new CadPolyline { IsClosed = true };
                    outer.Vertices.Add(new PolylineVertex(tip, 0.0));
                    outer.Vertices.Add(new PolylineVertex(pR, BulgeViaMid(pR, new Point2D(0.0, 50.0), pL)));
                    outer.Vertices.Add(new PolylineVertex(pL, 0.0));
                    outer.InvalidateCache();

                    return new List<CadEntity>
                    {
                        outer,
                        new CadCircle(Point2D.Zero, 21.0)
                    };
                }),

                new ShapePresetDefinition("shield_crest", "Kalkan / Arma", CatArr, "kalkan arma shield logo", 86, 105, (w, h) =>
                {
                    Point2D tl = new Point2D(-43, 50);
                    Point2D tc = new Point2D(0, 44);
                    Point2D tr = new Point2D(43, 50);
                    Point2D mr = new Point2D(43, 6);
                    Point2D tip = new Point2D(0, -55);
                    Point2D ml = new Point2D(-43, 6);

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

                new ShapePresetDefinition("tag_label", "Delikli Etiket Künyesi", CatArr, "etiket kunye künye fiyat tag", 130, 70, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5;
                    double nose = Math.Min(w * 0.30, hy);
                    var body = ClosedPoly(
                        new Point2D(-hx, -hy),
                        new Point2D(hx - nose, -hy),
                        new Point2D(hx, 0),
                        new Point2D(hx - nose, hy),
                        new Point2D(-hx, hy));
                    double holeR = Math.Min(w, h) * 0.09;
                    var hole = new CadCircle(new Point2D(hx - nose * 0.72, 0), holeR);
                    return new List<CadEntity> { body, hole };
                }),

                // ==================== 5. DOĞA & MOTİFLER (8) ====================
                new ShapePresetDefinition("leaf_pointed", "Sivri Yaprak (Badem)", CatNat, "yaprak badem goz göz leaf", 60, 110, (w, h) =>
                {
                    Point2D bot = new Point2D(0, -55);
                    Point2D top = new Point2D(0, 55);
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(bot, BulgeViaMid(bot, new Point2D(30, 0), top)));
                    pl.Vertices.Add(new PolylineVertex(top, BulgeViaMid(top, new Point2D(-30, 0), bot)));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("leaf_maple", "Çınar Yaprağı", CatNat, "cinar çınar akcaagac yaprak sonbahar", 105, 110, (w, h) =>
                {
                    var rightPts = new[]
                    {
                        new Point2D(0, 55),
                        new Point2D(10, 34),
                        new Point2D(24, 42),
                        new Point2D(18, 18),
                        new Point2D(46, 26),
                        new Point2D(38, 6),
                        new Point2D(52, 2),
                        new Point2D(30, -14),
                        new Point2D(36, -28),
                        new Point2D(12, -24),
                        new Point2D(4, -32),
                        new Point2D(4, -55)
                    };
                    var all = new List<Point2D>(rightPts);
                    for (int i = rightPts.Length - 1; i >= 1; i--)
                        all.Add(new Point2D(-rightPts[i].X, rightPts[i].Y));

                    return Single(ClosedPoly(all.ToArray()));
                }),

                new ShapePresetDefinition("flower_5", "5 Yapraklı Papatya", CatNat, "cicek çiçek papatya 5 flower", 100, 100, (w, h) =>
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

                new ShapePresetDefinition("flower_8", "8 Yapraklı Rozet Çiçek", CatNat, "cicek çiçek rozet 8 motif", 100, 100, (w, h) =>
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

                new ShapePresetDefinition("tulip", "Lale Motifi", CatNat, "lale cicek çiçek turk motif tulip", 78, 110, (w, h) =>
                {
                    Point2D bot = new Point2D(0, -52);
                    Point2D rSide = new Point2D(36, -6);
                    Point2D rTip = new Point2D(32, 44);
                    Point2D rVal = new Point2D(12, 16);
                    Point2D cTip = new Point2D(0, 55);
                    Point2D lVal = new Point2D(-12, 16);
                    Point2D lTip = new Point2D(-32, 44);
                    Point2D lSide = new Point2D(-36, -6);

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
                        CirclePath64(-36, -8, 24, 48),
                        CirclePath64(-14, 12, 29, 56),
                        CirclePath64(18, 16, 31, 56),
                        CirclePath64(42, -6, 23, 48),
                        PointsToPath64(new[]
                        {
                            new Point2D(-36, -32), new Point2D(42, -32),
                            new Point2D(42, -4), new Point2D(-36, -4)
                        })
                    };
                    return Paths64ToEntities(Clipper.Union(puffs, FillRule.NonZero), 0.12);
                }),

                new ShapePresetDefinition("lightning", "Şimşek / Yıldırım", CatNat, "simsek şimşek yildirim enerji elektrik", 72, 120,
                    (w, h) => Single(ClosedPoly(
                        new Point2D(10, 60),
                        new Point2D(-34, 4),
                        new Point2D(-4, 4),
                        new Point2D(-16, -60),
                        new Point2D(34, 2),
                        new Point2D(4, 2)))),

                new ShapePresetDefinition("butterfly", "Kelebek", CatNat, "kelebek kanat doga doğa butterfly", 120, 96, (w, h) =>
                {
                    var parts = new Paths64
                    {
                        CirclePath64(-32, 18, 29, 52),
                        CirclePath64(32, 18, 29, 52),
                        CirclePath64(-24, -22, 21, 48),
                        CirclePath64(24, -22, 21, 48),
                        PointsToPath64(new[]
                        {
                            new Point2D(-6, -38), new Point2D(6, -38),
                            new Point2D(7, 36), new Point2D(-7, 36)
                        })
                    };
                    return Paths64ToEntities(Clipper.Union(parts, FillRule.NonZero), 0.12);
                }),

                // ==================== 6. KEMER, ÇERÇEVE & ÇARK (6) ====================
                new ShapePresetDefinition("arch_round", "Yuvarlak Kemer (Pencere)", CatArch, "kemer pencere kapi kapı arch", 80, 120, (w, h) =>
                {
                    double r = w * 0.5;
                    double wallH = Math.Max(h * 0.25, h - r);
                    double yBot = -(wallH + r) * 0.5;
                    double ySpring = yBot + wallH;
                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-r, yBot), 0.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(r, yBot), 0.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(r, ySpring), 1.0));
                    pl.Vertices.Add(new PolylineVertex(new Point2D(-r, ySpring), 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("arch_pointed", "Sivri Kemer", CatArch, "sivri kemer osmanli gotik pencere", 84, 125, (w, h) =>
                {
                    Point2D bl = new Point2D(-42, -60);
                    Point2D br = new Point2D(42, -60);
                    Point2D sr = new Point2D(42, 8);
                    Point2D apex = new Point2D(0, 62);
                    Point2D sl = new Point2D(-42, 8);

                    var pl = new CadPolyline { IsClosed = true };
                    pl.Vertices.Add(new PolylineVertex(bl, 0.0));
                    pl.Vertices.Add(new PolylineVertex(br, 0.0));
                    pl.Vertices.Add(new PolylineVertex(sr, BulgeViaMid(sr, new Point2D(28, 40), apex)));
                    pl.Vertices.Add(new PolylineVertex(apex, BulgeViaMid(apex, new Point2D(-28, 40), sl)));
                    pl.Vertices.Add(new PolylineVertex(sl, 0.0));
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("plaque_scallop", "İç Bükey Köşeli Plaka (Çerçeve)", CatArch, "plaka bilet cerceve çerçeve tabela", 130, 85, (w, h) =>
                {
                    double hx = w * 0.5, hy = h * 0.5;
                    double r = Math.Min(w, h) * 0.18;
                    double b = -Math.Tan(Math.PI / 8.0); // İç bükey köşe yayı!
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

                new ShapePresetDefinition("badge_12", "12 Dilimli Rozet / Mühür", CatArch, "rozet muhur mühür arma dilimli", 100, 100, (w, h) =>
                {
                    const int n = 12;
                    var pl = new CadPolyline { IsClosed = true };
                    for (int i = 0; i < n; i++)
                    {
                        double a1 = 360.0 * i / n;
                        double a2 = 360.0 * (i + 1) / n;
                        double aMid = 0.5 * (a1 + a2);
                        Point2D p1 = Point2D.Polar(Point2D.Zero, 42.0, a1);
                        Point2D p2 = Point2D.Polar(Point2D.Zero, 42.0, a2);
                        Point2D pm = Point2D.Polar(Point2D.Zero, 50.0, aMid);
                        pl.Vertices.Add(new PolylineVertex(p1, BulgeViaMid(p1, pm, p2)));
                    }
                    pl.InvalidateCache();
                    return Single(pl);
                }),

                new ShapePresetDefinition("gear_12", "12 Dişli Çark", CatArch, "disli dişli cark çark gear 12", 110, 110, (w, h) =>
                {
                    const int teeth = 12;
                    double rRoot = 40.0, rTip = 52.0;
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
                    return new List<CadEntity>
                    {
                        pl,
                        new CadCircle(Point2D.Zero, 16.0)
                    };
                }),

                new ShapePresetDefinition("maltese_cross", "Malta Yıldızı / Pervane", CatArch, "malta yildiz yıldız pervane haç", 100, 100, (w, h) =>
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

            return list;
        }
    }
}
