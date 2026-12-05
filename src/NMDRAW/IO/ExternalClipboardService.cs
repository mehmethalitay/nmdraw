using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using SkiaSharp;

namespace NMDRAW.IO
{
    public enum ExternalClipboardKind
    {
        None,
        CadEntities,
        RasterImage
    }

    public sealed class ExternalClipboardPayload
    {
        public ExternalClipboardKind Kind { get; set; } = ExternalClipboardKind.None;
        public List<CadEntity> Entities { get; } = new List<CadEntity>();
        public SharedImageResource ImageResource { get; set; }
        public string SourceDescription { get; set; }
    }

    /// <summary>
    /// AutoCAD (AutoCAD.rXX geçici .dwg panosu + CF_ENHMETAFILE vektörleri), SVG, Windows Gezgini dosyaları
    /// ve ekran alıntısı / tarayıcı görsellerini Ctrl+V ile doğrudan NMDRAW içine aktaran servis.
    /// </summary>
    public class ExternalClipboardService
    {
        private const uint CF_ENHMETAFILE = 14;

        [DllImport("user32.dll")]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        private static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll")]
        private static extern IntPtr GetClipboardData(uint uFormat);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CopyEnhMetaFile(IntPtr hemfSrc, string lpszFile);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteEnhMetaFile(IntPtr hemf);

