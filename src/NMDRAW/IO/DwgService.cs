using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.IO;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;

using AcadDoc = ACadSharp.CadDocument;
using AcadEntity = ACadSharp.Entities.Entity;
using AcadLine = ACadSharp.Entities.Line;
using AcadLwPolyline = ACadSharp.Entities.LwPolyline;
using AcadPolyline2D = ACadSharp.Entities.Polyline2D;
using AcadPolyline3D = ACadSharp.Entities.Polyline3D;
using AcadCircle = ACadSharp.Entities.Circle;
using AcadArc = ACadSharp.Entities.Arc;
using AcadEllipse = ACadSharp.Entities.Ellipse;
using AcadSpline = ACadSharp.Entities.Spline;
using AcadText = ACadSharp.Entities.TextEntity;
using AcadMText = ACadSharp.Entities.MText;
using AcadInsert = ACadSharp.Entities.Insert;
using AcadSolid = ACadSharp.Entities.Solid;
using AcadDimLinear = ACadSharp.Entities.DimensionLinear;
using AcadDimAligned = ACadSharp.Entities.DimensionAligned;
using AcadLayer = ACadSharp.Tables.Layer;

namespace NMDRAW.IO
{
    /// <summary>
    /// ACadSharp tabanlı yerel AutoCAD DWG (R14 - 2018+) Okuma ve Yazma Servisi.
    /// Harici AutoCAD kurulumu gerektirmeden .dwg dosyalarını ve AutoCAD pano nesnelerini doğrudan işler.
    /// </summary>
    public class DwgService
    {
        private const int MaxExplodeDepth = 12;

        private static readonly Regex RxMTextClean = new Regex(
            @"\\[fFHWCQTAhwcqta][^;]*;|\\[LlOoKkPp]|\\~|[{}]",
            RegexOptions.Compiled);

        #region 1. DWG Okuma (Dosya veya Stream)

        public List<CadEntity> ReadEntitiesFromDwg(string filePath, Core.CadDocument targetLayerHost = null)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException("DWG dosyası bulunamadı.", filePath);

            using (var reader = new DwgReader(filePath))
            {
                AcadDoc acadDoc = reader.Read();
                return ConvertAcadDocumentEntities(acadDoc, targetLayerHost);
            }
        }

        public List<CadEntity> ReadEntitiesFromDwgStream(Stream stream, Core.CadDocument targetLayerHost = null)
        {
            using (var reader = new DwgReader(stream))
            {
                AcadDoc acadDoc = reader.Read();
                return ConvertAcadDocumentEntities(acadDoc, targetLayerHost);
            }
        }

        public int LoadIntoDocument(string filePath, Core.CadDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.InitializeDefaultLayers();

            var entities = ReadEntitiesFromDwg(filePath, document);
            foreach (var ent in entities)
            {
                if (!string.IsNullOrWhiteSpace(ent.Layer))
                    document.AddOrGetLayer(ent.Layer, CadColor.White);
            }

            document.LoadEntitiesDirect(entities);
            document.CurrentFilePath = filePath;
            document.IsModified = false;
            return entities.Count;
        }

        private static List<CadEntity> ConvertAcadDocumentEntities(AcadDoc acadDoc, Core.CadDocument targetLayerHost)
        {
            var output = new List<CadEntity>();
            if (acadDoc == null) return output;

            if (targetLayerHost != null && acadDoc.Layers != null)
            {
                foreach (AcadLayer layer in acadDoc.Layers)
                {
                    if (layer == null || string.IsNullOrWhiteSpace(layer.Name))
                        continue;
                    CadColor lc = FromAcadColor(layer.Color, isLayerColor: true);
                    var cadLayer = targetLayerHost.AddOrGetLayer(layer.Name, lc);
                    cadLayer.Color = lc;
                    cadLayer.IsVisible = !layer.Flags.HasFlag(ACadSharp.Tables.LayerFlags.Frozen);
                }
            }

            IEnumerable<AcadEntity> modelEntities = acadDoc.ModelSpace != null
                ? (IEnumerable<AcadEntity>)acadDoc.ModelSpace.Entities
                : acadDoc.Entities;

            if (modelEntities != null)
            {
                foreach (var ent in modelEntities)
                {
                    ConvertAcadEntityRecursive(ent, output, depth: 0, inheritedLayer: null, inheritedColor: null);
                }
            }

            return output;
        }

