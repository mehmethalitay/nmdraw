using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.IO
{
    /// <summary>
    /// Vektörel SVG (1:1 mm İçe & Dışa Aktarma) ve Vektörel PDF (SkiaSharp SKDocument.CreatePdf) Servisi.
    /// </summary>
    public class SvgPdfService
    {
        private struct Affine2D
        {
            public double A, C, E;
            public double B, D, F;

            public static Affine2D Identity => new Affine2D { A = 1.0, D = 1.0 };

            public Point2D Apply(double x, double y)
            {
                return new Point2D(A * x + C * y + E, B * x + D * y + F);
            }

            public double UniformScale => Math.Sqrt(Math.Max(1e-12, Math.Abs(A * D - B * C)));

            public bool IsUniformConformal
            {
                get
                {
                    double len1 = Math.Sqrt(A * A + B * B);
                    double len2 = Math.Sqrt(C * C + D * D);
                    double dot = A * C + B * D;
                    return Math.Abs(len1 - len2) <= 1e-4 * Math.Max(1.0, len1) && Math.Abs(dot) <= 1e-4 * Math.Max(1.0, len1 * len2);
                }
            }

            public static Affine2D Multiply(Affine2D lhs, Affine2D rhs)
            {
                return new Affine2D
                {
                    A = lhs.A * rhs.A + lhs.C * rhs.B,
                    C = lhs.A * rhs.C + lhs.C * rhs.D,
                    E = lhs.A * rhs.E + lhs.C * rhs.F + lhs.E,
                    B = lhs.B * rhs.A + lhs.D * rhs.B,
                    D = lhs.B * rhs.C + lhs.D * rhs.D,
                    F = lhs.B * rhs.E + lhs.D * rhs.F + lhs.F
                };
            }
        }

        private static readonly Regex RxTransformFunc = new Regex(
            @"([a-zA-Z]+)\s*\(([^)]*)\)",
            RegexOptions.Compiled);

        private static readonly Regex RxPathToken = new Regex(
            @"[MmLlHhVvCcSsQqTtAaZz]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?",
            RegexOptions.Compiled);

        #region 1. SVG İçe Aktarma (Dosya veya Pano XML Metni)

        public List<CadEntity> LoadSvgEntities(string filePath)
        {
            string xml = File.ReadAllText(filePath, Encoding.UTF8);
            return ParseSvgContent(xml);
        }

        public int LoadSvgIntoDocument(string filePath, CadDocument document)
        {
            var entities = LoadSvgEntities(filePath);
            document.InitializeDefaultLayers();
            document.LoadEntitiesDirect(entities);
            document.CurrentFilePath = null; // Ana kayıt formatı DXF kalsın
            document.IsModified = true;
            return entities.Count;
        }

        public List<CadEntity> ParseSvgContent(string svgXml)
        {
            var output = new List<CadEntity>();
            if (string.IsNullOrWhiteSpace(svgXml))
                return output;

            XDocument xdoc;
            try
            {
                xdoc = XDocument.Parse(svgXml, LoadOptions.None);
            }
            catch
            {
                return output;
            }

            XElement root = xdoc.Root;
            if (root == null) return output;

            DetermineSvgScaleAndHeight(root, out double scaleToMm, out double svgDocHeightUser);

            // SVG Y ekseni aşağı yönlüdür; CAD Y ekseni yukarı yönlü olduğu için Y eksenini çevir
            var rootMatrix = new Affine2D
            {
                A = scaleToMm,
                C = 0.0,
                E = 0.0,
                B = 0.0,
                D = -scaleToMm,
                F = svgDocHeightUser * scaleToMm
            };

            WalkSvgElement(root, rootMatrix, CadColor.ByLayer, output);
            return output;
        }

        private static void DetermineSvgScaleAndHeight(XElement svgRoot, out double scaleToMm, out double docHeightUser)
        {
            scaleToMm = 25.4 / 96.0; // Standart 96 DPI CSS px -> mm
            docHeightUser = 297.0 / scaleToMm;

            string vbAttr = (string)svgRoot.Attribute("viewBox");
            string wAttr = (string)svgRoot.Attribute("width");
            string hAttr = (string)svgRoot.Attribute("height");

            double vbMinY = 0.0;
            double vbW = 0.0;
            double vbH = 0.0;
            bool hasVb = false;

            if (!string.IsNullOrWhiteSpace(vbAttr))
            {
                double[] nums = ParseNumberList(vbAttr);
                if (nums.Length >= 4 && nums[2] > 1e-6 && nums[3] > 1e-6)
                {
                    vbMinY = nums[1];
                    vbW = nums[2];
                    vbH = nums[3];
                    hasVb = true;
                    docHeightUser = vbMinY + vbH;
                }
            }

            if (TryParseSvgLengthToMm(wAttr, out double widthMm, out bool wHasPhysicalUnit) && widthMm > 1e-6)
            {
                if (hasVb)
                    scaleToMm = widthMm / vbW;
                else if (wHasPhysicalUnit)
                    scaleToMm = widthMm / Math.Max(1e-6, ParseLeadingDouble(wAttr, 1.0));
            }

            if (TryParseSvgLengthToMm(hAttr, out double heightMm, out _) && heightMm > 1e-6 && !hasVb)
            {
                docHeightUser = heightMm / Math.Max(1e-6, scaleToMm);
            }
        }

        private static void WalkSvgElement(XElement el, Affine2D parentMatrix, CadColor inheritedColor, List<CadEntity> output)
        {
            string localName = el.Name.LocalName;
            if (string.Equals(localName, "defs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(localName, "style", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(localName, "clipPath", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(localName, "mask", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Affine2D curMatrix = parentMatrix;
            string tfAttr = (string)el.Attribute("transform");
            if (!string.IsNullOrWhiteSpace(tfAttr))
            {
                curMatrix = Affine2D.Multiply(parentMatrix, ParseSvgTransform(tfAttr));
            }

            CadColor color = ResolveSvgColor(el, inheritedColor);

            switch (localName.ToLowerInvariant())
            {
                case "g":
                case "svg":
                case "a":
                    foreach (var child in el.Elements())
                        WalkSvgElement(child, curMatrix, color, output);
                    break;

                case "line":
                {
                    double x1 = ParseLeadingDouble((string)el.Attribute("x1"), 0.0);
                    double y1 = ParseLeadingDouble((string)el.Attribute("y1"), 0.0);
                    double x2 = ParseLeadingDouble((string)el.Attribute("x2"), 0.0);
                    double y2 = ParseLeadingDouble((string)el.Attribute("y2"), 0.0);
                    Point2D p1 = curMatrix.Apply(x1, y1);
                    Point2D p2 = curMatrix.Apply(x2, y2);
                    if (p1.DistanceTo(p2) > 1e-5)
                        output.Add(new CadLine(p1, p2) { Color = color });
                    break;
                }

                case "rect":
                {
                    double x = ParseLeadingDouble((string)el.Attribute("x"), 0.0);
                    double y = ParseLeadingDouble((string)el.Attribute("y"), 0.0);
                    double w = ParseLeadingDouble((string)el.Attribute("width"), 0.0);
                    double h = ParseLeadingDouble((string)el.Attribute("height"), 0.0);
                    if (w > 1e-5 && h > 1e-5)
                    {
                        var verts = new List<PolylineVertex>
                        {
                            new PolylineVertex(curMatrix.Apply(x, y), 0.0),
                            new PolylineVertex(curMatrix.Apply(x + w, y), 0.0),
                            new PolylineVertex(curMatrix.Apply(x + w, y + h), 0.0),
                            new PolylineVertex(curMatrix.Apply(x, y + h), 0.0)
                        };
                        output.Add(new CadPolyline(verts, isClosed: true) { Color = color });
                    }
                    break;
                }

                case "circle":
                {
                    double cx = ParseLeadingDouble((string)el.Attribute("cx"), 0.0);
                    double cy = ParseLeadingDouble((string)el.Attribute("cy"), 0.0);
                    double r = ParseLeadingDouble((string)el.Attribute("r"), 0.0);
                    if (r > 1e-5)
                    {
                        if (curMatrix.IsUniformConformal)
                        {
                            Point2D c = curMatrix.Apply(cx, cy);
                            output.Add(new CadCircle(c, r * curMatrix.UniformScale) { Color = color });
                        }
                        else
                        {
                            output.Add(SampleTransformedEllipse(cx, cy, r, r, curMatrix, color));
                        }
                    }
                    break;
                }

                case "ellipse":
                {
                    double cx = ParseLeadingDouble((string)el.Attribute("cx"), 0.0);
                    double cy = ParseLeadingDouble((string)el.Attribute("cy"), 0.0);
                    double rx = ParseLeadingDouble((string)el.Attribute("rx"), 0.0);
                    double ry = ParseLeadingDouble((string)el.Attribute("ry"), 0.0);
                    if (rx > 1e-5 && ry > 1e-5)
                    {
                        if (Math.Abs(rx - ry) <= 1e-5 && curMatrix.IsUniformConformal)
                        {
                            output.Add(new CadCircle(curMatrix.Apply(cx, cy), rx * curMatrix.UniformScale) { Color = color });
                        }
                        else
                        {
                            output.Add(SampleTransformedEllipse(cx, cy, rx, ry, curMatrix, color));
                        }
                    }
                    break;
                }

                case "polyline":
                case "polygon":
                {
                    bool closed = string.Equals(localName, "polygon", StringComparison.OrdinalIgnoreCase);
                    double[] coords = ParseNumberList((string)el.Attribute("points"));
                    if (coords.Length >= 4)
                    {
                        var verts = new List<PolylineVertex>(coords.Length / 2);
                        for (int i = 0; i + 1 < coords.Length; i += 2)
                        {
                            Point2D pt = curMatrix.Apply(coords[i], coords[i + 1]);
                            if (verts.Count == 0 || verts[verts.Count - 1].Position.DistanceTo(pt) > 1e-5)
                                verts.Add(new PolylineVertex(pt, 0.0));
                        }
                        if (closed && verts.Count >= 3 && verts[0].Position.DistanceTo(verts[verts.Count - 1].Position) <= 1e-5)
                            verts.RemoveAt(verts.Count - 1);

                        if (verts.Count >= 2)
                            output.Add(new CadPolyline(verts, closed) { Color = color });
                    }
                    break;
                }

                case "path":
                {
                    string d = (string)el.Attribute("d");
                    if (!string.IsNullOrWhiteSpace(d))
                        ParseSvgPathData(d, curMatrix, color, output);
                    break;
                }

                case "text":
                {
                    string content = el.Value?.Trim();
                    if (!string.IsNullOrEmpty(content))
                    {
                        double x = ParseLeadingDouble((string)el.Attribute("x"), 0.0);
                        double y = ParseLeadingDouble((string)el.Attribute("y"), 0.0);
                        double fontSize = ParseLeadingDouble((string)el.Attribute("font-size"), 12.0);
                        Point2D pos = curMatrix.Apply(x, y);
                        double hMm = Math.Max(0.5, fontSize * curMatrix.UniformScale * 0.75);
                        output.Add(new CadText(pos, content, hMm, 0.0) { Color = color });
                    }
                    break;
                }
            }
        }

        private static CadPolyline SampleTransformedEllipse(double cx, double cy, double rx, double ry, Affine2D mat, CadColor color)
        {
            double approxPerimMm = Math.PI * (3.0 * (rx + ry) - Math.Sqrt((3.0 * rx + ry) * (rx + 3.0 * ry))) * mat.UniformScale;
            int steps = Math.Max(32, Math.Min(192, (int)Math.Ceiling(approxPerimMm / 1.5)));
            var verts = new List<PolylineVertex>(steps);
            for (int i = 0; i < steps; i++)
            {
                double ang = (2.0 * Math.PI * i) / steps;
                verts.Add(new PolylineVertex(mat.Apply(cx + rx * Math.Cos(ang), cy + ry * Math.Sin(ang)), 0.0));
            }
            return new CadPolyline(verts, isClosed: true) { Color = color };
        }

        private static void ParseSvgPathData(string d, Affine2D mat, CadColor color, List<CadEntity> output)
        {
            MatchCollection matches = RxPathToken.Matches(d);
            if (matches.Count == 0) return;

            var tokens = new List<string>(matches.Count);
            for (int i = 0; i < matches.Count; i++)
                tokens.Add(matches[i].Value);

            int idx = 0;
            char cmd = '\0';
            double curX = 0.0, curY = 0.0;
            double subStartX = 0.0, subStartY = 0.0;
            double lastCtrlX = 0.0, lastCtrlY = 0.0;
            char prevCmd = '\0';

            var currentSubpath = new List<PolylineVertex>();

            void FlushSubpath(bool closed)
            {
                if (closed && currentSubpath.Count >= 3 &&
                    currentSubpath[0].Position.DistanceTo(currentSubpath[currentSubpath.Count - 1].Position) <= 1e-4)
                {
                    currentSubpath.RemoveAt(currentSubpath.Count - 1);
                }

                if (currentSubpath.Count == 2 && !closed && Math.Abs(currentSubpath[0].Bulge) <= 1e-6)
                {
                    if (currentSubpath[0].Position.DistanceTo(currentSubpath[1].Position) > 1e-5)
                        output.Add(new CadLine(currentSubpath[0].Position, currentSubpath[1].Position) { Color = color });
                }
                else if (currentSubpath.Count >= 2)
                {
                    output.Add(new CadPolyline(new List<PolylineVertex>(currentSubpath), closed) { Color = color });
                }

                currentSubpath.Clear();
            }

            void EnsureStarted(double sx, double sy)
            {
                if (currentSubpath.Count == 0)
                    currentSubpath.Add(new PolylineVertex(mat.Apply(sx, sy), 0.0));
            }

            void AddWorldPoint(Point2D wpt, double prevSegBulge = 0.0)
            {
                if (currentSubpath.Count > 0)
                {
                    int last = currentSubpath.Count - 1;
                    if (currentSubpath[last].Position.DistanceTo(wpt) <= 1e-5)
                        return;
                    if (Math.Abs(prevSegBulge) > 1e-6)
                        currentSubpath[last] = new PolylineVertex(currentSubpath[last].Position, prevSegBulge);
                }
                currentSubpath.Add(new PolylineVertex(wpt, 0.0));
            }

            bool HasNextNumber()
            {
                if (idx >= tokens.Count) return false;
                char c = tokens[idx][0];
                return char.IsDigit(c) || c == '-' || c == '+' || c == '.';
            }

            double NextDouble()
            {
                if (idx >= tokens.Count) return 0.0;
                double.TryParse(tokens[idx++], NumberStyles.Float, CultureInfo.InvariantCulture, out double v);
                return v;
            }

            while (idx < tokens.Count)
            {
                if (char.IsLetter(tokens[idx][0]))
                {
                    cmd = tokens[idx++][0];
                }
                else if (cmd == '\0')
                {
                    break;
                }

                bool rel = char.IsLower(cmd);
                char upper = char.ToUpperInvariant(cmd);

                if (upper == 'Z')
                {
                    FlushSubpath(closed: true);
                    curX = subStartX;
                    curY = subStartY;
                    prevCmd = cmd;
                    continue;
                }

                if (upper == 'M')
                {
                    FlushSubpath(closed: false);
                    double x = NextDouble() + (rel ? curX : 0.0);
                    double y = NextDouble() + (rel ? curY : 0.0);
                    curX = subStartX = x;
                    curY = subStartY = y;
                    currentSubpath.Add(new PolylineVertex(mat.Apply(curX, curY), 0.0));
                    prevCmd = cmd;
                    cmd = rel ? 'l' : 'L';
                    continue;
                }

                do
                {
                    switch (upper)
                    {
                        case 'L':
                        {
                            EnsureStarted(curX, curY);
                            double x = NextDouble() + (rel ? curX : 0.0);
                            double y = NextDouble() + (rel ? curY : 0.0);
                            curX = x; curY = y;
                            AddWorldPoint(mat.Apply(curX, curY));
                            break;
                        }

                        case 'H':
                        {
                            EnsureStarted(curX, curY);
                            curX = NextDouble() + (rel ? curX : 0.0);
                            AddWorldPoint(mat.Apply(curX, curY));
                            break;
                        }

                        case 'V':
                        {
                            EnsureStarted(curX, curY);
                            curY = NextDouble() + (rel ? curY : 0.0);
                            AddWorldPoint(mat.Apply(curX, curY));
                            break;
                        }

                        case 'C':
                        case 'S':
                        {
                            EnsureStarted(curX, curY);
                            double x1, y1;
                            if (upper == 'S')
                            {
                                char pu = char.ToUpperInvariant(prevCmd);
                                if (pu == 'C' || pu == 'S')
                                {
                                    x1 = 2.0 * curX - lastCtrlX;
                                    y1 = 2.0 * curY - lastCtrlY;
                                }
                                else
                                {
                                    x1 = curX; y1 = curY;
                                }
                            }
                            else
                            {
                                x1 = NextDouble() + (rel ? curX : 0.0);
                                y1 = NextDouble() + (rel ? curY : 0.0);
                            }

                            double x2 = NextDouble() + (rel ? curX : 0.0);
                            double y2 = NextDouble() + (rel ? curY : 0.0);
                            double x3 = NextDouble() + (rel ? curX : 0.0);
                            double y3 = NextDouble() + (rel ? curY : 0.0);

                            SampleCubicBezierToWorld(
                                mat.Apply(curX, curY),
                                mat.Apply(x1, y1),
                                mat.Apply(x2, y2),
                                mat.Apply(x3, y3),
                                currentSubpath);

                            lastCtrlX = x2; lastCtrlY = y2;
                            curX = x3; curY = y3;
                            break;
                        }

                        case 'Q':
                        case 'T':
                        {
                            EnsureStarted(curX, curY);
                            double qx, qy;
                            if (upper == 'T')
                            {
                                char pu = char.ToUpperInvariant(prevCmd);
                                if (pu == 'Q' || pu == 'T')
                                {
                                    qx = 2.0 * curX - lastCtrlX;
                                    qy = 2.0 * curY - lastCtrlY;
                                }
                                else
                                {
                                    qx = curX; qy = curY;
                                }
                            }
                            else
                            {
                                qx = NextDouble() + (rel ? curX : 0.0);
                                qy = NextDouble() + (rel ? curY : 0.0);
                            }

                            double ex = NextDouble() + (rel ? curX : 0.0);
                            double ey = NextDouble() + (rel ? curY : 0.0);

                            // Kuadratik Bezier -> eşdeğer Kübik Bezier kontrol noktaları
                            double c1x = curX + (2.0 / 3.0) * (qx - curX);
                            double c1y = curY + (2.0 / 3.0) * (qy - curY);
                            double c2x = ex + (2.0 / 3.0) * (qx - ex);
                            double c2y = ey + (2.0 / 3.0) * (qy - ey);

                            SampleCubicBezierToWorld(
                                mat.Apply(curX, curY),
                                mat.Apply(c1x, c1y),
                                mat.Apply(c2x, c2y),
                                mat.Apply(ex, ey),
                                currentSubpath);

                            lastCtrlX = qx; lastCtrlY = qy;
                            curX = ex; curY = ey;
                            break;
                        }

                        case 'A':
                        {
                            EnsureStarted(curX, curY);
                            double rx = Math.Abs(NextDouble());
                            double ry = Math.Abs(NextDouble());
                            double xAxisRot = NextDouble();
                            bool largeArc = Math.Abs(NextDouble()) > 0.5;
                            bool sweepFlag = Math.Abs(NextDouble()) > 0.5;
                            double ex = NextDouble() + (rel ? curX : 0.0);
                            double ey = NextDouble() + (rel ? curY : 0.0);

                            AppendSvgArcToSubpath(curX, curY, rx, ry, xAxisRot, largeArc, sweepFlag, ex, ey, mat, AddWorldPoint);
                            curX = ex; curY = ey;
                            break;
                        }

                        default:
                            idx = tokens.Count;
                            break;
                    }

                    prevCmd = cmd;
                }
                while (HasNextNumber());
            }

            FlushSubpath(closed: false);
        }

        private static void SampleCubicBezierToWorld(
            Point2D p0,
            Point2D p1,
            Point2D p2,
            Point2D p3,
            List<PolylineVertex> vertices,
            int depth = 0)
        {
            double chord = p0.DistanceTo(p3);
            if (depth >= 8 || chord <= 1e-4)
            {
                if (vertices.Count == 0 || vertices[vertices.Count - 1].Position.DistanceTo(p3) > 1e-5)
                    vertices.Add(new PolylineVertex(p3, 0.0));
                return;
            }

            // Düzlük kontrolü (0.025 mm tolerans)
            GeometryMath.DistancePointToSegment(p1, p0, p3, out _);
            double d1 = DistancePointToLineInfinite(p1, p0, p3);
            double d2 = DistancePointToLineInfinite(p2, p0, p3);

            if (Math.Max(d1, d2) <= 0.025)
            {
                if (vertices.Count == 0 || vertices[vertices.Count - 1].Position.DistanceTo(p3) > 1e-5)
                    vertices.Add(new PolylineVertex(p3, 0.0));
                return;
            }

            // Tek dairesel yay (Bulge) ile < 0.02 mm hassasiyette temsil edilebiliyorsa minimum segmentle yay bas!
            Point2D midBez = EvalCubic(p0, p1, p2, p3, 0.5);
            Point2D q1Bez = EvalCubic(p0, p1, p2, p3, 0.25);
            Point2D q3Bez = EvalCubic(p0, p1, p2, p3, 0.75);
            if (GeometryMath.TryArcFrom3Points(p0, midBez, p3, out Point2D arcC, out double arcR, out double sDeg, out double eDeg))
            {
                double e1 = GeometryMath.DistancePointToArc(q1Bez, arcC, arcR, sDeg, eDeg, out _);
                double e3 = GeometryMath.DistancePointToArc(q3Bez, arcC, arcR, sDeg, eDeg, out _);
                if (Math.Max(e1, e3) <= 0.02 && vertices.Count > 0)
                {
                    double bulge = GripManager.ComputeBulgeThroughPoint(p0, p3, midBez);
                    if (Math.Abs(bulge) > 1e-6)
                    {
                        int lastIdx = vertices.Count - 1;
                        vertices[lastIdx] = new PolylineVertex(vertices[lastIdx].Position, bulge);
                        vertices.Add(new PolylineVertex(p3, 0.0));
                        return;
                    }
                }
            }

            // De Casteljau alt-bölümleme
            Point2D p01 = Point2D.Midpoint(p0, p1);
            Point2D p12 = Point2D.Midpoint(p1, p2);
            Point2D p23 = Point2D.Midpoint(p2, p3);
            Point2D p012 = Point2D.Midpoint(p01, p12);
            Point2D p123 = Point2D.Midpoint(p12, p23);
            Point2D mid = Point2D.Midpoint(p012, p123);

            SampleCubicBezierToWorld(p0, p01, p012, mid, vertices, depth + 1);
            SampleCubicBezierToWorld(mid, p123, p23, p3, vertices, depth + 1);
        }

        private static Point2D EvalCubic(Point2D p0, Point2D p1, Point2D p2, Point2D p3, double t)
        {
            double u = 1.0 - t;
            double b0 = u * u * u;
            double b1 = 3.0 * u * u * t;
            double b2 = 3.0 * u * t * t;
            double b3 = t * t * t;
            return new Point2D(
                b0 * p0.X + b1 * p1.X + b2 * p2.X + b3 * p3.X,
                b0 * p0.Y + b1 * p1.Y + b2 * p2.Y + b3 * p3.Y);
        }

        private static double DistancePointToLineInfinite(Point2D p, Point2D a, Point2D b)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-12) return p.DistanceTo(a);
            return Math.Abs((p.X - a.X) * dy - (p.Y - a.Y) * dx) / len;
        }

        private static void AppendSvgArcToSubpath(
            double x1, double y1,
            double rx, double ry,
            double phiDeg,
            bool largeArc,
            bool sweepFlag,
            double x2, double y2,
            Affine2D mat,
            Action<Point2D, double> addPointWithBulge)
        {
            if (rx <= 1e-6 || ry <= 1e-6 || (Math.Abs(x1 - x2) <= 1e-7 && Math.Abs(y1 - y2) <= 1e-7))
            {
                addPointWithBulge(mat.Apply(x2, y2), 0.0);
                return;
            }

            // W3C SVG F.6.5 Endpoint -> Center parametrizasyonu
            double phi = phiDeg * Math.PI / 180.0;
            double cosPhi = Math.Cos(phi);
            double sinPhi = Math.Sin(phi);

            double dx2 = (x1 - x2) * 0.5;
            double dy2 = (y1 - y2) * 0.5;
            double x1p = cosPhi * dx2 + sinPhi * dy2;
            double y1p = -sinPhi * dx2 + cosPhi * dy2;

            double lambda = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry);
            if (lambda > 1.0)
            {
                double s = Math.Sqrt(lambda);
                rx *= s;
                ry *= s;
            }

            double rxSq = rx * rx;
            double rySq = ry * ry;
            double x1pSq = x1p * x1p;
            double y1pSq = y1p * y1p;

            double num = Math.Max(0.0, rxSq * rySq - rxSq * y1pSq - rySq * x1pSq);
            double den = Math.Max(1e-12, rxSq * y1pSq + rySq * x1pSq);
            double root = Math.Sqrt(num / den) * (largeArc == sweepFlag ? -1.0 : 1.0);

            double cxp = root * (rx * y1p / ry);
            double cyp = root * (-ry * x1p / rx);

            double cx = cosPhi * cxp - sinPhi * cyp + (x1 + x2) * 0.5;
            double cy = sinPhi * cxp + cosPhi * cyp + (y1 + y2) * 0.5;

            double theta1 = Math.Atan2((y1p - cyp) / ry, (x1p - cxp) / rx);
            double dTheta = Math.Atan2((-y1p - cyp) / ry, (-x1p - cxp) / rx) - theta1;

            if (!sweepFlag && dTheta > 0) dTheta -= 2.0 * Math.PI;
            else if (sweepFlag && dTheta < 0) dTheta += 2.0 * Math.PI;

            if (Math.Abs(rx - ry) <= 1e-4 && mat.IsUniformConformal)
            {
                double midAng = theta1 + dTheta * 0.5;
                double mx = cx + cosPhi * rx * Math.Cos(midAng) - sinPhi * ry * Math.Sin(midAng);
                double my = cy + sinPhi * rx * Math.Cos(midAng) + cosPhi * ry * Math.Sin(midAng);
                Point2D wStart = mat.Apply(x1, y1);
                Point2D wMid = mat.Apply(mx, my);
                Point2D wEnd = mat.Apply(x2, y2);
                double bulge = GripManager.ComputeBulgeThroughPoint(wStart, wEnd, wMid);
                addPointWithBulge(wEnd, bulge);
                return;
            }

            int steps = Math.Max(12, Math.Min(96, (int)Math.Ceiling(Math.Abs(dTheta) / (Math.PI / 24.0))));
            for (int i = 1; i <= steps; i++)
            {
                double ang = theta1 + (dTheta * i) / steps;
                double px = cx + cosPhi * rx * Math.Cos(ang) - sinPhi * ry * Math.Sin(ang);
                double py = cy + sinPhi * rx * Math.Cos(ang) + cosPhi * ry * Math.Sin(ang);
                addPointWithBulge(mat.Apply(px, py), 0.0);
            }
        }

        private static Affine2D ParseSvgTransform(string tf)
        {
            Affine2D result = Affine2D.Identity;
            foreach (Match m in RxTransformFunc.Matches(tf))
            {
                string fn = m.Groups[1].Value.ToLowerInvariant();
                double[] a = ParseNumberList(m.Groups[2].Value);
                Affine2D local = Affine2D.Identity;

                switch (fn)
                {
                    case "matrix":
                        if (a.Length >= 6)
                            local = new Affine2D { A = a[0], B = a[1], C = a[2], D = a[3], E = a[4], F = a[5] };
                        break;

                    case "translate":
                        if (a.Length >= 1)
                            local = new Affine2D { A = 1, D = 1, E = a[0], F = a.Length >= 2 ? a[1] : 0.0 };
                        break;

                    case "scale":
                        if (a.Length >= 1)
                        {
                            double sx = a[0];
                            double sy = a.Length >= 2 ? a[1] : sx;
                            local = new Affine2D { A = sx, D = sy };
                        }
                        break;

                    case "rotate":
                        if (a.Length >= 1)
                        {
                            double rad = a[0] * Math.PI / 180.0;
                            double cos = Math.Cos(rad);
                            double sin = Math.Sin(rad);
                            double rcx = a.Length >= 3 ? a[1] : 0.0;
                            double rcy = a.Length >= 3 ? a[2] : 0.0;
                            local = new Affine2D
                            {
                                A = cos,
                                B = sin,
                                C = -sin,
                                D = cos,
                                E = rcx - cos * rcx + sin * rcy,
                                F = rcy - sin * rcx - cos * rcy
                            };
                        }
                        break;
                }

                result = Affine2D.Multiply(result, local);
            }
            return result;
        }

        private static CadColor ResolveSvgColor(XElement el, CadColor fallback)
        {
            string stroke = (string)el.Attribute("stroke");
            string style = (string)el.Attribute("style");
            if (!string.IsNullOrWhiteSpace(style))
            {
                var m = Regex.Match(style, @"stroke\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
                if (m.Success) stroke = m.Groups[1].Value.Trim();
            }

            if (!string.IsNullOrWhiteSpace(stroke) && !string.Equals(stroke, "none", StringComparison.OrdinalIgnoreCase))
            {
                if (SKColor.TryParse(stroke, out SKColor skc))
                {
                    if (skc.Red < 30 && skc.Green < 30 && skc.Blue < 30)
                        return CadColor.White; // Siyah çizgileri koyu CAD ekranında görünür beyaz/ACI 7 yap
                    return CadColor.FromRgb(skc.Red, skc.Green, skc.Blue);
                }
            }
            return fallback;
        }

        private static double[] ParseNumberList(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return Array.Empty<double>();
            var matches = Regex.Matches(s, @"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?");
            var arr = new double[matches.Count];
            for (int i = 0; i < matches.Count; i++)
                double.TryParse(matches[i].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out arr[i]);
            return arr;
        }

        private static double ParseLeadingDouble(string s, double fallback)
        {
            if (string.IsNullOrWhiteSpace(s)) return fallback;
            var m = Regex.Match(s, @"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?");
            if (m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return v;
            return fallback;
        }

        private static bool TryParseSvgLengthToMm(string raw, out double mm, out bool hasPhysicalUnit)
        {
            mm = 0.0;
            hasPhysicalUnit = false;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().ToLowerInvariant();
            if (s.EndsWith("%")) return false;

            double val = ParseLeadingDouble(s, double.NaN);
            if (double.IsNaN(val)) return false;

            if (s.EndsWith("mm")) { mm = val; hasPhysicalUnit = true; return true; }
            if (s.EndsWith("cm")) { mm = val * 10.0; hasPhysicalUnit = true; return true; }
            if (s.EndsWith("in")) { mm = val * 25.4; hasPhysicalUnit = true; return true; }
            if (s.EndsWith("pt")) { mm = val * (25.4 / 72.0); hasPhysicalUnit = true; return true; }
            if (s.EndsWith("pc")) { mm = val * (25.4 / 6.0); hasPhysicalUnit = true; return true; }
            mm = val * (25.4 / 96.0);
            return true;
        }

        #endregion

        #region 2. SVG Dışa Aktarma (1:1 mm Kalibrasyonlu)

        public void SaveSvg(string filePath, CadDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            BoundingBox2D ext = document.GetExtents();
            if (ext.IsEmpty)
                ext = new BoundingBox2D(0, 0, 100, 100);

            const double pad = 2.0;
            double minX = ext.MinX - pad;
            double maxY = ext.MaxY + pad;
            double widthMm = Math.Max(1.0, ext.Width + pad * 2.0);
            double heightMm = Math.Max(1.0, ext.Height + pad * 2.0);

            double SvgX(double wx) => wx - minX;
            double SvgY(double wy) => maxY - wy;
            string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

            var sb = new StringBuilder(Math.Max(4096, document.Entities.Count * 96));
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{0}mm\" height=\"{1}mm\" viewBox=\"0 0 {0} {1}\">\n",
                F(widthMm),
                F(heightMm));
            sb.AppendLine("  <g fill=\"none\" stroke-width=\"0.25\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");

            for (int i = 0; i < document.Entities.Count; i++)
            {
                var ent = document.Entities[i];
                if (!document.IsLayerVisible(ent.Layer))
                    continue;

                CadColor c = document.ResolveEntityColor(ent);
                // Beyaz çizgileri açık zeminli SVG görüntüleyicilerde görünür koyu gri/siyah olarak yaz
                string hex = (c.R > 235 && c.G > 235 && c.B > 235)
                    ? "#111827"
                    : string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);

                switch (ent)
                {
                    case CadLine line:
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "    <line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"{4}\" />\n",
                            F(SvgX(line.Start.X)), F(SvgY(line.Start.Y)),
                            F(SvgX(line.End.X)), F(SvgY(line.End.Y)), hex);
                        break;

                    case CadCircle circle:
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "    <circle cx=\"{0}\" cy=\"{1}\" r=\"{2}\" stroke=\"{3}\" />\n",
                            F(SvgX(circle.Center.X)), F(SvgY(circle.Center.Y)), F(circle.Radius), hex);
                        break;

                    case CadArc arc:
                    {
                        Point2D sp = arc.StartPoint;
                        Point2D ep = arc.EndPoint;
                        int largeArc = arc.SweepAngle > 180.0 ? 1 : 0;
                        // CAD CCW yay -> SVG Y-aşağı koordinatta saat yönü tersi sweep-flag=0 olur
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "    <path d=\"M {0} {1} A {2} {2} 0 {3} 0 {4} {5}\" stroke=\"{6}\" />\n",
                            F(SvgX(sp.X)), F(SvgY(sp.Y)), F(arc.Radius), largeArc,
                            F(SvgX(ep.X)), F(SvgY(ep.Y)), hex);
                        break;
                    }

                    case CadPolyline poly:
                    {
                        int segs = poly.SegmentCount;
                        if (segs == 0) break;
                        var dBuilder = new StringBuilder();
                        Point2D first = poly.Vertices[0].Position;
                        dBuilder.AppendFormat(CultureInfo.InvariantCulture, "M {0} {1}", F(SvgX(first.X)), F(SvgY(first.Y)));

                        for (int s = 0; s < segs; s++)
                        {
                            poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                            if (Math.Abs(bulge) > 1e-6 &&
                                GeometryMath.TryBulgeToArc(p1, p2, bulge, out _, out double r, out double sDeg, out double eDeg))
                            {
                                double sw = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                                int largeArc = sw > 180.0 ? 1 : 0;
                                int svgSweep = bulge > 0.0 ? 0 : 1;
                                dBuilder.AppendFormat(
                                    CultureInfo.InvariantCulture,
                                    " A {0} {0} 0 {1} {2} {3} {4}",
                                    F(r), largeArc, svgSweep, F(SvgX(p2.X)), F(SvgY(p2.Y)));
                            }
                            else
                            {
                                dBuilder.AppendFormat(CultureInfo.InvariantCulture, " L {0} {1}", F(SvgX(p2.X)), F(SvgY(p2.Y)));
                            }
                        }

                        if (poly.IsClosed)
                            dBuilder.Append(" Z");

                        sb.AppendFormat("    <path d=\"{0}\" stroke=\"{1}\" />\n", dBuilder.ToString(), hex);
                        break;
                    }

                    case CadText txt:
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "    <text x=\"{0}\" y=\"{1}\" fill=\"{2}\" stroke=\"none\" font-family=\"{3}\" font-size=\"{4}\">{5}</text>\n",
                            F(SvgX(txt.Position.X)),
                            F(SvgY(txt.Position.Y)),
                            hex,
                            System.Security.SecurityElement.Escape(txt.FontFamily ?? "Arial"),
                            F(Math.Max(1.0, txt.Height)),
                            System.Security.SecurityElement.Escape(txt.Text ?? string.Empty));
                        break;

                    case CadDimension dim:
                    {
                        dim.ComputeGeometry(out Point2D e1s, out Point2D e1e, out Point2D e2s, out Point2D e2e, out Point2D dA, out Point2D dB, out Point2D tc);
                        sb.AppendFormat(CultureInfo.InvariantCulture, "    <line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"{4}\" />\n", F(SvgX(e1s.X)), F(SvgY(e1s.Y)), F(SvgX(e1e.X)), F(SvgY(e1e.Y)), hex);
                        sb.AppendFormat(CultureInfo.InvariantCulture, "    <line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"{4}\" />\n", F(SvgX(e2s.X)), F(SvgY(e2s.Y)), F(SvgX(e2e.X)), F(SvgY(e2e.Y)), hex);
                        sb.AppendFormat(CultureInfo.InvariantCulture, "    <line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"{4}\" />\n", F(SvgX(dA.X)), F(SvgY(dA.Y)), F(SvgX(dB.X)), F(SvgY(dB.Y)), hex);
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "    <text x=\"{0}\" y=\"{1}\" fill=\"{2}\" stroke=\"none\" text-anchor=\"middle\" font-family=\"Arial\" font-size=\"{3}\">{4}</text>\n",
                            F(SvgX(tc.X)), F(SvgY(tc.Y)), hex, F(Math.Max(1.5, dim.TextHeight)),
                            System.Security.SecurityElement.Escape(dim.FormatDisplayText()));
                        break;
                    }
                }
            }

            sb.AppendLine("  </g>");
            sb.AppendLine("</svg>");
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
        }

        #endregion

        #region 3. Vektörel PDF Dışa Aktarma (Sonsuz Yakınlaştırmalı Vektör PDF)

        public void SaveVectorPdf(string filePath, CadDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            BoundingBox2D ext = document.GetExtents();
            if (ext.IsEmpty)
                ext = new BoundingBox2D(0, 0, 210, 297);

            const double padMm = 6.0;
            double worldW = Math.Max(10.0, ext.Width + padMm * 2.0);
            double worldH = Math.Max(10.0, ext.Height + padMm * 2.0);

            // 1 mm = 72 / 25.4 PDF point (1:1 gerçek ölçek; çok devasa çizimlerde Adobe PDF 14.400 pt sınırına otomatik sığdır)
            double ptPerMm = 72.0 / 25.4;
            double maxDimMm = Math.Max(worldW, worldH);
            if (maxDimMm * ptPerMm > 14000.0)
                ptPerMm = 14000.0 / maxDimMm;

            float pageW = (float)(worldW * ptPerMm);
            float pageH = (float)(worldH * ptPerMm);
            double minX = ext.MinX - padMm;
            double maxY = ext.MaxY + padMm;

            float PdfX(double wx) => (float)((wx - minX) * ptPerMm);
            float PdfY(double wy) => (float)((maxY - wy) * ptPerMm);

            using (var stream = File.Open(filePath, FileMode.Create, FileAccess.Write))
            using (var pdfDoc = SKDocument.CreatePdf(stream))
            {
                using (var canvas = pdfDoc.BeginPage(pageW, pageH))
                {
                    canvas.Clear(SKColors.White);

                    using (var strokePaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        StrokeWidth = Math.Max(0.45f, (float)(0.22 * ptPerMm)),
                        StrokeCap = SKStrokeCap.Round,
                        StrokeJoin = SKStrokeJoin.Round,
                        IsAntialias = true
                    })
                    using (var textPaint = new SKPaint { IsAntialias = true })
                    {
                        // Altlık görselleri önce bas
                        for (int i = 0; i < document.Entities.Count; i++)
                        {
                            if (!(document.Entities[i] is CadRasterImage img) || !document.IsLayerVisible(img.Layer))
                                continue;
                            SKBitmap bmp = img.Resource?.GetBitmap();
                            if (bmp == null) continue;

                            float bx = PdfX(img.Position.X);
                            float by = PdfY(img.Position.Y);
                            float bw = (float)(img.WidthMm * ptPerMm);
                            float bh = (float)(img.HeightMm * ptPerMm);
                            using (var imgPaint = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(img.Opacity * 255)) })
                            {
                                canvas.Save();
                                canvas.Translate(bx, by);
                                if (Math.Abs(img.RotationDegrees) > 1e-4)
                                    canvas.RotateDegrees((float)(-img.RotationDegrees));
                                canvas.DrawBitmap(bmp, new SKRect(0, -bh, bw, 0), imgPaint);
                                canvas.Restore();
                            }
                        }

                        // Vektör varlıkları çiz
                        for (int i = 0; i < document.Entities.Count; i++)
                        {
                            var ent = document.Entities[i];
                            if (ent is CadRasterImage || !document.IsLayerVisible(ent.Layer))
                                continue;

                            CadColor c = document.ResolveEntityColor(ent);
                            SKColor pdfColor = (c.R > 235 && c.G > 235 && c.B > 235)
                                ? new SKColor(0x11, 0x18, 0x27)
                                : new SKColor(c.R, c.G, c.B);
                            strokePaint.Color = pdfColor;

                            switch (ent)
                            {
                                case CadLine line:
                                    canvas.DrawLine(PdfX(line.Start.X), PdfY(line.Start.Y), PdfX(line.End.X), PdfY(line.End.Y), strokePaint);
                                    break;

                                case CadCircle circle:
                                    canvas.DrawCircle(PdfX(circle.Center.X), PdfY(circle.Center.Y), (float)(circle.Radius * ptPerMm), strokePaint);
                                    break;

                                case CadArc arc:
                                {
                                    float cx = PdfX(arc.Center.X);
                                    float cy = PdfY(arc.Center.Y);
                                    float r = (float)(arc.Radius * ptPerMm);
                                    var oval = new SKRect(cx - r, cy - r, cx + r, cy + r);
                                    canvas.DrawArc(oval, (float)(-arc.StartAngle), (float)(-arc.SweepAngle), false, strokePaint);
                                    break;
                                }

                                case CadPolyline poly:
                                {
                                    int segs = poly.SegmentCount;
                                    if (segs == 0) break;
                                    using (var path = new SKPath())
                                    {
                                        Point2D v0 = poly.Vertices[0].Position;
                                        path.MoveTo(PdfX(v0.X), PdfY(v0.Y));
                                        for (int s = 0; s < segs; s++)
                                        {
                                            poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                                            if (Math.Abs(bulge) > 1e-6 &&
                                                GeometryMath.TryBulgeToArc(p1, p2, bulge, out _, out double r, out double sDeg, out double eDeg))
                                            {
                                                double sw = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                                                float rPt = (float)(r * ptPerMm);
                                                path.ArcTo(
                                                    rPt,
                                                    rPt,
                                                    0f,
                                                    sw > 180.0 ? SKPathArcSize.Large : SKPathArcSize.Small,
                                                    bulge > 0.0 ? SKPathDirection.CounterClockwise : SKPathDirection.Clockwise,
                                                    PdfX(p2.X),
                                                    PdfY(p2.Y));
                                            }
                                            else
                                            {
                                                path.LineTo(PdfX(p2.X), PdfY(p2.Y));
                                            }
                                        }
                                        if (poly.IsClosed)
                                            path.Close();
                                        canvas.DrawPath(path, strokePaint);
                                    }
                                    break;
                                }

                                case CadText txt:
                                {
                                    textPaint.Color = pdfColor;
                                    textPaint.TextSize = Math.Max(4f, (float)(txt.Height * ptPerMm));
                                    textPaint.Typeface = SKTypeface.FromFamilyName(txt.FontFamily ?? "Arial",
                                        txt.IsBold && txt.IsItalic ? SKFontStyle.BoldItalic
                                        : txt.IsBold ? SKFontStyle.Bold
                                        : txt.IsItalic ? SKFontStyle.Italic
                                        : SKFontStyle.Normal);
                                    canvas.Save();
                                    canvas.Translate(PdfX(txt.Position.X), PdfY(txt.Position.Y));
                                    if (Math.Abs(txt.RotationDegrees) > 1e-4)
                                        canvas.RotateDegrees((float)(-txt.RotationDegrees));
                                    canvas.DrawText(txt.Text ?? string.Empty, 0f, 0f, textPaint);
                                    canvas.Restore();
                                    break;
                                }

                                case CadDimension dim:
                                {
                                    dim.ComputeGeometry(out Point2D e1s, out Point2D e1e, out Point2D e2s, out Point2D e2e, out Point2D dA, out Point2D dB, out Point2D tc);
                                    canvas.DrawLine(PdfX(e1s.X), PdfY(e1s.Y), PdfX(e1e.X), PdfY(e1e.Y), strokePaint);
                                    canvas.DrawLine(PdfX(e2s.X), PdfY(e2s.Y), PdfX(e2e.X), PdfY(e2e.Y), strokePaint);
                                    canvas.DrawLine(PdfX(dA.X), PdfY(dA.Y), PdfX(dB.X), PdfY(dB.Y), strokePaint);

                                    textPaint.Color = pdfColor;
                                    textPaint.TextSize = Math.Max(5f, (float)(dim.TextHeight * ptPerMm));
                                    textPaint.Typeface = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
                                    string lbl = dim.FormatDisplayText();
                                    float tw = textPaint.MeasureText(lbl);
                                    canvas.Save();
                                    canvas.Translate(PdfX(tc.X), PdfY(tc.Y));
                                    if (dim.IsVertical) canvas.RotateDegrees(-90f);
                                    canvas.DrawText(lbl, -tw * 0.5f, -textPaint.TextSize * 0.25f, textPaint);
                                    canvas.Restore();
                                    break;
                                }
                            }
                        }
                    }

                    pdfDoc.EndPage();
                }

                pdfDoc.Close();
            }
        }

        #endregion
    }
}