        private static readonly Regex RxDwgOrDxfPath = new Regex(
            @"[A-Za-z]:\\[^\x00-\x1F""<>|\r\n]*?\.(?:dwg|dxf)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly DwgService _dwgService = new DwgService();
        private readonly DxfService _dxfService = new DxfService();
        private readonly SvgPdfService _svgService = new SvgPdfService();

        public ExternalClipboardPayload TryExtractFromSystemClipboard()
        {
            IDataObject dataObj;
            try
            {
                dataObj = Clipboard.GetDataObject();
            }
            catch
            {
                return null;
            }

            if (dataObj == null)
                return null;

            string[] formats;
            try
            {
                formats = dataObj.GetFormats(autoConvert: true) ?? Array.Empty<string>();
            }
            catch
            {
                formats = Array.Empty<string>();
            }

            // 1. ÖNCELİK: AutoCAD Doğrudan Vektör Panosu ("AutoCAD.r15" .. "AutoCAD.r26", "AutoCAD*")
            var acadPayload = TryExtractAutoCadClipboard(dataObj, formats);
            if (acadPayload != null)
                return acadPayload;

            // 2. ÖNCELİK: Windows Gezgini'nden Kopyalanan Dosyalar (Ctrl+C ile .dwg, .dxf, .svg, .png, .jpg)
            if (dataObj.GetDataPresent(DataFormats.FileDrop))
            {
                var filePayload = TryExtractFileDrop(dataObj);
                if (filePayload != null)
                    return filePayload;
            }

            // 3. ÖNCELİK: SVG Vektör Panosu (Illustrator, Inkscape, Figma, CorelDRAW, Tarayıcı)
            var svgPayload = TryExtractSvgClipboard(dataObj, formats);
            if (svgPayload != null)
                return svgPayload;

            // 4. ÖNCELİK: Windows Enhanced Metafile (CF_ENHMETAFILE — ZWCAD, BricsCAD, CorelDRAW, Visio vektörleri)
            //    Not: Yalnızca panoda saf bitmap yokken veya gerçek vektör çizgiler içeriyorsa çalıştır
            bool hasBitmapImage = HasRasterFormat(dataObj, formats);
            if (!hasBitmapImage && IsClipboardFormatAvailable(CF_ENHMETAFILE))
            {
                var emfPayload = TryExtractEmfVectors();
                if (emfPayload != null && emfPayload.Entities.Count > 0)
                    return emfPayload;
            }

            // 5. ÖNCELİK: Pano Görseli (Win+Shift+S Ekran Alıntısı, AutoCAD/Tarayıcı/WhatsApp Resmi)
            if (hasBitmapImage)
            {
                var imgPayload = TryExtractClipboardBitmap(dataObj, formats);
                if (imgPayload != null)
                    return imgPayload;
            }

            // Eğer bitmap başarısız olduysa son çare olarak EMF vektörlerini dene
            if (IsClipboardFormatAvailable(CF_ENHMETAFILE))
            {
                var emfFallback = TryExtractEmfVectors();
                if (emfFallback != null && emfFallback.Entities.Count > 0)
                    return emfFallback;
            }

            return null;
        }

        #region 1. AutoCAD Doğrudan DWG Pano Okuyucu

        public ExternalClipboardPayload TryExtractAutoCadClipboard(IDataObject dataObj, string[] formats)
        {
            if (dataObj == null || formats == null)
                return null;

            foreach (string fmt in formats)
            {
                if (string.IsNullOrWhiteSpace(fmt))
                    continue;

                if (!fmt.StartsWith("AutoCAD", StringComparison.OrdinalIgnoreCase) &&
                    fmt.IndexOf("DWG", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                byte[] rawBytes = TryReadFormatBytes(dataObj, fmt);
                if (rawBytes == null || rawBytes.Length < 6)
                    continue;

                var extracted = ParseAutoCadClipboardBytes(rawBytes);
                if (extracted != null && extracted.Entities.Count > 0)
                    return extracted;
            }

            return null;
        }

        /// <summary>
        /// AutoCAD CLIPDATA yapısındaki geçici %TEMP%\A$C*.dwg dosya yolunu (ANSI veya UTF-16LE)
        /// ya da doğrudan gömülü AC10xx DWG ikili akışını çözümler.
        /// </summary>
        public ExternalClipboardPayload ParseAutoCadClipboardBytes(byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length < 6)
                return null;

            // A) Doğrudan gömülü DWG başlığı kontrolü ("AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032")
            if (rawBytes[0] == (byte)'A' && rawBytes[1] == (byte)'C' && rawBytes[2] == (byte)'1' && rawBytes[3] == (byte)'0')
            {
                try
                {
                    using (var ms = new MemoryStream(rawBytes))
                    {
                        var ents = _dwgService.ReadEntitiesFromDwgStream(ms);
                        if (ents.Count > 0)
                        {
                            var p = new ExternalClipboardPayload
                            {
                                Kind = ExternalClipboardKind.CadEntities,
                                SourceDescription = "AutoCAD Panosu (DWG)"
                            };
                            p.Entities.AddRange(ents);
                            return p;
                        }
                    }
                }
                catch { }
            }

            // B) AutoCAD CLIPDATA geçici dosya yolu taraması (hem ANSI/Default hem UTF-16LE Unicode)
            string[] candidateTexts =
            {
                Encoding.Default.GetString(rawBytes),
                Encoding.UTF8.GetString(rawBytes),
                Encoding.Unicode.GetString(rawBytes)
            };

            foreach (string txt in candidateTexts)
            {
                if (string.IsNullOrEmpty(txt)) continue;
                foreach (Match m in RxDwgOrDxfPath.Matches(txt))
                {
                    string candidatePath = m.Value.Trim();
                    if (!File.Exists(candidatePath))
                        continue;

                    var loaded = LoadVectorEntitiesFromFile(candidatePath, out string desc);
                    if (loaded != null && loaded.Count > 0)
                    {
                        var payload = new ExternalClipboardPayload
                        {
                            Kind = ExternalClipboardKind.CadEntities,
                            SourceDescription = "AutoCAD Panosu (" + desc + ")"
                        };
                        payload.Entities.AddRange(loaded);
                        return payload;
                    }
                }
            }

            return null;
        }

        #endregion

        #region 2. Dosya, SVG ve EMF Vektör Okuyucular

        private ExternalClipboardPayload TryExtractFileDrop(IDataObject dataObj)
        {
            try
            {
                if (!(dataObj.GetData(DataFormats.FileDrop) is string[] files) || files.Length == 0)
                    return null;

                string first = files[0];
                if (string.IsNullOrWhiteSpace(first) || !File.Exists(first))
                    return null;

                string ext = (Path.GetExtension(first) ?? string.Empty).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".webp")
                {
                    var res = SharedImageResource.FromFile(first);
                    return new ExternalClipboardPayload
                    {
                        Kind = ExternalClipboardKind.RasterImage,
                        ImageResource = res,
                        SourceDescription = Path.GetFileName(first)
                    };
                }

                var ents = LoadVectorEntitiesFromFile(first, out string label);
                if (ents != null && ents.Count > 0)
                {
                    var p = new ExternalClipboardPayload
                    {
                        Kind = ExternalClipboardKind.CadEntities,
                        SourceDescription = label
                    };
                    p.Entities.AddRange(ents);
                    return p;
                }
            }
            catch { }
            return null;
        }

        private List<CadEntity> LoadVectorEntitiesFromFile(string filePath, out string label)
        {
            label = Path.GetFileName(filePath);
            string ext = (Path.GetExtension(filePath) ?? string.Empty).ToLowerInvariant();
            try
            {
                if (ext == ".dwg")
                {
                    // AutoCAD geçici dosyayı paylaşım kilidiyle açık tutabileceğinden FileShare.ReadWrite ile kopyalayarak oku
                    using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var ms = new MemoryStream())
                    {
                        fs.CopyTo(ms);
                        ms.Position = 0;
                        return _dwgService.ReadEntitiesFromDwgStream(ms);
                    }
                }

                if (ext == ".dxf")
                {
                    var tempDoc = new Core.CadDocument();
                    _dxfService.LoadWithReport(filePath, tempDoc);
                    return tempDoc.Entities.ToList();
                }

                if (ext == ".svg")
                {
                    return _svgService.LoadSvgEntities(filePath);
                }
            }
            catch { }
            return null;
        }