        private static void ConvertAcadEntityRecursive(
            AcadEntity ent,
            List<CadEntity> output,
            int depth,
            string inheritedLayer,
            CadColor? inheritedColor)
        {
            if (ent == null || ent.IsInvisible || depth > MaxExplodeDepth)
                return;

            string layerName = ent.Layer?.Name;
            if (string.IsNullOrWhiteSpace(layerName) || (string.Equals(layerName, "0", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(inheritedLayer)))
                layerName = inheritedLayer ?? "0";

            CadColor resolvedColor = FromAcadColor(ent.Color, isLayerColor: false);
            if (ent.Color.IsByBlock && inheritedColor.HasValue)
                resolvedColor = inheritedColor.Value;

            string lineType = MapLineTypeName(ent.LineType?.Name);

            void ApplyCommon(CadEntity ce)
            {
                ce.Layer = string.IsNullOrWhiteSpace(layerName) ? "0" : layerName;
                ce.Color = resolvedColor;
                ce.LineType = lineType;
            }

            switch (ent)
            {
                case AcadLine line:
                {
                    var p1 = new Point2D(line.StartPoint.X, line.StartPoint.Y);
                    var p2 = new Point2D(line.EndPoint.X, line.EndPoint.Y);
                    if (p1.DistanceTo(p2) > 1e-6)
                    {
                        var cl = new CadLine(p1, p2);
                        ApplyCommon(cl);
                        output.Add(cl);
                    }
                    break;
                }

                case AcadLwPolyline lw:
                {
                    if (lw.Vertices == null || lw.Vertices.Count < 2)
                        break;

                    bool flipNormal = lw.Normal.Z < -0.5;
                    var verts = new List<PolylineVertex>(lw.Vertices.Count);
                    for (int i = 0; i < lw.Vertices.Count; i++)
                    {
                        var v = lw.Vertices[i];
                        double vx = flipNormal ? -v.Location.X : v.Location.X;
                        double vy = v.Location.Y;
                        double bulge = flipNormal ? -v.Bulge : v.Bulge;
                        verts.Add(new PolylineVertex(new Point2D(vx, vy), bulge));
                    }

                    var cp = new CadPolyline(verts, lw.IsClosed);
                    ApplyCommon(cp);
                    output.Add(cp);
                    break;
                }

                case AcadPolyline2D p2d:
                {
                    if (p2d.Vertices == null) break;
                    bool flipNormal = p2d.Normal.Z < -0.5;
                    var verts = new List<PolylineVertex>();
                    foreach (var v in p2d.Vertices)
                    {
                        double vx = flipNormal ? -v.Location.X : v.Location.X;
                        double vy = v.Location.Y;
                        double bulge = flipNormal ? -v.Bulge : v.Bulge;
                        verts.Add(new PolylineVertex(new Point2D(vx, vy), bulge));
                    }
                    if (verts.Count >= 2)
                    {
                        var cp = new CadPolyline(verts, p2d.IsClosed);
                        ApplyCommon(cp);
                        output.Add(cp);
                    }
                    break;
                }

                case AcadPolyline3D p3d:
                {
                    if (p3d.Vertices == null) break;
                    var verts = new List<PolylineVertex>();
                    foreach (var v in p3d.Vertices)
                    {
                        verts.Add(new PolylineVertex(new Point2D(v.Location.X, v.Location.Y), 0.0));
                    }
                    if (verts.Count >= 2)
                    {
                        var cp = new CadPolyline(verts, p3d.IsClosed);
                        ApplyCommon(cp);
                        output.Add(cp);
                    }
                    break;
                }

                case AcadArc arc:
                {
                    if (arc.Radius > 1e-6)
                    {
                        bool flipNormal = arc.Normal.Z < -0.5;
                        double cx = flipNormal ? -arc.Center.X : arc.Center.X;
                        double sDeg = arc.StartAngle * 180.0 / Math.PI;
                        double eDeg = arc.EndAngle * 180.0 / Math.PI;

                        if (flipNormal)
                        {
                            double mirStart = GeometryMath.NormalizeAngleDegrees(180.0 - eDeg);
                            double mirEnd = GeometryMath.NormalizeAngleDegrees(180.0 - sDeg);
                            sDeg = mirStart;
                            eDeg = mirEnd;
                        }
                        else
                        {
                            sDeg = GeometryMath.NormalizeAngleDegrees(sDeg);
                            eDeg = GeometryMath.NormalizeAngleDegrees(eDeg);
                        }

                        var ca = new CadArc(new Point2D(cx, arc.Center.Y), arc.Radius, sDeg, eDeg);
                        ApplyCommon(ca);
                        output.Add(ca);
                    }
                    break;
                }

                case AcadCircle circle:
                {
                    if (circle.Radius > 1e-6)
                    {
                        double cx = circle.Normal.Z < -0.5 ? -circle.Center.X : circle.Center.X;
                        var cc = new CadCircle(new Point2D(cx, circle.Center.Y), circle.Radius);
                        ApplyCommon(cc);
                        output.Add(cc);
                    }
                    break;
                }

                case AcadEllipse ellipse:
                {
                    try
                    {
                        var pts = ellipse.PolygonalVertexes(128);
                        if (pts != null && pts.Count >= 2)
                        {
                            bool isFull = Math.Abs((ellipse.EndParameter - ellipse.StartParameter) - 2.0 * Math.PI) <= 1e-3 ||
                                          (pts[0].X - pts[pts.Count - 1].X) * (pts[0].X - pts[pts.Count - 1].X) +
                                          (pts[0].Y - pts[pts.Count - 1].Y) * (pts[0].Y - pts[pts.Count - 1].Y) <= 1e-6;

                            int count = (isFull && pts.Count > 2) ? pts.Count - 1 : pts.Count;
                            var verts = new List<PolylineVertex>(count);
                            for (int i = 0; i < count; i++)
                                verts.Add(new PolylineVertex(new Point2D(pts[i].X, pts[i].Y), 0.0));

                            var cp = new CadPolyline(verts, isFull);
                            ApplyCommon(cp);
                            output.Add(cp);
                        }
                    }
                    catch
                    {
                        // Bozuk elips parametresi varsa güvenli atla
                    }
                    break;
                }

                case AcadSpline spline:
                {
                    try
                    {
                        if (spline.TryPolygonalVertexes(128, out var pts) && pts != null && pts.Count >= 2)
                        {
                            var verts = new List<PolylineVertex>(pts.Count);
                            for (int i = 0; i < pts.Count; i++)
                            {
                                var p = new Point2D(pts[i].X, pts[i].Y);
                                if (verts.Count == 0 || verts[verts.Count - 1].Position.DistanceTo(p) > 1e-5)
                                    verts.Add(new PolylineVertex(p, 0.0));
                            }
                            if (verts.Count >= 2)
                            {
                                bool closed = spline.IsClosed || (verts.Count >= 3 && verts[0].Position.DistanceTo(verts[verts.Count - 1].Position) <= 1e-4);
                                if (closed && verts[0].Position.DistanceTo(verts[verts.Count - 1].Position) <= 1e-4)
                                    verts.RemoveAt(verts.Count - 1);
                                var cp = new CadPolyline(verts, closed);
                                ApplyCommon(cp);
                                output.Add(cp);
                            }
                        }
                        else if (spline.ControlPoints != null && spline.ControlPoints.Count >= 2)
                        {
                            var verts = spline.ControlPoints
                                .Select(p => new PolylineVertex(new Point2D(p.X, p.Y), 0.0))
                                .ToList();
                            var cp = new CadPolyline(verts, spline.IsClosed);
                            ApplyCommon(cp);
                            output.Add(cp);
                        }
                    }
                    catch
                    {
                        // Geçersiz knot vektörlü spline varsa güvenli atla
                    }
                    break;
                }

                case AcadText txt:
                {
                    if (!string.IsNullOrWhiteSpace(txt.Value))
                    {
                        double rotDeg = txt.Rotation * 180.0 / Math.PI;
                        var ct = new CadText(
                            new Point2D(txt.InsertPoint.X, txt.InsertPoint.Y),
                            txt.Value,
                            Math.Max(0.2, txt.Height),
                            rotDeg)
                        {
                            LetterSpacing = Math.Max(0.2, Math.Min(5.0, txt.WidthFactor > 0.05 ? txt.WidthFactor : 1.0))
                        };
                        ApplyCommon(ct);
                        output.Add(ct);
                    }
                    break;
                }

                case AcadMText mtxt:
                {
                    string clean = !string.IsNullOrWhiteSpace(mtxt.PlainText)
                        ? mtxt.PlainText.Trim()
                        : RxMTextClean.Replace(mtxt.Value ?? string.Empty, string.Empty).Trim();

                    if (!string.IsNullOrWhiteSpace(clean))
                    {
                        double rotDeg = mtxt.Rotation * 180.0 / Math.PI;
                        string singleLine = clean.Replace("\r\n", " ").Replace("\n", " ");
                        var ct = new CadText(
                            new Point2D(mtxt.InsertPoint.X, mtxt.InsertPoint.Y),
                            singleLine,
                            Math.Max(0.2, mtxt.Height),
                            rotDeg);
                        ApplyCommon(ct);
                        output.Add(ct);
                    }
                    break;
                }

                case AcadSolid solid:
                {
                    var corners = new[]
                    {
                        new Point2D(solid.FirstCorner.X, solid.FirstCorner.Y),
                        new Point2D(solid.SecondCorner.X, solid.SecondCorner.Y),
                        new Point2D(solid.FourthCorner.X, solid.FourthCorner.Y),
                        new Point2D(solid.ThirdCorner.X, solid.ThirdCorner.Y)
                    };
                    var verts = new List<PolylineVertex>();
                    for (int i = 0; i < 4; i++)
                    {
                        if (verts.Count == 0 || verts[verts.Count - 1].Position.DistanceTo(corners[i]) > 1e-5)
                            verts.Add(new PolylineVertex(corners[i], 0.0));
                    }
                    if (verts.Count >= 3)
                    {
                        var cp = new CadPolyline(verts, isClosed: true);
                        ApplyCommon(cp);
                        output.Add(cp);
                    }
                    break;
                }

                case AcadDimLinear dimLin:
                {
                    var p1 = new Point2D(dimLin.FirstPoint.X, dimLin.FirstPoint.Y);
                    var p2 = new Point2D(dimLin.SecondPoint.X, dimLin.SecondPoint.Y);
                    var dp = new Point2D(dimLin.DefinitionPoint.X, dimLin.DefinitionPoint.Y);
                    double rotDeg = GeometryMath.NormalizeAngleDegrees(dimLin.Rotation * 180.0 / Math.PI);
                    bool isVert = (rotDeg >= 45.0 && rotDeg < 135.0) || (rotDeg >= 225.0 && rotDeg < 315.0);
                    var cd = new CadDimension(p1, p2, dp, isVert);
                    ApplyCommon(cd);
                    output.Add(cd);
                    break;
                }

                case AcadDimAligned dimAli:
                {
                    var p1 = new Point2D(dimAli.FirstPoint.X, dimAli.FirstPoint.Y);
                    var p2 = new Point2D(dimAli.SecondPoint.X, dimAli.SecondPoint.Y);
                    var dp = new Point2D(dimAli.DefinitionPoint.X, dimAli.DefinitionPoint.Y);
                    bool isVert = Math.Abs(p2.Y - p1.Y) > Math.Abs(p2.X - p1.X);
                    var cd = new CadDimension(p1, p2, dp, isVert);
                    ApplyCommon(cd);
                    output.Add(cd);
                    break;
                }

                case AcadInsert ins:
                {
                    try
                    {
                        var exploded = ins.Explode();
                        if (exploded != null)
                        {
                            CadColor? blockCol = resolvedColor.IsByLayer ? inheritedColor : resolvedColor;
                            foreach (var child in exploded)
                            {
                                ConvertAcadEntityRecursive(child, output, depth + 1, layerName, blockCol);
                            }
                        }
                    }
                    catch
                    {
                        // Çözülemeyen blok referansı varsa güvenli atla
                    }
                    break;
                }
            }
        }

        #endregion

        #region 2. DWG Yazma (AutoCAD 2018 / AC1032 DWG)

        public void SaveDwg(string filePath, Core.CadDocument document)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Dosya yolu boş olamaz.", nameof(filePath));
            if (document == null)
                throw new ArgumentNullException(nameof(document));

            var acadDoc = new AcadDoc(ACadVersion.AC1027); // AutoCAD 2013-2017 evrensel uyumlu DWG

            var layerMap = new Dictionary<string, AcadLayer>(StringComparer.OrdinalIgnoreCase);
            foreach (var cadLayer in document.Layers)
            {
                string safeName = SanitizeLayerName(cadLayer.Name);
                AcadLayer al;
                if (acadDoc.Layers.TryGetValue(safeName, out al))
                {
                    al.Color = ToAcadColor(cadLayer.Color, allowByLayer: false);
                }
                else
                {
                    al = new AcadLayer(safeName)
                    {
                        Color = ToAcadColor(cadLayer.Color, allowByLayer: false)
                    };
                    acadDoc.Layers.Add(al);
                }
                layerMap[cadLayer.Name] = al;
            }

            AcadLayer ResolveLayer(string name)
            {
                if (!string.IsNullOrWhiteSpace(name) && layerMap.TryGetValue(name, out AcadLayer found))
                    return found;

                string safe = SanitizeLayerName(name);
                if (acadDoc.Layers.TryGetValue(safe, out AcadLayer existing))
                    return existing;

                var created = new AcadLayer(safe);
                acadDoc.Layers.Add(created);
                layerMap[safe] = created;
                return created;
            }

            foreach (var ent in document.Entities)
            {
                if (ent == null) continue;
                var acadEnt = ConvertToAcadEntity(ent);
                if (acadEnt == null) continue;

                acadEnt.Layer = ResolveLayer(ent.Layer);
                acadEnt.Color = ToAcadColor(ent.Color, allowByLayer: true);
                acadDoc.Entities.Add(acadEnt);
            }

            using (var writer = new DwgWriter(filePath, acadDoc))
            {
                writer.Write();
            }
        }

