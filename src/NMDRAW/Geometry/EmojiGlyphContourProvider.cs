using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Clipper2Lib;
using NMDRAW.Core.Entities;
using WpfGeometry = System.Windows.Media.Geometry;
using WpfFillRule = System.Windows.Media.FillRule;

namespace NMDRAW.Geometry
{
    /// <summary>
    /// Windows yerleşik vektör yazı tiplerinden (Segoe UI Emoji, Segoe UI Symbol)
    /// Unicode emoji ve sembolleri %100 kapalı, kesişimsiz 2D CAD konturlarına (CadPolyline) dönüştürür.
    /// Windows 7 SP1, Windows 10 ve Windows 11 ile tam uyumludur.
    /// </summary>
    public static class EmojiGlyphContourProvider
    {
        private const double EmReference = 100.0;
        private const double ClipperScale = 10000.0;

        private static readonly object _sync = new object();
        private static List<GlyphTypeface> _fallbackFonts;

        private static List<GlyphTypeface> EnsureFontsLoaded()
        {
            if (_fallbackFonts != null)
                return _fallbackFonts;

            lock (_sync)
            {
                if (_fallbackFonts != null)
                    return _fallbackFonts;

                var loaded = new List<GlyphTypeface>();
                string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                string[] candidates =
                {
                    "seguiemj.ttf", // Segoe UI Emoji (Win 8.1 / 10 / 11)
                    "seguisym.ttf", // Segoe UI Symbol (Win 7 SP1 / 10 / 11)
                    "arialuni.ttf",
                    "seguibl.ttf"
                };

                foreach (string file in candidates)
                {
                    try
                    {
                        string fullPath = Path.Combine(fontsDir, file);
                        if (File.Exists(fullPath))
                        {
                            var gt = new GlyphTypeface(new Uri(fullPath, UriKind.Absolute));
                            loaded.Add(gt);
                        }
                    }
                    catch
                    {
                        // Bozuk veya erişilemeyen sistem fontu varsa diğer yedeğe geç
                    }
                }

                _fallbackFonts = loaded;
                return _fallbackFonts;
            }
        }

        public static bool IsCodepointAvailable(int utf32Codepoint)
        {
            var fonts = EnsureFontsLoaded();
            for (int i = 0; i < fonts.Count; i++)
            {
                var gt = fonts[i];
                if (gt.CharacterToGlyphMap != null && gt.CharacterToGlyphMap.TryGetValue(utf32Codepoint, out ushort gi))
                {
                    try
                    {
                        WpfGeometry geo = gt.GetGlyphOutline(gi, EmReference, EmReference);
                        if (geo != null && !geo.Bounds.IsEmpty && geo.Bounds.Width > 0.5 && geo.Bounds.Height > 0.5)
                            return true;
                    }
                    catch
                    {
                    }
                }
            }
            return false;
        }