        private ExternalClipboardPayload TryExtractSvgClipboard(IDataObject dataObj, string[] formats)
        {
            foreach (string fmt in formats)
            {
                if (!string.Equals(fmt, "image/svg+xml", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(fmt, "SVG", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                byte[] bytes = TryReadFormatBytes(dataObj, fmt);
                if (bytes != null && bytes.Length > 10)
                {
                    string xml = Encoding.UTF8.GetString(bytes).Trim('\0', '\uFEFF', ' ', '\r', '\n');
                    var ents = _svgService.ParseSvgContent(xml);
                    if (ents.Count > 0)
                    {
                        var p = new ExternalClipboardPayload
                        {
                            Kind = ExternalClipboardKind.CadEntities,
                            SourceDescription = "SVG Panosu"
                        };
                        p.Entities.AddRange(ents);
                        return p;
                    }
                }
            }

            // Düz metin olarak <svg ...> kopyalanmışsa onu da yakala
            try
            {
                if (dataObj.GetDataPresent(DataFormats.UnicodeText))
                {
                    string txt = dataObj.GetData(DataFormats.UnicodeText) as string;
                    if (!string.IsNullOrWhiteSpace(txt) && txt.IndexOf("<svg", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var ents = _svgService.ParseSvgContent(txt);
                        if (ents.Count > 0)
                        {
                            var p = new ExternalClipboardPayload
                            {
                                Kind = ExternalClipboardKind.CadEntities,
                                SourceDescription = "SVG Metin Panosu"
                            };
                            p.Entities.AddRange(ents);
                            return p;
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        private ExternalClipboardPayload TryExtractEmfVectors()
        {
            IntPtr hEmfCopy = IntPtr.Zero;
            bool opened = false;
            try
            {
                if (!OpenClipboard(IntPtr.Zero))
                    return null;
                opened = true;

                IntPtr hClipEmf = GetClipboardData(CF_ENHMETAFILE);
                if (hClipEmf == IntPtr.Zero)
                    return null;

                hEmfCopy = CopyEnhMetaFile(hClipEmf, null);
                CloseClipboard();
                opened = false;

                if (hEmfCopy == IntPtr.Zero)
                    return null;

                var parsed = ParseEnhMetafileRecords(hEmfCopy);
                if (parsed.Count > 0)
                {
                    var p = new ExternalClipboardPayload
                    {
                        Kind = ExternalClipboardKind.CadEntities,
                        SourceDescription = "CAD Vektör Panosu (EMF)"
                    };
                    p.Entities.AddRange(parsed);
                    return p;
                }
            }
            catch
            {
                // Güvenli geri dönüş
            }
            finally
            {
                if (opened) CloseClipboard();
                if (hEmfCopy != IntPtr.Zero) DeleteEnhMetaFile(hEmfCopy);
            }

            return null;
        }

        private static List<CadEntity> ParseEnhMetafileRecords(IntPtr hEmf)
        {
            var entities = new List<CadEntity>();
            using (var meta = new Metafile(hEmf, deleteEmf: false))
            {
                var header = meta.GetMetafileHeader();
                var boundsPx = header.Bounds;
                double scaleMm = 0.25;
                if (boundsPx.Width > 0 && header.DpiX > 1f)
                {
                    scaleMm = 25.4 / Math.Max(72.0, header.DpiX);
                }

                double maxYPx = boundsPx.Bottom;
                Point2D curMove = Point2D.Zero;

                Point2D ToCad(int x, int y) => new Point2D((x - boundsPx.Left) * scaleMm, (maxYPx - y) * scaleMm);

                using (var bmp = new System.Drawing.Bitmap(4, 4))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.EnumerateMetafile(meta, System.Drawing.Point.Empty, (recordType, flags, dataSize, data, callbackData) =>
                    {
                        if (data == IntPtr.Zero || dataSize < 4)
                            return true;

                        int typeCode = (int)recordType;
                        try
                        {
                            switch (typeCode)
                            {
                                case 27: // EMR_MOVETOEX
                                    if (dataSize >= 8)
                                        curMove = ToCad(Marshal.ReadInt32(data, 0), Marshal.ReadInt32(data, 4));
                                    break;

                                case 54: // EMR_LINETO
                                    if (dataSize >= 8)
                                    {
                                        Point2D next = ToCad(Marshal.ReadInt32(data, 0), Marshal.ReadInt32(data, 4));
                                        if (curMove.DistanceTo(next) > 1e-4)
                                            entities.Add(new CadLine(curMove, next));
                                        curMove = next;
                                    }
                                    break;

                                case 4:  // EMR_POLYLINE (32-bit noktalar: Bounds(16) + Count(4) + Points)
                                case 3:  // EMR_POLYGON
                                    if (dataSize >= 28)
                                    {
                                        bool closed = (typeCode == 3);
                                        int cnt = Marshal.ReadInt32(data, 16);
                                        if (cnt >= 2 && cnt <= 50000 && 20 + cnt * 8 <= dataSize)
                                        {
                                            var verts = new List<PolylineVertex>(cnt);
                                            for (int i = 0; i < cnt; i++)
                                            {
                                                int px = Marshal.ReadInt32(data, 20 + i * 8);
                                                int py = Marshal.ReadInt32(data, 24 + i * 8);
                                                verts.Add(new PolylineVertex(ToCad(px, py), 0.0));
                                            }
                                            entities.Add(new CadPolyline(verts, closed));
                                        }
                                    }
                                    break;

                                case 87: // EMR_POLYLINE16 (16-bit noktalar: Bounds(16) + Count(4) + ShortPoints)
                                case 86: // EMR_POLYGON16
                                    if (dataSize >= 24)
                                    {
                                        bool closed = (typeCode == 86);
                                        int cnt = Marshal.ReadInt32(data, 16);
                                        if (cnt >= 2 && cnt <= 50000 && 20 + cnt * 4 <= dataSize)
                                        {
                                            var verts = new List<PolylineVertex>(cnt);
                                            for (int i = 0; i < cnt; i++)
                                            {
                                                short px = Marshal.ReadInt16(data, 20 + i * 4);
                                                short py = Marshal.ReadInt16(data, 22 + i * 4);
                                                verts.Add(new PolylineVertex(ToCad(px, py), 0.0));
                                            }
                                            entities.Add(new CadPolyline(verts, closed));
                                        }
                                    }
                                    break;

                                case 90: // EMR_POLYPOLYLINE16
                                case 91: // EMR_POLYPOLYGON16
                                    if (dataSize >= 28)
                                    {
                                        bool closed = (typeCode == 91);
                                        int nPolys = Marshal.ReadInt32(data, 16);
                                        int totalPts = Marshal.ReadInt32(data, 20);
                                        int countsEnd = 24 + nPolys * 4;
                                        if (nPolys > 0 && nPolys <= 10000 && totalPts > 0 && countsEnd + totalPts * 4 <= dataSize)
                                        {
                                            int ptOffset = countsEnd;
                                            for (int p = 0; p < nPolys; p++)
                                            {
                                                int polyCnt = Marshal.ReadInt32(data, 24 + p * 4);
                                                if (polyCnt >= 2 && ptOffset + polyCnt * 4 <= dataSize)
                                                {
                                                    var verts = new List<PolylineVertex>(polyCnt);
                                                    for (int i = 0; i < polyCnt; i++)
                                                    {
                                                        short px = Marshal.ReadInt16(data, ptOffset + i * 4);
                                                        short py = Marshal.ReadInt16(data, ptOffset + i * 4 + 2);
                                                        verts.Add(new PolylineVertex(ToCad(px, py), 0.0));
                                                    }
                                                    entities.Add(new CadPolyline(verts, closed));
                                                }
                                                ptOffset += polyCnt * 4;
                                            }
                                        }
                                    }
                                    break;
                            }
                        }
                        catch { }

                        return true;
                    });
                }
            }

            return entities;
        }

        #endregion

        #region 3. Pano Görseli (PNG / Bitmap) Yakalayıcı

        private static bool HasRasterFormat(IDataObject dataObj, string[] formats)
        {
            try
            {
                if (Clipboard.ContainsImage())
                    return true;
            }
            catch { }

            foreach (string f in formats)
            {
                if (string.Equals(f, "PNG", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(f, DataFormats.Bitmap, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(f, DataFormats.Dib, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static ExternalClipboardPayload TryExtractClipboardBitmap(IDataObject dataObj, string[] formats)
        {
            // 1. Önce saydamlığı koruyan doğrudan "PNG" akışını dene
            foreach (string f in formats)
            {
                if (string.Equals(f, "PNG", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(f, "image/png", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] pngBytes = TryReadFormatBytes(dataObj, f);
                    if (pngBytes != null && pngBytes.Length > 24)
                    {
                        var res = new SharedImageResource(pngBytes);
                        if (res.GetBitmap() != null)
                        {
                            return new ExternalClipboardPayload
                            {
                                Kind = ExternalClipboardKind.RasterImage,
                                ImageResource = res,
                                SourceDescription = "Pano Görseli (PNG)"
                            };
                        }
                    }
                }
            }

            // 2. WPF BitmapSource (Win+Shift+S, Ekran Alıntısı, Paint, WhatsApp, Chrome)
            try
            {
                BitmapSource bmpSource = Clipboard.GetImage();
                if (bmpSource != null)
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bmpSource));
                    using (var ms = new MemoryStream())
                    {
                        encoder.Save(ms);
                        var res = new SharedImageResource(ms.ToArray());
                        if (res.GetBitmap() != null)
                        {
                            return new ExternalClipboardPayload
                            {
                                Kind = ExternalClipboardKind.RasterImage,
                                ImageResource = res,
                                SourceDescription = "Pano Görseli"
                            };
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        private static byte[] TryReadFormatBytes(IDataObject dataObj, string format)
        {
            try
            {
                object raw = dataObj.GetData(format);
                if (raw is MemoryStream ms)
                    return ms.ToArray();
                if (raw is Stream st)
                {
                    using (var copy = new MemoryStream())
                    {
                        if (st.CanSeek) st.Position = 0;
                        st.CopyTo(copy);
                        return copy.ToArray();
                    }
                }
                if (raw is byte[] arr)
                    return arr;
            }
            catch { }
            return null;
        }

        #endregion
    }
}