        private static AcadEntity ConvertToAcadEntity(CadEntity entity)
        {
            switch (entity)
            {
                case CadLine line:
                    return new AcadLine
                    {
                        StartPoint = new CSMath.XYZ(line.Start.X, line.Start.Y, 0.0),
                        EndPoint = new CSMath.XYZ(line.End.X, line.End.Y, 0.0)
                    };

                case CadPolyline poly:
                {
                    if (poly.Vertices.Count < 2) return null;
                    var lw = new AcadLwPolyline { IsClosed = poly.IsClosed };
                    for (int i = 0; i < poly.Vertices.Count; i++)
                    {
                        var v = poly.Vertices[i];
                        lw.Vertices.Add(new AcadLwPolyline.Vertex(new CSMath.XY(v.Position.X, v.Position.Y))
                        {
                            Bulge = v.Bulge
                        });
                    }
                    return lw;
                }

                case CadCircle circle:
                    return new AcadCircle
                    {
                        Center = new CSMath.XYZ(circle.Center.X, circle.Center.Y, 0.0),
                        Radius = circle.Radius
                    };

                case CadArc arc:
                    return new AcadArc
                    {
                        Center = new CSMath.XYZ(arc.Center.X, arc.Center.Y, 0.0),
                        Radius = arc.Radius,
                        StartAngle = arc.StartAngle * Math.PI / 180.0,
                        EndAngle = arc.EndAngle * Math.PI / 180.0
                    };

                case CadText txt:
                    return new AcadText
                    {
                        InsertPoint = new CSMath.XYZ(txt.Position.X, txt.Position.Y, 0.0),
                        Value = txt.Text ?? string.Empty,
                        Height = Math.Max(0.5, txt.Height),
                        Rotation = txt.RotationDegrees * Math.PI / 180.0,
                        WidthFactor = Math.Max(0.2, Math.Min(5.0, txt.LetterSpacing))
                    };

                case CadDimension dim:
                {
                    // DWG'de özel blok oluşturma karmaşası olmadan her sürümde tam açılan net çizgi + metin bloğu veya doğrusal ölçü
                    var dLin = new AcadDimLinear
                    {
                        FirstPoint = new CSMath.XYZ(dim.FirstPoint.X, dim.FirstPoint.Y, 0.0),
                        SecondPoint = new CSMath.XYZ(dim.SecondPoint.X, dim.SecondPoint.Y, 0.0),
                        DefinitionPoint = new CSMath.XYZ(dim.DimensionLinePoint.X, dim.DimensionLinePoint.Y, 0.0),
                        Rotation = dim.IsVertical ? (Math.PI * 0.5) : 0.0
                    };
                    if (!string.IsNullOrWhiteSpace(dim.TextOverride))
                        dLin.Text = dim.TextOverride;
                    try { dLin.UpdateBlock(); } catch { }
                    return dLin;
                }

                default:
                    return null;
            }
        }