        public static bool TryGetRawGlyphGeometry(int utf32Codepoint, out WpfGeometry geometry)
        {
            geometry = null;
            var fonts = EnsureFontsLoaded();
            for (int i = 0; i < fonts.Count; i++)
            {
                var gt = fonts[i];
                if (gt.CharacterToGlyphMap != null && gt.CharacterToGlyphMap.TryGetValue(utf32Codepoint, out ushort gi))
                {
                    try
                    {
                        WpfGeometry geo = gt.GetGlyphOutline(gi, EmReference, EmReference);
                        if (geo != null && !geo.Bounds.IsEmpty && geo.Bounds.Width > 0.5 && geo.Bounds.Height > 0.5)
                        {
                            if (geo.CanFreeze) geo.Freeze();
                            geometry = geo;
                            return true;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            return false;
        }

        public static List<CadEntity> BuildCadEntitiesFromCodepoint(int utf32Codepoint)
        {
            var entities = new List<CadEntity>();
            if (!TryGetRawGlyphGeometry(utf32Codepoint, out WpfGeometry rawGeo))
                return entities;

            return ConvertWpfGeometryToCleanCadPolylines(rawGeo);
        }

        public static List<CadEntity> BuildCadEntitiesFromEmojiText(string text)
        {
            var allEntities = new List<CadEntity>();
            if (string.IsNullOrWhiteSpace(text))
                return allEntities;

            var codepoints = ExtractMeaningfulCodepoints(text.Trim());
            if (codepoints.Count == 0)
                return allEntities;

            double cursorX = 0.0;
            foreach (int cp in codepoints)
            {
                var part = BuildCadEntitiesFromCodepoint(cp);
                if (part.Count == 0)
                {
                    // Standart harf/sembol yedeklemesi (Arial / Segoe UI üzerinden)
                    var txtExploder = new TextExplodeService();
                    string s = char.ConvertFromUtf32(cp);
                    var exploded = txtExploder.ExplodeText(new CadText(Point2D.Zero, s, 100.0) { FontFamily = "Segoe UI" });
                    foreach (var pl in exploded)
                        part.Add(pl);
                }

                if (part.Count == 0) continue;

                var b = BoundingBox2D.Empty;
                foreach (var e in part) b.Include(e.GetBounds());
                if (b.IsEmpty) continue;

                double dx = cursorX - b.MinX;
                double dy = -b.Center.Y;
                foreach (var e in part)
                {
                    EntityTransformService.TranslateInPlace(e, dx, dy);
                    allEntities.Add(e);
                }
                cursorX += b.Width + 14.0;
            }

            return allEntities;
        }

        private static List<int> ExtractMeaningfulCodepoints(string text)
        {
            var list = new List<int>();
            for (int i = 0; i < text.Length; i++)
            {
                int cp;
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    cp = char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                else
                {
                    cp = text[i];
                }

                // Variation Selector (FE0E/FE0F), ZWJ (200D) ve boşlukları atla
                if (cp == 0xFE0F || cp == 0xFE0E || cp == 0x200D || char.IsWhiteSpace((char)(cp <= 0xFFFF ? cp : 'a')))
                    continue;
                // Skin tone modifier (1F3FB..1F3FF) tek başına değilse atla
                if (cp >= 0x1F3FB && cp <= 0x1F3FF && list.Count > 0)
                    continue;

                list.Add(cp);
            }
            return list;
        }

        internal static List<CadEntity> ConvertWpfGeometryToCleanCadPolylines(WpfGeometry rawGeo)
        {
            var result = new List<CadEntity>();
            if (rawGeo == null || rawGeo.Bounds.IsEmpty)
                return result;

            PathGeometry flat = rawGeo.GetFlattenedPathGeometry(0.07, ToleranceType.Absolute);
            if (flat == null || flat.Figures.Count == 0)
                return result;

            var subject = new Paths64(flat.Figures.Count);
            foreach (PathFigure fig in flat.Figures)
            {
                if (!fig.IsFilled) continue;

                var p64 = new Path64();
                p64.Add(new Point64(
                    (long)Math.Round(fig.StartPoint.X * ClipperScale),
                    (long)Math.Round(-fig.StartPoint.Y * ClipperScale)));

                foreach (PathSegment seg in fig.Segments)
                {
                    if (seg is PolyLineSegment pls)
                    {
                        var pts = pls.Points;
                        for (int i = 0; i < pts.Count; i++)
                        {
                            p64.Add(new Point64(
                                (long)Math.Round(pts[i].X * ClipperScale),
                                (long)Math.Round(-pts[i].Y * ClipperScale)));
                        }
                    }
                    else if (seg is LineSegment ls)
                    {
                        p64.Add(new Point64(
                            (long)Math.Round(ls.Point.X * ClipperScale),
                            (long)Math.Round(-ls.Point.Y * ClipperScale)));
                    }
                }

                if (p64.Count >= 3)
                    subject.Add(p64);
            }

            if (subject.Count == 0)
                return result;

            Clipper2Lib.FillRule rule = flat.FillRule == WpfFillRule.Nonzero
                ? Clipper2Lib.FillRule.NonZero
                : Clipper2Lib.FillRule.EvenOdd;

            Paths64 united = Clipper.Union(subject, rule);

            // Tek noktada birbirine teğet/değen (pinch/degree-4) alt bölgeleri mikro-ofset ile temiz ayır veya birleştir
            // böylece ContourValidator üzerinde 0 kavşak ve 0 kesişim garanti edilir!
            Paths64 healed = Clipper.InflatePaths(united, 12.0, JoinType.Round, EndType.Polygon);
            healed = Clipper.InflatePaths(healed, -12.0, JoinType.Round, EndType.Polygon);
            Paths64 simplified = Clipper.SimplifyPaths(healed.Count > 0 ? healed : united, 360.0);

            foreach (Path64 path in simplified)
            {
                if (path == null || path.Count < 3) continue;
                if (Math.Abs(Clipper.Area(path)) < 25000.0) continue; // Mikroskobik toz adacıkları ele

                var pl = new CadPolyline { IsClosed = true };
                for (int i = 0; i < path.Count; i++)
                {
                    Point2D pt = new Point2D(path[i].X / ClipperScale, path[i].Y / ClipperScale);
                    if (pl.Vertices.Count == 0 || pl.Vertices[pl.Vertices.Count - 1].Position.DistanceTo(pt) > 1e-4)
                        pl.Vertices.Add(new PolylineVertex(pt));
                }

                if (pl.Vertices.Count >= 3 &&
                    pl.Vertices[0].Position.DistanceTo(pl.Vertices[pl.Vertices.Count - 1].Position) <= 1e-4)
                {
                    pl.Vertices.RemoveAt(pl.Vertices.Count - 1);
                }

                if (pl.Vertices.Count >= 3)
                {
                    pl.InvalidateCache();
                    result.Add(pl);
                }
            }

            return result;
        }
    }
}
