using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace NMDRAW.IO
{
    public class DxfImportReport
    {
        public int TotalEntityCount { get; set; }
        public int ConvertedEllipseCount { get; set; }
        public int ConvertedSplineCount { get; set; }
        public int ExplodedBlockCount { get; set; }
        public int ConvertedMTextCount { get; set; }
        public int ConvertedSolidTraceCount { get; set; }
        public int FlattenedNonZeroZCount { get; set; }

        public string FormatSummary(string fileName)
        {
            var details = new List<string>();
            if (ConvertedEllipseCount > 0)
                details.Add(ConvertedEllipseCount + " Elips");
            if (ConvertedSplineCount > 0)
                details.Add(ConvertedSplineCount + " Spline");
            if (ExplodedBlockCount > 0)
                details.Add(ExplodedBlockCount + " Blok");
            if (ConvertedMTextCount > 0)
                details.Add(ConvertedMTextCount + " MText");
            if (ConvertedSolidTraceCount > 0)
                details.Add(ConvertedSolidTraceCount + " Solid/Trace");

            string baseMsg = string.IsNullOrWhiteSpace(fileName)
                ? string.Format(CultureInfo.InvariantCulture, "DXF yüklendi: {0} nesne", TotalEntityCount)
                : string.Format(CultureInfo.InvariantCulture, "DXF yüklendi ({0}): {1} nesne", fileName, TotalEntityCount);

            if (details.Count > 0)
            {
                string joined;
                if (details.Count == 1)
                    joined = details[0];
                else
                    joined = string.Join(", ", details.Take(details.Count - 1)) + " ve " + details[details.Count - 1];

                baseMsg += " (" + joined + " otomatik dönüştürüldü";
                if (FlattenedNonZeroZCount > 0)
                    baseMsg += ", Z=0 düzleştirildi";
                baseMsg += ").";
            }
            else if (FlattenedNonZeroZCount > 0)
            {
                baseMsg += " (3B Z koordinatları Z=0 düzlemine indirgendi).";
            }
            else
            {
                baseMsg += ".";
            }

            return baseMsg;
        }
    }

    /// <summary>
    /// Kayıpsız DXF İçe Aktarma Motoru:
    /// AutoCAD, CorelDRAW, Illustrator ve SolidWorks kaynaklı DXF dosyalarındaki
    /// Ellipse (teğet G1 Bulge yayları, sapma &lt; 0.005 mm), Spline (0.01 mm adaptif),
    /// iç içe Insert/Block, MText, Polyline2D/3D ve Solid/Trace varlıklarını Z=0 düzleminde temizler.
    /// </summary>
    public class DxfImportSanitizer
    {
        public const double MaxEllipseDeviationMm = 0.002; // Hedef < 0.005 mm (0.002 mm güvenlik payı)
        public const double MaxSplineDeviationMm = 0.01;
        private const int MaxBlockRecursionDepth = 16;

        private static readonly Regex RxMTextFontTag = new Regex(
            @"\\[fF]([^;|]+)(?:\|([^;]*))?;",
            RegexOptions.Compiled);

        private static readonly Regex RxMTextHeightOrParamTag = new Regex(
            @"\\[HWCQTAhwcqta][^;]*;",
            RegexOptions.Compiled);

        private static readonly Regex RxMTextStackTag = new Regex(
            @"\\S([^;^#~/]+)[\^#~/]([^;]*);",
            RegexOptions.Compiled);

        private static readonly Regex RxMTextSwitchTag = new Regex(
            @"\\[LlOoKk]",
            RegexOptions.Compiled);

        private readonly Action<EntityObject, CadEntity> _applyDxfProps;
        private readonly Action<Text, CadText> _readTextMetadata;

        public DxfImportSanitizer(
            Action<EntityObject, CadEntity> applyDxfProps,
            Action<Text, CadText> readTextMetadata)
        {
            _applyDxfProps = applyDxfProps ?? throw new ArgumentNullException(nameof(applyDxfProps));
            _readTextMetadata = readTextMetadata;
        }

        public List<CadEntity> SanitizeAndImportAll(
            DxfDocument dxf,
            Func<Dimension, CadDimension> dimensionConverter,
            out DxfImportReport report)
        {
            report = new DxfImportReport();
            var output = new List<CadEntity>();
            if (dxf == null) return output;

            foreach (var line in dxf.Entities.Lines)
                ImportEntityRecursive(line, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var poly2d in dxf.Entities.Polylines2D)
                ImportEntityRecursive(poly2d, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var poly3d in dxf.Entities.Polylines3D)
                ImportEntityRecursive(poly3d, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var circle in dxf.Entities.Circles)
                ImportEntityRecursive(circle, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var arc in dxf.Entities.Arcs)
                ImportEntityRecursive(arc, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var ellipse in dxf.Entities.Ellipses)
                ImportEntityRecursive(ellipse, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var spline in dxf.Entities.Splines)
                ImportEntityRecursive(spline, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var solid in dxf.Entities.Solids)
                ImportEntityRecursive(solid, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var trace in dxf.Entities.Traces)
                ImportEntityRecursive(trace, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var text in dxf.Entities.Texts)
                ImportEntityRecursive(text, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var mtext in dxf.Entities.MTexts)
                ImportEntityRecursive(mtext, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var dim in dxf.Entities.Dimensions)
                ImportEntityRecursive(dim, output, report, depth: 0, dimensionConverter: dimensionConverter);

            foreach (var insert in dxf.Entities.Inserts)
                ImportEntityRecursive(insert, output, report, depth: 0, dimensionConverter: dimensionConverter);

            report.TotalEntityCount = output.Count;
            return output;
        }

        private void ImportEntityRecursive(
            EntityObject entity,
            List<CadEntity> output,
            DxfImportReport report,
            int depth,
            Func<Dimension, CadDimension> dimensionConverter)
        {
            if (entity == null || !entity.IsVisible)
                return;

            switch (entity)
            {
                case Line line:
                {
                    TrackNonZeroZ(line.StartPoint.Z, report);
                    TrackNonZeroZ(line.EndPoint.Z, report);
                    var cadLine = new CadLine(
                        new Point2D(line.StartPoint.X, line.StartPoint.Y),
                        new Point2D(line.EndPoint.X, line.EndPoint.Y));
                    if (cadLine.Length > 1e-6)
                    {
                        _applyDxfProps(line, cadLine);
                        output.Add(cadLine);
                    }
                    break;
                }

                case Polyline2D poly2d:
                {
                    TrackNonZeroZ(poly2d.Elevation, report);
                    var cadPoly = ConvertPolyline2D(poly2d);
                    if (cadPoly != null && cadPoly.Vertices.Count >= 2 && cadPoly.TotalLength > 1e-6)
                    {
                        _applyDxfProps(poly2d, cadPoly);
                        output.Add(cadPoly);
                    }
                    break;
                }

                case Polyline3D poly3d:
                {
                    if (poly3d.Vertexes.Count < 2) break;
                    var verts = new List<PolylineVertex>(poly3d.Vertexes.Count);
                    foreach (var v in poly3d.Vertexes)
                    {
                        TrackNonZeroZ(v.Z, report);
                        Point2D pt = new Point2D(v.X, v.Y);
                        if (verts.Count == 0 || verts[verts.Count - 1].Position.DistanceTo(pt) > 1e-7)
                            verts.Add(new PolylineVertex(pt, 0.0));
                    }
                    if (verts.Count >= 2)
                    {
                        var cadPoly = new CadPolyline(verts, poly3d.IsClosed);
                        if (cadPoly.TotalLength > 1e-6)
                        {
                            _applyDxfProps(poly3d, cadPoly);
                            output.Add(cadPoly);
                        }
                    }
                    break;
                }

                case Circle circle:
                {
                    if (circle.Radius <= 1e-6) break;
                    TrackNonZeroZ(circle.Center.Z, report);
                    var cadCircle = new CadCircle(new Point2D(circle.Center.X, circle.Center.Y), circle.Radius);
                    _applyDxfProps(circle, cadCircle);
                    output.Add(cadCircle);
                    break;
                }

                case Arc arc:
                {
                    if (arc.Radius <= 1e-6) break;
                    TrackNonZeroZ(arc.Center.Z, report);

                    double startDeg = arc.StartAngle;
                    double endDeg = arc.EndAngle;

                    // Ters ekstrüzyon (Normal.Z < 0) aynalanmış yay düzeltmesi
                    if (arc.Normal.Z < -1e-6)
                    {
                        double sFlip = GeometryMath.NormalizeAngleDegrees(180.0 - endDeg);
                        double eFlip = GeometryMath.NormalizeAngleDegrees(180.0 - startDeg);
                        startDeg = sFlip;
                        endDeg = eFlip;
                    }

                    var cadArc = new CadArc(
                        new Point2D(arc.Center.X, arc.Center.Y),
                        arc.Radius,
                        startDeg,
                        endDeg);
                    _applyDxfProps(arc, cadArc);
                    output.Add(cadArc);
                    break;
                }

                case Ellipse ellipse:
                {
                    TrackNonZeroZ(ellipse.Center.Z, report);
                    var cadPoly = ConvertEllipseToTangentBulgePolyline(ellipse);
                    if (cadPoly != null && cadPoly.Vertices.Count >= 2 && cadPoly.TotalLength > 1e-6)
                    {
                        _applyDxfProps(ellipse, cadPoly);
                        output.Add(cadPoly);
                        report.ConvertedEllipseCount++;
                    }
                    break;
                }

                case Spline spline:
                {
                    var cadPoly = ConvertSplineAdaptive(spline, report);
                    if (cadPoly != null && cadPoly.Vertices.Count >= 2 && cadPoly.TotalLength > 1e-6)
                    {
                        _applyDxfProps(spline, cadPoly);
                        output.Add(cadPoly);
                        report.ConvertedSplineCount++;
                    }
                    break;
                }

                case Solid solid:
                {
                    TrackNonZeroZ(solid.Elevation, report);
                    var cadPoly = ConvertQuadPerimeter(
                        solid.FirstVertex,
                        solid.SecondVertex,
                        solid.ThirdVertex,
                        solid.FourthVertex,
                        solid.Elevation,
                        solid.Normal);
                    if (cadPoly != null)
                    {
                        _applyDxfProps(solid, cadPoly);
                        output.Add(cadPoly);
                        report.ConvertedSolidTraceCount++;
                    }
                    break;
                }

                case Trace trace:
                {
                    TrackNonZeroZ(trace.Elevation, report);
                    var cadPoly = ConvertQuadPerimeter(
                        trace.FirstVertex,
                        trace.SecondVertex,
                        trace.ThirdVertex,
                        trace.FourthVertex,
                        trace.Elevation,
                        trace.Normal);
                    if (cadPoly != null)
                    {
                        _applyDxfProps(trace, cadPoly);
                        output.Add(cadPoly);
                        report.ConvertedSolidTraceCount++;
                    }
                    break;
                }

                case Text text:
                {
                    TrackNonZeroZ(text.Position.Z, report);
                    if (string.IsNullOrWhiteSpace(text.Value)) break;
                    var cadText = new CadText(
                        new Point2D(text.Position.X, text.Position.Y),
                        text.Value,
                        Math.Max(0.2, text.Height),
                        text.Rotation);
                    _readTextMetadata?.Invoke(text, cadText);
                    _applyDxfProps(text, cadText);
                    output.Add(cadText);
                    break;
                }

                case MText mtext:
                {
                    TrackNonZeroZ(mtext.Position.Z, report);
                    var convertedTexts = ConvertMText(mtext);
                    if (convertedTexts.Count > 0)
                    {
                        foreach (var ct in convertedTexts)
                        {
                            _applyDxfProps(mtext, ct);
                            output.Add(ct);
                        }
                        report.ConvertedMTextCount++;
                    }
                    break;
                }

                case Dimension dim:
                {
                    if (dimensionConverter != null)
                    {
                        var cadDim = dimensionConverter(dim);
                        if (cadDim != null)
                        {
                            _applyDxfProps(dim, cadDim);
                            output.Add(cadDim);
                        }
                    }
                    break;
                }

                case Insert insert:
                {
                    if (depth >= MaxBlockRecursionDepth || insert.Block == null)
                        break;

                    TrackNonZeroZ(insert.Position.Z, report);
                    report.ExplodedBlockCount++;

                    try
                    {
                        var explodedChildren = insert.Explode();
                        if (explodedChildren != null)
                        {
                            foreach (var child in explodedChildren)
                            {
                                if (child == null) continue;
                                PropagateInsertInheritance(insert, child);
                                ImportEntityRecursive(child, output, report, depth + 1, dimensionConverter);
                            }
                        }

                        // Görünür Blok Özniteliklerini (Attribute) CadText olarak içeri al
                        if (insert.Attributes != null)
                        {
                            foreach (var attr in insert.Attributes)
                            {
                                if (attr == null || !attr.IsVisible || string.IsNullOrWhiteSpace(attr.Value))
                                    continue;

                                TrackNonZeroZ(attr.Position.Z, report);
                                var attrText = new CadText(
                                    new Point2D(attr.Position.X, attr.Position.Y),
                                    attr.Value,
                                    Math.Max(0.2, attr.Height),
                                    attr.Rotation);
                                ApplyAttributeProps(insert, attr, attrText);
                                output.Add(attrText);
                            }
                        }
                    }
                    catch
                    {
                        // Bozuk harici blok tanımı varsa diğer nesneleri aktarmaya devam et
                    }
                    break;
                }
            }
        }

        #region 1. Elips -> Eğrilik Duyarlı G1 Teğet Bulge Yayları (Sapma < 0.005 mm)

        public static CadPolyline ConvertEllipseToTangentBulgePolyline(Ellipse ellipse, double maxDeviationMm = MaxEllipseDeviationMm)
        {
            if (ellipse == null) return null;

            double a = ellipse.MajorAxis * 0.5;
            double b = ellipse.MinorAxis * 0.5;
            if (a <= 1e-6 || b <= 1e-6)
                return null;

            double tol = Math.Max(0.0005, maxDeviationMm);
            bool isFull = ellipse.IsFullEllipse;

            double tStart;
            double tEnd;
            if (isFull)
            {
                tStart = 0.0;
                tEnd = 2.0 * Math.PI;
            }
            else
            {
                double startRad = ellipse.StartAngle * Math.PI / 180.0;
                double endRad = ellipse.EndAngle * Math.PI / 180.0;
                tStart = Math.Atan2(a * Math.Sin(startRad), b * Math.Cos(startRad));
                tEnd = Math.Atan2(a * Math.Sin(endRad), b * Math.Cos(endRad));
                if (tStart < 0.0) tStart += 2.0 * Math.PI;
                while (tEnd <= tStart + 1e-9)
                    tEnd += 2.0 * Math.PI;

                if (tEnd - tStart >= 2.0 * Math.PI - 1e-6)
                {
                    isFull = true;
                    tStart = 0.0;
                    tEnd = 2.0 * Math.PI;
                }
            }

            double rotRad = ellipse.Rotation * Math.PI / 180.0;
            double cosR = Math.Cos(rotRad);
            double sinR = Math.Sin(rotRad);
            bool hasCustomNormal = Math.Abs(ellipse.Normal.X) > 1e-7 ||
                                   Math.Abs(ellipse.Normal.Y) > 1e-7 ||
                                   ellipse.Normal.Z < 0.0;

            void EvalEllipse(double t, out Point2D worldPt, out Point2D unitTangent)
            {
                double ct = Math.Cos(t);
                double st = Math.Sin(t);

                double lx = a * ct;
                double ly = b * st;
                double dlx = -a * st;
                double dly = b * ct;

                double ox = lx * cosR - ly * sinR;
                double oy = lx * sinR + ly * cosR;
                double dox = dlx * cosR - dly * sinR;
                double doy = dlx * sinR + dly * cosR;

                if (hasCustomNormal)
                {
                    Vector3 wPos = MathHelper.Transform(new Vector3(ox, oy, 0.0), ellipse.Normal, CoordinateSystem.Object, CoordinateSystem.World);
                    Vector3 wTan = MathHelper.Transform(new Vector3(dox, doy, 0.0), ellipse.Normal, CoordinateSystem.Object, CoordinateSystem.World);
                    worldPt = new Point2D(ellipse.Center.X + wPos.X, ellipse.Center.Y + wPos.Y);
                    double tLen = Math.Sqrt(wTan.X * wTan.X + wTan.Y * wTan.Y);
                    unitTangent = tLen > 1e-12 ? new Point2D(wTan.X / tLen, wTan.Y / tLen) : new Point2D(1.0, 0.0);
                }
                else
                {
                    worldPt = new Point2D(ellipse.Center.X + ox, ellipse.Center.Y + oy);
                    double tLen = Math.Sqrt(dox * dox + doy * doy);
                    unitTangent = tLen > 1e-12 ? new Point2D(dox / tLen, doy / tLen) : new Point2D(1.0, 0.0);
                }
            }

            var vertices = new List<PolylineVertex>(64);
            double span = tEnd - tStart;
            int initialSteps = Math.Max(4, (int)Math.Ceiling(span / (Math.PI / 4.0)));

            void SubdivideBiarc(double t0, double t1, Point2D p0, Point2D tan0, Point2D p1, Point2D tan1, int depth)
            {
                ComputeIncenterBiarc(p0, tan0, p1, tan1, out Point2D junction, out double b1, out double b2);

                double maxErr = 0.0;
                double[] probes = { 0.16, 0.33, 0.50, 0.67, 0.84 };
                for (int i = 0; i < probes.Length; i++)
                {
                    double ts = t0 + (t1 - t0) * probes[i];
                    EvalEllipse(ts, out Point2D samplePt, out _);
                    double dFirst = DistancePointToBulgeSegment(samplePt, p0, junction, b1);
                    double dSecond = DistancePointToBulgeSegment(samplePt, junction, p1, b2);
                    double err = Math.Min(dFirst, dSecond);
                    if (err > maxErr)
                        maxErr = err;
                }

                if (maxErr > tol && depth < 8)
                {
                    double tMid = 0.5 * (t0 + t1);
                    EvalEllipse(tMid, out Point2D pMid, out Point2D tanMid);
                    SubdivideBiarc(t0, tMid, p0, tan0, pMid, tanMid, depth + 1);
                    SubdivideBiarc(tMid, t1, pMid, tanMid, p1, tan1, depth + 1);
                    return;
                }

                vertices.Add(new PolylineVertex(p0, b1));
                vertices.Add(new PolylineVertex(junction, b2));
            }

            for (int step = 0; step < initialSteps; step++)
            {
                double u0 = tStart + span * step / initialSteps;
                double u1 = tStart + span * (step + 1) / initialSteps;
                EvalEllipse(u0, out Point2D p0, out Point2D tan0);
                EvalEllipse(u1, out Point2D p1, out Point2D tan1);
                SubdivideBiarc(u0, u1, p0, tan0, p1, tan1, depth: 0);
            }

            if (!isFull)
            {
                EvalEllipse(tEnd, out Point2D endPt, out _);
                vertices.Add(new PolylineVertex(endPt, 0.0));
            }

            return new CadPolyline(vertices, isClosed: isFull);
        }

        private static void ComputeIncenterBiarc(
            Point2D p0,
            Point2D t0,
            Point2D p1,
            Point2D t1,
            out Point2D junction,
            out double bulge1,
            out double bulge2)
        {
            double vx = p1.X - p0.X;
            double vy = p1.Y - p0.Y;
            double vSq = vx * vx + vy * vy;

            if (vSq <= 1e-16)
            {
                junction = Point2D.Midpoint(p0, p1);
                bulge1 = 0.0;
                bulge2 = 0.0;
                return;
            }

            double sx = t0.X + t1.X;
            double sy = t0.Y + t1.Y;
            double sSq = sx * sx + sy * sy;
            double denom = 4.0 - sSq;
            double vDotS = vx * sx + vy * sy;

            double d;
            if (Math.Abs(denom) <= 1e-10)
            {
                if (Math.Abs(vDotS) <= 1e-12)
                {
                    junction = Point2D.Midpoint(p0, p1);
                    double singleB = BulgeFromStartTangent(p0, p1, t0);
                    bulge1 = singleB * 0.5;
                    bulge2 = singleB * 0.5;
                    return;
                }
                d = vSq / (2.0 * vDotS);
            }
            else
            {
                double disc = Math.Max(0.0, vDotS * vDotS + denom * vSq);
                d = (-vDotS + Math.Sqrt(disc)) / denom;
            }

            if (d <= 1e-12)
            {
                junction = Point2D.Midpoint(p0, p1);
                bulge1 = BulgeFromStartTangent(p0, junction, t0);
                bulge2 = 0.0;
                return;
            }

            Point2D q0 = new Point2D(p0.X + d * t0.X, p0.Y + d * t0.Y);
            Point2D q1 = new Point2D(p1.X - d * t1.X, p1.Y - d * t1.Y);
            junction = Point2D.Midpoint(q0, q1);

            double jdx = q1.X - q0.X;
            double jdy = q1.Y - q0.Y;
            double jLen = Math.Sqrt(jdx * jdx + jdy * jdy);
            Point2D tanJunction = jLen > 1e-12
                ? new Point2D(jdx / jLen, jdy / jLen)
                : t0;

            bulge1 = BulgeFromStartTangent(p0, junction, t0);
            bulge2 = BulgeFromStartTangent(junction, p1, tanJunction);
        }

        private static double BulgeFromStartTangent(Point2D a, Point2D b, Point2D unitStartTangent)
        {
            double cx = b.X - a.X;
            double cy = b.Y - a.Y;
            double len = Math.Sqrt(cx * cx + cy * cy);
            if (len <= 1e-12)
                return 0.0;

            double ux = cx / len;
            double uy = cy / len;

            // Başlangıç teğeti ile kiriş arasındaki yönlü açı = signedSweep / 2
            double cross = unitStartTangent.X * uy - unitStartTangent.Y * ux;
            double dot = unitStartTangent.X * ux + unitStartTangent.Y * uy;
            double halfSweep = Math.Atan2(cross, dot);
            return Math.Tan(halfSweep * 0.5);
        }

        private static double DistancePointToBulgeSegment(Point2D p, Point2D a, Point2D b, double bulge)
        {
            if (GeometryMath.TryBulgeToArc(a, b, bulge, out Point2D center, out double radius, out double sDeg, out double eDeg))
            {
                return GeometryMath.DistancePointToArc(p, center, radius, sDeg, eDeg, out _);
            }
            return GeometryMath.DistancePointToSegment(p, a, b, out _);
        }

        #endregion

        #region 2. Spline -> 0.01 mm Hassasiyetli Adaptif CadPolyline

        private static CadPolyline ConvertSplineAdaptive(Spline spline, DxfImportReport report)
        {
            if (spline == null) return null;

            try
            {
                double approxLen = 0.0;
                if (spline.ControlPoints != null && spline.ControlPoints.Length >= 2)
                {
                    for (int i = 0; i < spline.ControlPoints.Length; i++)
                    {
                        TrackNonZeroZ(spline.ControlPoints[i].Z, report);
                        if (i > 0)
                        {
                            double dx = spline.ControlPoints[i].X - spline.ControlPoints[i - 1].X;
                            double dy = spline.ControlPoints[i].Y - spline.ControlPoints[i - 1].Y;
                            approxLen += Math.Sqrt(dx * dx + dy * dy);
                        }
                    }
                }

                int precision = Math.Max(64, Math.Min(512, (int)Math.Ceiling(approxLen / 2.0)));
                List<Vector3> coarse = spline.PolygonalVertexes(precision);
                if (coarse == null || coarse.Count < 2)
                    return null;

                // Ara nokta sapması <= 0.01 mm olana dek örnekleme çözünürlüğünü ikiye katla
                while (precision < 2048)
                {
                    int fineCount = Math.Min(2048, precision * 2);
                    List<Vector3> fine = spline.PolygonalVertexes(fineCount);
                    if (fine == null || fine.Count < coarse.Count)
                        break;

                    double maxMidErr = 0.0;
                    for (int i = 0; i < coarse.Count - 1; i++)
                    {
                        int midIdx = Math.Min(fine.Count - 1, i * 2 + 1);
                        Point2D pMidFine = new Point2D(fine[midIdx].X, fine[midIdx].Y);
                        Point2D pA = new Point2D(coarse[i].X, coarse[i].Y);
                        Point2D pB = new Point2D(coarse[i + 1].X, coarse[i + 1].Y);
                        double d = GeometryMath.DistancePointToSegment(pMidFine, pA, pB, out _);
                        if (d > maxMidErr)
                            maxMidErr = d;
                    }

                    coarse = fine;
                    precision = fineCount;
                    if (maxMidErr <= MaxSplineDeviationMm * 0.8)
                        break;
                }

                var raw2D = new List<Point2D>(coarse.Count);
                for (int i = 0; i < coarse.Count; i++)
                {
                    TrackNonZeroZ(coarse[i].Z, report);
                    Point2D pt = new Point2D(coarse[i].X, coarse[i].Y);
                    if (raw2D.Count == 0 || raw2D[raw2D.Count - 1].DistanceTo(pt) > 1e-6)
                        raw2D.Add(pt);
                }

                bool isClosed = spline.IsClosed || spline.IsClosedPeriodic;
                if (raw2D.Count >= 3 && raw2D[0].DistanceTo(raw2D[raw2D.Count - 1]) <= 1e-4)
                {
                    isClosed = true;
                    raw2D.RemoveAt(raw2D.Count - 1);
                }

                if (raw2D.Count < 2)
                    return null;

                // Doğrusal bölgelerdeki gereksiz ara noktaları 0.003 mm (< 0.01 mm) toleransla sadeleştir
                List<Point2D> simplified = SimplifyDouglasPeucker(raw2D, 0.003, isClosed);
                var verts = simplified.Select(p => new PolylineVertex(p, 0.0)).ToList();
                return new CadPolyline(verts, isClosed);
            }
            catch
            {
                return null;
            }
        }

        private static List<Point2D> SimplifyDouglasPeucker(List<Point2D> pts, double tol, bool isClosed)
        {
            if (pts.Count <= 3)
                return pts;

            if (isClosed)
            {
                // Kapalı eğride ilk noktayı koruyup en uzak noktadan iki açık zincir olarak sadeleştir
                int farIdx = 1;
                double maxDist = -1.0;
                for (int i = 1; i < pts.Count; i++)
                {
                    double d = pts[0].DistanceTo(pts[i]);
                    if (d > maxDist)
                    {
                        maxDist = d;
                        farIdx = i;
                    }
                }

                if (farIdx <= 0 || farIdx >= pts.Count - 1)
                    return pts;

                var half1 = pts.GetRange(0, farIdx + 1);
                var half2 = new List<Point2D>(pts.Count - farIdx + 1);
                half2.AddRange(pts.GetRange(farIdx, pts.Count - farIdx));
                half2.Add(pts[0]);

                var simp1 = RunDpOpen(half1, tol);
                var simp2 = RunDpOpen(half2, tol);

                var combined = new List<Point2D>(simp1.Count + simp2.Count);
                combined.AddRange(simp1.Take(simp1.Count - 1));
                combined.AddRange(simp2.Take(simp2.Count - 1));
                return combined.Count >= 3 ? combined : pts;
            }

            return RunDpOpen(pts, tol);
        }

        private static List<Point2D> RunDpOpen(List<Point2D> pts, double tol)
        {
            int n = pts.Count;
            if (n <= 2) return pts;

            var keep = new bool[n];
            keep[0] = true;
            keep[n - 1] = true;

            var stack = new Stack<KeyValuePair<int, int>>();
            stack.Push(new KeyValuePair<int, int>(0, n - 1));

            while (stack.Count > 0)
            {
                var range = stack.Pop();
                int first = range.Key;
                int last = range.Value;
                if (last - first <= 1) continue;

                double maxDist = 0.0;
                int splitIdx = -1;
                Point2D a = pts[first];
                Point2D b = pts[last];

                for (int i = first + 1; i < last; i++)
                {
                    double d = GeometryMath.DistancePointToSegment(pts[i], a, b, out _);
                    if (d > maxDist)
                    {
                        maxDist = d;
                        splitIdx = i;
                    }
                }

                if (maxDist > tol && splitIdx > first)
                {
                    keep[splitIdx] = true;
                    stack.Push(new KeyValuePair<int, int>(first, splitIdx));
                    stack.Push(new KeyValuePair<int, int>(splitIdx, last));
                }
            }

            var result = new List<Point2D>();
            for (int i = 0; i < n; i++)
            {
                if (keep[i])
                    result.Add(pts[i]);
            }
            return result;
        }

        #endregion

        #region 3. Polyline2D, Solid/Trace, MText & Blok Miras Yardımcıları

        private static CadPolyline ConvertPolyline2D(Polyline2D poly2d)
        {
            if (poly2d == null || poly2d.Vertexes.Count < 2)
                return null;

            bool hasCustomNormal = Math.Abs(poly2d.Normal.X) > 1e-7 ||
                                   Math.Abs(poly2d.Normal.Y) > 1e-7 ||
                                   poly2d.Normal.Z < 0.0;
            double bulgeSign = poly2d.Normal.Z < 0.0 ? -1.0 : 1.0;

            var verts = new List<PolylineVertex>(poly2d.Vertexes.Count);
            foreach (var v in poly2d.Vertexes)
            {
                Point2D pt;
                if (hasCustomNormal)
                {
                    Vector3 w = MathHelper.Transform(
                        new Vector3(v.Position.X, v.Position.Y, poly2d.Elevation),
                        poly2d.Normal,
                        CoordinateSystem.Object,
                        CoordinateSystem.World);
                    pt = new Point2D(w.X, w.Y);
                }
                else
                {
                    pt = new Point2D(v.Position.X, v.Position.Y);
                }

                verts.Add(new PolylineVertex(pt, v.Bulge * bulgeSign));
            }

            return new CadPolyline(verts, poly2d.IsClosed);
        }

        private static CadPolyline ConvertQuadPerimeter(
            Vector2 v1,
            Vector2 v2,
            Vector2 v3,
            Vector2 v4,
            double elevation,
            Vector3 normal)
        {
            // AutoCAD SOLID ve TRACE köşe sırası papyon (Z) düzenindedir: 1 -> 2 -> 4 -> 3
            Vector2[] ordered = { v1, v2, v4, v3 };
            bool hasCustomNormal = Math.Abs(normal.X) > 1e-7 ||
                                   Math.Abs(normal.Y) > 1e-7 ||
                                   normal.Z < 0.0;

            var pts = new List<PolylineVertex>(4);
            foreach (var v in ordered)
            {
                Point2D pt;
                if (hasCustomNormal)
                {
                    Vector3 w = MathHelper.Transform(new Vector3(v.X, v.Y, elevation), normal, CoordinateSystem.Object, CoordinateSystem.World);
                    pt = new Point2D(w.X, w.Y);
                }
                else
                {
                    pt = new Point2D(v.X, v.Y);
                }

                if (pts.Count == 0 || pts[pts.Count - 1].Position.DistanceTo(pt) > 1e-6)
                    pts.Add(new PolylineVertex(pt, 0.0));
            }

            if (pts.Count >= 2 && pts[0].Position.DistanceTo(pts[pts.Count - 1].Position) <= 1e-6)
                pts.RemoveAt(pts.Count - 1);

            if (pts.Count < 3)
                return null;

            var poly = new CadPolyline(pts, isClosed: true);
            return poly.TotalLength > 1e-6 ? poly : null;
        }

        public static List<CadText> ConvertMText(MText mtext)
        {
            var list = new List<CadText>();
            if (mtext == null) return list;

            string raw = mtext.Value ?? string.Empty;
            string fontFamily = mtext.Style != null && !string.IsNullOrWhiteSpace(mtext.Style.FontFamilyName)
                ? mtext.Style.FontFamilyName
                : "Arial";
            bool isBold = false;
            bool isItalic = false;

            // \fFontName|b1|i1...; etiketi varsa font ve kalın/italik bilgisini yakala
            Match fontMatch = RxMTextFontTag.Match(raw);
            if (fontMatch.Success)
            {
                string parsedFont = fontMatch.Groups[1].Value.Trim();
                if (!string.IsNullOrWhiteSpace(parsedFont))
                    fontFamily = parsedFont;

                string flags = fontMatch.Groups[2].Value ?? string.Empty;
                if (flags.IndexOf("b1", StringComparison.OrdinalIgnoreCase) >= 0)
                    isBold = true;
                if (flags.IndexOf("i1", StringComparison.OrdinalIgnoreCase) >= 0)
                    isItalic = true;
            }

            string cleaned = StripMTextFormatting(raw);
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                try { cleaned = mtext.PlainText(); }
                catch { cleaned = string.Empty; }
            }

            if (string.IsNullOrWhiteSpace(cleaned))
                return list;

            string[] lines = cleaned.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            double height = Math.Max(0.2, mtext.Height);
            double rotDeg = mtext.Rotation;
            double rotRad = rotDeg * Math.PI / 180.0;
            double lineStep = height * 1.45 * Math.Max(0.5, mtext.LineSpacingFactor);

            // Alt satıra iniş vektörü: dönüş açısına dik aşağı yön (sin(rot), -cos(rot))
            double downX = Math.Sin(rotRad) * lineStep;
            double downY = -Math.Cos(rotRad) * lineStep;

            int validIndex = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string lineStr = lines[i].Trim();
                if (string.IsNullOrEmpty(lineStr))
                {
                    validIndex++;
                    continue;
                }

                Point2D pos = new Point2D(
                    mtext.Position.X + validIndex * downX,
                    mtext.Position.Y + validIndex * downY);

                var ct = new CadText(pos, lineStr, height, rotDeg)
                {
                    FontFamily = fontFamily,
                    IsBold = isBold,
                    IsItalic = isItalic
                };
                list.Add(ct);
                validIndex++;
            }

            return list;
        }

        public static string StripMTextFormatting(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            // Geçici yer tutucularla kaçışlı \{, \}, \\ karakterlerini koru
            string s = raw
                .Replace(@"\\", "\uE000")
                .Replace(@"\{", "\uE001")
                .Replace(@"\}", "\uE002")
                .Replace(@"\~", " ")
                .Replace(@"\P", "\n")
                .Replace(@"\p", "\n");

            s = RxMTextFontTag.Replace(s, string.Empty);
            s = RxMTextHeightOrParamTag.Replace(s, string.Empty);
            s = RxMTextStackTag.Replace(s, "$1/$2");
            s = RxMTextSwitchTag.Replace(s, string.Empty);

            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '{' || ch == '}')
                    continue;
                sb.Append(ch);
            }

            return sb
                .Replace("\uE000", @"\")
                .Replace("\uE001", "{")
                .Replace("\uE002", "}")
                .ToString()
                .Trim();
        }

        private static void PropagateInsertInheritance(Insert parent, EntityObject child)
        {
            if (parent == null || child == null) return;

            if (parent.Layer != null && (child.Layer == null || string.Equals(child.Layer.Name, "0", StringComparison.OrdinalIgnoreCase)))
                child.Layer = parent.Layer;

            if (parent.Color != null && (child.Color == null || child.Color.IsByBlock))
                child.Color = parent.Color;

            if (parent.Linetype != null && (child.Linetype == null || string.Equals(child.Linetype.Name, "ByBlock", StringComparison.OrdinalIgnoreCase)))
                child.Linetype = parent.Linetype;
        }

        private void ApplyAttributeProps(Insert parent, netDxf.Entities.Attribute attr, CadEntity target)
        {
            Layer effLayer = (attr.Layer == null || string.Equals(attr.Layer.Name, "0", StringComparison.OrdinalIgnoreCase))
                ? parent.Layer
                : attr.Layer;
            target.Layer = effLayer != null ? effLayer.Name : "0";

            AciColor effColor = (attr.Color == null || attr.Color.IsByBlock) ? parent.Color : attr.Color;
            if (effColor == null || effColor.IsByLayer || effColor.IsByBlock)
                target.Color = CadColor.ByLayer;
            else if (effColor.Index == 7)
                target.Color = CadColor.White;
            else
                target.Color = CadColor.FromRgb(effColor.R, effColor.G, effColor.B, effColor.Index);
        }

        private static void TrackNonZeroZ(double z, DxfImportReport report)
        {
            if (report != null && Math.Abs(z) > 1e-5)
                report.FlattenedNonZeroZCount++;
        }

        #endregion
    }
}
