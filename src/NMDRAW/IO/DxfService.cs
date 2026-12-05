using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using netDxf;
using netDxf.Entities;
using netDxf.Header;
using netDxf.Tables;
using netDxf.Units;

namespace NMDRAW.IO
{
    public class DxfService
    {
        /// <summary>
        /// Çizimi standart 2D DXF dosyası olarak kaydeder.
        /// </summary>
        public void SaveR2007(string filePath, CadDocument document)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Dosya yolu boş olamaz.", nameof(filePath));
            if (document == null)
                throw new ArgumentNullException(nameof(document));

            var dxf = new DxfDocument(DxfVersion.AutoCad2007);
            dxf.DrawingVariables.InsUnits = DrawingUnits.Millimeters;
            ApplicationRegistry nmdrawAppReg;
            if (dxf.ApplicationRegistries.Contains("NMDRAW"))
            {
                nmdrawAppReg = dxf.ApplicationRegistries["NMDRAW"];
            }
            else
            {
                nmdrawAppReg = new ApplicationRegistry("NMDRAW");
                dxf.ApplicationRegistries.Add(nmdrawAppReg);
            }

            var dxfLayerMap = new Dictionary<string, Layer>(StringComparer.OrdinalIgnoreCase);

            foreach (var cadLayer in document.Layers)
            {
                string layerName = SanitizeLayerName(cadLayer.Name);
                Layer dxfLayer;
                if (dxf.Layers.Contains(layerName))
                {
                    dxfLayer = dxf.Layers[layerName];
                    dxfLayer.Color = ToAciColor(cadLayer.Color, allowByLayer: false);
                }
                else
                {
                    dxfLayer = new Layer(layerName)
                    {
                        Color = ToAciColor(cadLayer.Color, allowByLayer: false),
                        IsVisible = cadLayer.IsVisible
                    };
                    dxf.Layers.Add(dxfLayer);
                }
                dxfLayerMap[cadLayer.Name] = dxfLayer;
            }

            Layer ResolveDxfLayer(string name)
            {
                if (!string.IsNullOrWhiteSpace(name) && dxfLayerMap.TryGetValue(name, out Layer found))
                    return found;

                string safe = SanitizeLayerName(name);
                if (dxf.Layers.Contains(safe))
                    return dxf.Layers[safe];

                var created = new Layer(safe) { Color = AciColor.Default };
                dxf.Layers.Add(created);
                dxfLayerMap[safe] = created;
                return created;
            }

            foreach (var entity in document.Entities)
            {
                EntityObject dxfEntity = ConvertToDxfEntity(entity, nmdrawAppReg);
                if (dxfEntity == null) continue;

                dxfEntity.Layer = ResolveDxfLayer(entity.Layer);
                dxfEntity.Color = ToAciColor(entity.Color, allowByLayer: true);
                dxfEntity.Linetype = ResolveDxfLinetype(dxf, entity.LineType);
                dxf.Entities.Add(dxfEntity);
            }

            bool saved = dxf.Save(filePath, isBinary: false);
            if (!saved)
                throw new IOException("DXF dosyası kaydedilemedi: " + filePath);

            document.CurrentFilePath = filePath;
            document.IsModified = false;
        }

        /// <summary>
        /// DXF dosyasını okur ve tüm 2D/3D varlıkları Z=0 düzlemine indirgeyerek CadDocument içine yükler.
        /// </summary>
        public int Load(string filePath, CadDocument document)
        {
            return LoadWithReport(filePath, document).TotalEntityCount;
        }

        /// <summary>
        /// DXF dosyasını DxfImportSanitizer ile kayıpsız içe aktarır (Elips, Spline, iç içe Insert/Blok, MText,
        /// Polyline2D/3D, Solid/Trace ve Z=0 düzleştirme) ve ayrıntılı içe aktarma raporu döndürür.
        /// </summary>
        public DxfImportReport LoadWithReport(string filePath, CadDocument document)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException("DXF dosyası bulunamadı.", filePath);
            if (document == null)
                throw new ArgumentNullException(nameof(document));

            var dxf = DxfDocument.Load(filePath);
            if (dxf == null)
                throw new InvalidDataException("DXF dosyası okunamadı veya desteklenmeyen formatta.");

            document.InitializeDefaultLayers();

            foreach (var layer in dxf.Layers)
            {
                CadColor lc = FromAciColor(layer.Color, isLayerColor: true);
                var cadLayer = document.AddOrGetLayer(layer.Name, lc);
                cadLayer.Color = lc;
                cadLayer.IsVisible = layer.IsVisible;
            }

