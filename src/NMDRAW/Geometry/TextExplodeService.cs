using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public class TextExplodeService
    {
        private const float ReferenceEmSize = 1000f;

        /// <summary>
        /// CadText nesnesini gerçek FontFamily, Bold, Italic, Height, Rotation ve LetterSpacing özellikleriyle
        /// yerleşik System.Drawing.Drawing2D.GraphicsPath ve GraphicsPathIterator üzerinden kapalı CadPolyline konturlarına patlatır.
        /// </summary>
        public List<CadPolyline> ExplodeText(CadText textEntity)
        {
            var contours = new List<CadPolyline>();
            if (textEntity == null || string.IsNullOrWhiteSpace(textEntity.Text) || textEntity.Height <= 1e-4)
                return contours;

            using (FontFamily family = ResolveFontFamily(textEntity.FontFamily))
            using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;

                FontStyle style = ResolveSupportedStyle(family, textEntity.IsBold, textEntity.IsItalic);

                // Büyük harf yüksekliğini (Cap Height) ve taban çizgisini (Baseline) referans 'H' üzerinden ölç
                float capHeightGdi;
                float baselineYGdi;
                using (var refPath = new GraphicsPath())
                {
                    refPath.AddString("H", family, (int)style, ReferenceEmSize, new PointF(0f, 0f), format);
                    RectangleF refBounds = refPath.GetBounds();
                    if (refBounds.Height > 1f)
                    {
                        capHeightGdi = refBounds.Height;
                        baselineYGdi = refBounds.Bottom;
                    }
                    else
                    {
                        int em = family.GetEmHeight(style);
                        int asc = family.GetCellAscent(style);
                        baselineYGdi = ReferenceEmSize * asc / Math.Max(1, em);
                        capHeightGdi = baselineYGdi * 0.78f;
                    }
                }

                using (var textPath = new GraphicsPath())
                {
                    double spacing = Math.Max(0.2, textEntity.LetterSpacing);

                    if (Math.Abs(spacing - 1.0) <= 1e-4)
                    {
                        textPath.AddString(
                            textEntity.Text,
                            family,
                            (int)style,
                            ReferenceEmSize,
                            new PointF(0f, 0f),
                            format);
                    }
                    else
                    {
                        // Harf aralığı (LetterSpacing != 1.0): her karakteri ölçülen ilerleme * LetterSpacing ile yerleştir
                        using (var measureBmp = new Bitmap(1, 1))
                        using (var g = Graphics.FromImage(measureBmp))
                        using (var measureFont = new Font(family, ReferenceEmSize, style, GraphicsUnit.World))
                        {
                            float cursorX = 0f;
                            string content = textEntity.Text;
                            for (int i = 0; i < content.Length; i++)
                            {
                                string chStr = content[i].ToString();
                                if (!char.IsWhiteSpace(content[i]))
                                {
                                    textPath.AddString(chStr, family, (int)style, ReferenceEmSize, new PointF(cursorX, 0f), format);
                                }

                                float charAdv;
                                if (content[i] == ' ')
                                {
                                    charAdv = ReferenceEmSize * 0.30f;
                                }
                                else
                                {
                                    SizeF sz = g.MeasureString(chStr, measureFont, PointF.Empty, format);
                                    charAdv = Math.Max(ReferenceEmSize * 0.15f, sz.Width);
                                }

                                cursorX += (float)(charAdv * spacing);
                            }
                        }
                    }

                    if (textPath.PointCount == 0)
                        return contours;

                    double s = textEntity.Height / capHeightGdi;
                    double rad = textEntity.Rotation * Math.PI / 180.0;
                    double cos = Math.Cos(rad);
                    double sin = Math.Sin(rad);

                    float m11 = (float)(s * cos);
                    float m12 = (float)(s * sin);
                    float m21 = (float)(s * sin);
                    float m22 = (float)(-s * cos);
                    float dx = (float)(textEntity.Position.X - s * baselineYGdi * sin);
                    float dy = (float)(textEntity.Position.Y + s * baselineYGdi * cos);

                    float flatness = (float)Math.Max(0.002, Math.Min(0.08, textEntity.Height * 0.002));

                    using (var worldMatrix = new Matrix(m11, m12, m21, m22, dx, dy))
                    {
                        textPath.Flatten(worldMatrix, flatness);
                    }

                    using (var iterator = new GraphicsPathIterator(textPath))
                    using (var subPath = new GraphicsPath())
                    {
                        while (iterator.NextSubpath(subPath, out bool isClosed) > 0)
                        {
                            if (subPath.PointCount >= 3)
                            {
                                PointF[] pts = subPath.PathPoints;
                                var vertices = BuildCleanClosedVertices(pts);
                                if (vertices.Count >= 3)
                                {
                                    var poly = new CadPolyline(vertices, isClosed: isClosed || true)
                                    {
                                        Layer = textEntity.Layer,
                                        Color = textEntity.Color,
                                        LineType = textEntity.LineType
                                    };
                                    contours.Add(poly);
                                }
                            }
                            subPath.Reset();
                        }
                    }
                }
            }

            return contours;
        }

        private static FontStyle ResolveSupportedStyle(FontFamily family, bool bold, bool italic)
        {
            FontStyle desired = FontStyle.Regular;
            if (bold) desired |= FontStyle.Bold;
            if (italic) desired |= FontStyle.Italic;

            if (family.IsStyleAvailable(desired))
                return desired;
            if (bold && family.IsStyleAvailable(FontStyle.Bold))
                return FontStyle.Bold;
            if (italic && family.IsStyleAvailable(FontStyle.Italic))
                return FontStyle.Italic;
            if (family.IsStyleAvailable(FontStyle.Regular))
                return FontStyle.Regular;

            foreach (FontStyle candidate in new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic })
            {
                if (family.IsStyleAvailable(candidate))
                    return candidate;
            }
            return FontStyle.Regular;
        }

        private static List<PolylineVertex> BuildCleanClosedVertices(PointF[] rawPoints)
        {
            const double minSegDist = 1e-4;
            var list = new List<PolylineVertex>(rawPoints.Length);

            for (int i = 0; i < rawPoints.Length; i++)
            {
                Point2D candidate = new Point2D(rawPoints[i].X, rawPoints[i].Y);
                if (list.Count == 0 || list[list.Count - 1].Position.DistanceTo(candidate) > minSegDist)
                {
                    list.Add(new PolylineVertex(candidate, 0.0));
                }
            }

            if (list.Count >= 3 && list[0].Position.DistanceTo(list[list.Count - 1].Position) <= minSegDist * 2.0)
            {
                list.RemoveAt(list.Count - 1);
            }

            return list;
        }

        private static FontFamily ResolveFontFamily(string requestedName)
        {
            if (!string.IsNullOrWhiteSpace(requestedName))
            {
                try
                {
                    return new FontFamily(requestedName);
                }
                catch
                {
                }
            }

            try
            {
                return new FontFamily("Arial");
            }
            catch
            {
                return new FontFamily(System.Drawing.Text.GenericFontFamilies.SansSerif);
            }
        }
    }
}