        #endregion

        #region Renk ve İsim Yardımcıları

        private static CadColor FromAcadColor(Color c, bool isLayerColor)
        {
            if (!isLayerColor && c.IsByLayer)
                return CadColor.ByLayer;

            if (c.IsTrueColor)
                return CadColor.FromRgb(c.R, c.G, c.B);

            short idx = c.Index;
            if (idx <= 0 || idx > 255)
                return isLayerColor ? CadColor.White : CadColor.ByLayer;

            if (idx == 7)
                return CadColor.White;

            return CadColor.FromRgb(c.R, c.G, c.B, idx);
        }

        private static Color ToAcadColor(CadColor c, bool allowByLayer)
        {
            if (c.IsByLayer)
                return allowByLayer ? Color.ByLayer : new Color(7);

            if (c.AciIndex >= 1 && c.AciIndex <= 255)
                return new Color((short)c.AciIndex);

            return new Color(c.R, c.G, c.B);
        }

        private static string MapLineTypeName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Continuous";
            string u = raw.ToUpperInvariant();
            if (u.Contains("DASH") || u.Contains("HIDDEN")) return "Dashed";
            if (u.Contains("CENTER")) return "Center";
            if (u.Contains("DOT")) return "Dot";
            return "Continuous";
        }

        private static string SanitizeLayerName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "0";
            char[] invalid = { '<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', '=', '`' };
            string cleaned = raw.Trim();
            foreach (char ch in invalid)
                cleaned = cleaned.Replace(ch, '_');
            return string.IsNullOrWhiteSpace(cleaned) ? "0" : cleaned;
        }

        #endregion
    }
}