            var rotatedDimMeta = ReadRotatedDimensionMetadata(filePath);
            var sanitizer = new DxfImportSanitizer(ApplyDxfProps, ReadTextExtendedMetadata);
            var loadedEntities = sanitizer.SanitizeAndImportAll(
                dxf,
                dim => ConvertFromDxfDimension(dim, rotatedDimMeta),
                out DxfImportReport report);

            // İç içe bloklardan yeni katmanlar gelmişse belge katman listesine ekle
            foreach (var ent in loadedEntities)
            {
                if (!string.IsNullOrWhiteSpace(ent.Layer))
                    document.AddOrGetLayer(ent.Layer, CadColor.White);
            }

            document.LoadEntitiesDirect(loadedEntities);
            document.CurrentFilePath = filePath;
            document.IsModified = false;
            return report;
        }

        private static EntityObject ConvertToDxfEntity(CadEntity entity, ApplicationRegistry appReg)
        {
            switch (entity)
            {
                case CadLine line:
                    return new Line(
                        new Vector2(line.Start.X, line.Start.Y),
                        new Vector2(line.End.X, line.End.Y));

                case CadPolyline poly:
                    if (poly.Vertices.Count < 2) return null;
                    var dxfVerts = poly.Vertices
                        .Select(v => new Polyline2DVertex(v.Position.X, v.Position.Y, v.Bulge))
                        .ToList();
                    return new Polyline2D(dxfVerts, poly.IsClosed);

                case CadCircle circle:
                    return new Circle(new Vector2(circle.Center.X, circle.Center.Y), circle.Radius);

                case CadArc arc:
                    return new Arc(
                        new Vector2(arc.Center.X, arc.Center.Y),
                        arc.Radius,
                        arc.StartAngle,
                        arc.EndAngle);

                case CadText text:
                {
                    var dxfText = new Text(
                        text.Text ?? string.Empty,
                        new Vector2(text.Position.X, text.Position.Y),
                        Math.Max(0.5, text.Height))
                    {
                        Rotation = text.Rotation,
                        WidthFactor = Math.Max(0.2, Math.Min(5.0, text.LetterSpacing))
                    };

                    if (appReg != null)
                    {
                        var xdata = new XData(appReg);
                        xdata.XDataRecord.Add(new XDataRecord(XDataCode.String, text.FontFamily ?? "Arial"));
                        xdata.XDataRecord.Add(new XDataRecord(XDataCode.Int16, (short)(text.IsBold ? 1 : 0)));
                        xdata.XDataRecord.Add(new XDataRecord(XDataCode.Int16, (short)(text.IsItalic ? 1 : 0)));
                        xdata.XDataRecord.Add(new XDataRecord(XDataCode.Real, text.LetterSpacing));
                        dxfText.XData.Add(xdata);
                    }
                    return dxfText;
                }

                case CadDimension dim:
                {
                    double rotation = dim.IsVertical ? 90.0 : 0.0;
                    Point2D mid = Point2D.Midpoint(dim.FirstPoint, dim.SecondPoint);
                    // netDxf LinearDimension offset yönü sol normal (-sin(rot), cos(rot)) yönündedir:
                    // rot=0 -> (0, +1) => offset = dimY - midY
                    // rot=90 -> (-1, 0) => offset = midX - dimX
                    double offset = dim.IsVertical
                        ? (mid.X - dim.DimensionLinePoint.X)
                        : (dim.DimensionLinePoint.Y - mid.Y);

                    var dxfDim = new LinearDimension(
                        new Vector2(dim.FirstPoint.X, dim.FirstPoint.Y),
                        new Vector2(dim.SecondPoint.X, dim.SecondPoint.Y),
                        offset,
                        rotation);

                    dxfDim.StyleOverrides.Add(new DimensionStyleOverride(
                        DimensionStyleOverrideType.TextHeight,
                        Math.Max(0.5, dim.TextHeight)));
                    dxfDim.StyleOverrides.Add(new DimensionStyleOverride(
                        DimensionStyleOverrideType.ArrowSize,
                        Math.Max(0.2, dim.ArrowSize)));
                    dxfDim.StyleOverrides.Add(new DimensionStyleOverride(
                        DimensionStyleOverrideType.LengthPrecision,
                        (short)Math.Max(0, Math.Min(4, dim.Precision))));
                    if (dim.LinearScale > 1e-6 && Math.Abs(dim.LinearScale - 1.0) > 1e-5)
                    {
                        dxfDim.StyleOverrides.Add(new DimensionStyleOverride(
                            DimensionStyleOverrideType.DimScaleLinear,
                            dim.LinearScale));
                    }
                    if (!string.IsNullOrEmpty(dim.Suffix))
                    {
                        dxfDim.StyleOverrides.Add(new DimensionStyleOverride(
                            DimensionStyleOverrideType.DimSuffix,
                            dim.Suffix));
                    }
                    if (!string.IsNullOrWhiteSpace(dim.TextOverride))
                    {
                        dxfDim.UserText = dim.TextOverride.Trim();
                    }

                    if (appReg != null)
                    {
                        var xdata = new XData(appReg);
                        xdata.XDataRecord.Add(new XDataRecord(XDataCode.Int16, (short)Math.Max(0, Math.Min(4, dim.Precision))));
                        xdata.XDataRecord.Add(new XDataRecord(XDataCode.Real, dim.LinearScale > 1e-6 ? dim.LinearScale : 1.0));
                        xdata.XDataRecord.Add(new XDataRecord(XDataCode.String, dim.Suffix ?? string.Empty));
                        xdata.XDataRecord.Add(new XDataRecord(XDataCode.String, dim.TextOverride ?? string.Empty));
                        dxfDim.XData.Add(xdata);
                    }

                    return dxfDim;
                }

                case CadRasterImage rasterImg:
                {
                    string imgPath = rasterImg.Resource?.EnsurePersistentPngFile();
                    if (string.IsNullOrWhiteSpace(imgPath) || !File.Exists(imgPath))
                        return null;

                    int pxW = Math.Max(1, rasterImg.Resource.PixelWidth);
                    int pxH = Math.Max(1, rasterImg.Resource.PixelHeight);
                    var imgDef = new netDxf.Objects.ImageDefinition(
                        "IMG_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        imgPath,
                        pxW,
                        10.0,
                        pxH,
                        10.0,
                        ImageResolutionUnits.Centimeters);

                    var dxfImg = new Image(
                        imgDef,
                        new Vector2(rasterImg.Position.X, rasterImg.Position.Y),
                        rasterImg.WidthMm,
                        rasterImg.HeightMm)
                    {
                        Rotation = rasterImg.RotationDegrees
                    };
                    return dxfImg;
                }

                default:
                    return null;
            }
        }

        private struct RotatedDimInfo
        {
            public Point2D DimLinePos;
            public double RotationDeg;
        }

        /// <summary>
        /// netDxf 3.0.1 okuyucusu AcDbRotatedDimension varlıklarını AlignedDimension'a dönüştürdüğü için
        /// ASCII DXF içinden döndürülmüş/doğrusal ölçü açısını (kod 50) ve ölçü çizgisi noktasını (kod 10/20) okur.
        /// </summary>
        private static Dictionary<string, RotatedDimInfo> ReadRotatedDimensionMetadata(string filePath)
        {
            var map = new Dictionary<string, RotatedDimInfo>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var sr = new StreamReader(filePath))
                {
                    string pendingCode = null;
                    string pendingVal = null;

                    while (true)
                    {
                        string codeLine;
                        string valLine;

                        if (pendingCode != null)
                        {
                            codeLine = pendingCode;
                            valLine = pendingVal;
                            pendingCode = null;
                            pendingVal = null;
                        }
                        else
                        {
                            codeLine = sr.ReadLine();
                            if (codeLine == null) break;
                            valLine = sr.ReadLine();
                            if (valLine == null) break;
                        }

                        if (codeLine.Trim() == "0" && valLine.Trim() == "DIMENSION")
                        {
                            string handle = null;
                            double x10 = 0.0, y20 = 0.0, rot50 = 0.0;
                            bool isRotated = false;

                            while (true)
                            {
                                string cRaw = sr.ReadLine();
                                if (cRaw == null) break;
                                string vRaw = sr.ReadLine();
                                if (vRaw == null) break;

                                string code = cRaw.Trim();
                                string val = vRaw.Trim();
                                if (code == "0")
                                {
                                    pendingCode = code;
                                    pendingVal = val;
                                    break;
                                }

                                if (code == "5" && handle == null) handle = val;
                                else if (code == "10") double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x10);
                                else if (code == "20") double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y20);
                                else if (code == "50") double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out rot50);
                                else if (code == "100" && val == "AcDbRotatedDimension") isRotated = true;
                            }

                            if (isRotated && !string.IsNullOrEmpty(handle))
                            {
                                map[handle] = new RotatedDimInfo
                                {
                                    DimLinePos = new Point2D(x10, y20),
                                    RotationDeg = rot50
                                };
                            }
                        }
                    }
                }
            }
            catch
            {
                // İkili (binary) DXF ise netDxf nesne verileriyle devam et
            }
            return map;
        }

        private static CadDimension ConvertFromDxfDimension(Dimension dxfDim, Dictionary<string, RotatedDimInfo> rotatedMeta)
        {
            Point2D p1;
            Point2D p2;
            Point2D dimPos;
            bool isVert;

            if (dxfDim is LinearDimension lin)
            {
                p1 = new Point2D(lin.FirstReferencePoint.X, lin.FirstReferencePoint.Y);
                p2 = new Point2D(lin.SecondReferencePoint.X, lin.SecondReferencePoint.Y);
                dimPos = new Point2D(lin.DimLinePosition.X, lin.DimLinePosition.Y);
                double rot = GeometryMath.NormalizeAngleDegrees(lin.Rotation);
                isVert = (rot >= 45.0 && rot < 135.0) || (rot >= 225.0 && rot < 315.0);
            }
            else if (dxfDim is AlignedDimension aligned)
            {
                p1 = new Point2D(aligned.FirstReferencePoint.X, aligned.FirstReferencePoint.Y);
                p2 = new Point2D(aligned.SecondReferencePoint.X, aligned.SecondReferencePoint.Y);
                if (rotatedMeta != null && !string.IsNullOrEmpty(dxfDim.Handle) &&
                    rotatedMeta.TryGetValue(dxfDim.Handle, out RotatedDimInfo info))
                {
                    dimPos = info.DimLinePos;
                    double rot = GeometryMath.NormalizeAngleDegrees(info.RotationDeg);
                    isVert = (rot >= 45.0 && rot < 135.0) || (rot >= 225.0 && rot < 315.0);
                }
                else
                {
                    dimPos = new Point2D(aligned.DimLinePosition.X, aligned.DimLinePosition.Y);
                    isVert = Math.Abs(p2.Y - p1.Y) > Math.Abs(p2.X - p1.X);
                }
            }
            else
            {
                return null;
            }

            double textHeight = dxfDim.Style != null ? dxfDim.Style.TextHeight : 6.0;
            double arrowSize = dxfDim.Style != null ? dxfDim.Style.ArrowSize : 3.5;

            if (dxfDim.StyleOverrides.TryGetValue(DimensionStyleOverrideType.TextHeight, out DimensionStyleOverride thOv) &&
                thOv.Value is double thVal && thVal > 0.1)
            {
                textHeight = thVal;
            }

            if (dxfDim.StyleOverrides.TryGetValue(DimensionStyleOverrideType.ArrowSize, out DimensionStyleOverride asOv) &&
                asOv.Value is double asVal && asVal > 0.1)
            {
                arrowSize = asVal;
            }

            int precision = DimensionToolDefaultPrecisionFallback(dxfDim);
            double linearScale = 1.0;
            string suffix = string.Empty;
            string textOverride = !string.IsNullOrWhiteSpace(dxfDim.UserText) && dxfDim.UserText != "<>"
                ? dxfDim.UserText
                : string.Empty;

            if (dxfDim.StyleOverrides.TryGetValue(DimensionStyleOverrideType.LengthPrecision, out DimensionStyleOverride lpOv) &&
                lpOv.Value is short lpVal && lpVal >= 0 && lpVal <= 4)
            {
                precision = lpVal;
            }
            if (dxfDim.StyleOverrides.TryGetValue(DimensionStyleOverrideType.DimScaleLinear, out DimensionStyleOverride lsOv) &&
                lsOv.Value is double lsVal && lsVal > 1e-6)
            {
                linearScale = lsVal;
            }
            if (dxfDim.StyleOverrides.TryGetValue(DimensionStyleOverrideType.DimSuffix, out DimensionStyleOverride sufOv) &&
                sufOv.Value is string sufVal)
            {
                suffix = sufVal;
            }

            if (dxfDim.XData != null && dxfDim.XData.ContainsAppId("NMDRAW"))
            {
                var xdata = dxfDim.XData["NMDRAW"];
                if (xdata.XDataRecord.Count >= 4)
                {
                    if (xdata.XDataRecord[0].Value is short xp && xp >= 0 && xp <= 4)
                        precision = xp;
                    if (xdata.XDataRecord[1].Value is double xls && xls > 1e-6)
                        linearScale = xls;
                    if (xdata.XDataRecord[2].Value is string xsuf)
                        suffix = xsuf ?? string.Empty;
                    if (xdata.XDataRecord[3].Value is string xovr)
                        textOverride = xovr ?? string.Empty;
                }
            }

            return new CadDimension(p1, p2, dimPos, isVert)
            {
                TextHeight = textHeight,
                ArrowSize = arrowSize,
                Precision = precision,
                LinearScale = linearScale,
                Suffix = suffix,
                TextOverride = textOverride
            };
        }

        private static int DimensionToolDefaultPrecisionFallback(Dimension dxfDim)
        {
            if (dxfDim?.Style != null && dxfDim.Style.LengthPrecision >= 0 && dxfDim.Style.LengthPrecision <= 4)
                return dxfDim.Style.LengthPrecision;
            return NMDRAW.Tools.Draw.DimensionTool.DefaultPrecision;
        }

        private static void ReadTextExtendedMetadata(Text dxfText, CadText cadText)
        {
            if (dxfText == null || cadText == null) return;

            if (dxfText.XData != null && dxfText.XData.ContainsAppId("NMDRAW"))
            {
                var xdata = dxfText.XData["NMDRAW"];
                if (xdata.XDataRecord.Count >= 4)
                {
                    if (xdata.XDataRecord[0].Value is string ff && !string.IsNullOrWhiteSpace(ff))
                        cadText.FontFamily = ff;
                    if (xdata.XDataRecord[1].Value is short b)
                        cadText.IsBold = b != 0;
                    if (xdata.XDataRecord[2].Value is short it)
                        cadText.IsItalic = it != 0;
                    if (xdata.XDataRecord[3].Value is double ls && ls > 0.1)
                        cadText.LetterSpacing = ls;
                }
            }
            else if (Math.Abs(dxfText.WidthFactor - 1.0) > 1e-3 && dxfText.WidthFactor > 0.1)
            {
                cadText.LetterSpacing = dxfText.WidthFactor;
            }
        }

        private static void ApplyDxfProps(EntityObject dxfEntity, CadEntity cadEntity)
        {
            cadEntity.Layer = dxfEntity.Layer != null ? dxfEntity.Layer.Name : "0";
            cadEntity.Color = FromAciColor(dxfEntity.Color, isLayerColor: false);
            if (dxfEntity.Linetype != null && !string.IsNullOrWhiteSpace(dxfEntity.Linetype.Name))
            {
                string lt = dxfEntity.Linetype.Name;
                if (lt.IndexOf("DASH", StringComparison.OrdinalIgnoreCase) >= 0 || lt.IndexOf("HIDDEN", StringComparison.OrdinalIgnoreCase) >= 0)
                    cadEntity.LineType = "Dashed";
                else if (lt.IndexOf("CENTER", StringComparison.OrdinalIgnoreCase) >= 0)
                    cadEntity.LineType = "Center";
                else if (lt.IndexOf("DOT", StringComparison.OrdinalIgnoreCase) >= 0)
                    cadEntity.LineType = "Dot";
                else
                    cadEntity.LineType = "Continuous";
            }
        }

        private static Linetype ResolveDxfLinetype(DxfDocument dxf, string lineTypeName)
        {
            if (string.IsNullOrWhiteSpace(lineTypeName) || string.Equals(lineTypeName, "Continuous", StringComparison.OrdinalIgnoreCase))
                return Linetype.Continuous;
            if (string.Equals(lineTypeName, "Dashed", StringComparison.OrdinalIgnoreCase))
                return Linetype.Dashed;
            if (string.Equals(lineTypeName, "Center", StringComparison.OrdinalIgnoreCase))
                return Linetype.Center;
            if (string.Equals(lineTypeName, "Dot", StringComparison.OrdinalIgnoreCase))
                return Linetype.Dot;
            return Linetype.Continuous;
        }

        private static AciColor ToAciColor(CadColor color, bool allowByLayer)
        {
            if (color.IsByLayer)
                return allowByLayer ? AciColor.ByLayer : AciColor.Default;

            if (color.AciIndex >= 1 && color.AciIndex <= 255)
                return new AciColor(color.AciIndex);

            return new AciColor(color.R, color.G, color.B);
        }

        private static CadColor FromAciColor(AciColor aci, bool isLayerColor)
        {
            if (aci == null)
                return isLayerColor ? CadColor.White : CadColor.ByLayer;

            if (!isLayerColor && (aci.IsByLayer || aci.IsByBlock))
                return CadColor.ByLayer;

            if (aci.Index == 7)
                return CadColor.White;

            return CadColor.FromRgb(aci.R, aci.G, aci.B, aci.Index);
        }

        private static string SanitizeLayerName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "0";

            char[] invalid = { '<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', '=', '`' };
            string cleaned = name.Trim();
            foreach (char c in invalid)
                cleaned = cleaned.Replace(c, '_');
            return string.IsNullOrWhiteSpace(cleaned) ? "0" : cleaned;
        }
    }
}
