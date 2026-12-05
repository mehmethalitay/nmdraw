using System;
using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Geometry
{
    public enum VectorizeDetailPreset
    {
        /// <summary>En az çizgi/yay sayısı, temiz geometrik hatlar (0.55 px tolerans).</summary>
        CleanMinimal,
        /// <summary>Varsayılan: şekilden şaşmadan minimum yay ve doğru kullanımı (0.42 px tolerans).</summary>
        BalancedExact,
        /// <summary>En ince mikro girintileri dahi birebir korur (0.26 px tolerans).</summary>
        HighDetail
    }

    public sealed class VectorizeOptions
    {
        /// <summary>0 = Otomatik Otsu eşikleme, 1..254 = manuel parlaklık eşiği.</summary>
        public int Threshold { get; set; } = 0;

        /// <summary>Otomatik zemin algılamayı tersine çevir.</summary>
        public bool InvertPolarity { get; set; } = false;

        /// <summary>Çıktı hedef genişliği (mm). 0 veya negatifse 1 px = 0.25 mm ölçeği kullanılır.</summary>
        public double TargetWidthMm { get; set; } = 200.0;

        /// <summary>Sol-alt yerleşim koordinatı (mm).</summary>
        public Point2D OriginWorld { get; set; } = Point2D.Zero;

        /// <summary>Toz/leke eleme için minimum kontur çevresi (piksel).</summary>
        public double MinPerimeterPx { get; set; } = 8.0;

        /// <summary>Detay ve segment optimizasyon seviyesi.</summary>
        public VectorizeDetailPreset DetailPreset { get; set; } = VectorizeDetailPreset.BalancedExact;

        /// <summary>Maksimum izin verilen piksel sapması (detay seviyesine göre otomatik belirlenir).</summary>
        public double EffectiveMaxErrorPx
        {
            get
            {
                switch (DetailPreset)
                {
                    case VectorizeDetailPreset.CleanMinimal: return 0.58;
                    case VectorizeDetailPreset.HighDetail: return 0.26;
                    default: return 0.42;
                }
            }
        }
    }

    public sealed class VectorizeResult
    {
        public List<CadEntity> Entities { get; } = new List<CadEntity>();
        public int DetectedCircleCount { get; set; }
        public int PolylineContourCount { get; set; }
        public int TotalSegmentCount { get; set; }
        public int UsedThreshold { get; set; }
    }

    /// <summary>
    /// Yüksek Hassasiyetli Görsel -> CAD/DXF Vektörleştirme Motoru:
    /// 1) Otsu otomatik eşikleme + saydam PNG alfa ve koyu/açık arka plan otomatik algılama,
    /// 2) Bilinear alt-piksel (0.05 px) Marching Squares kontur çıkarma (piksel merdivenlenmesini önler),
    /// 3) Köşe koruyucu sıfır-büzüşmeli Taubin yumuşatma,
    /// 4) Doğrudan tam Çember (CadCircle) tanıma + minimum segmentli Doğru & Dairesel Yay (Bulge) uydurma
    ///    (şekilden şaşmadan minimum segment kullanır; karmaşık eğrilerde hata sınırını aşmamak için gereken kadar böler).
    /// </summary>
    public static class RasterToVectorService
    {
        private struct DirectedEdge
        {
            public Point2D Start;
            public Point2D End;
            public int NextKey;
        }

        public static VectorizeResult VectorizeBitmap(SKBitmap sourceBitmap, VectorizeOptions options = null)
        {
            var result = new VectorizeResult();
            if (sourceBitmap == null || sourceBitmap.Width < 2 || sourceBitmap.Height < 2)
                return result;

            if (options == null)
                options = new VectorizeOptions();

            // Çok yüksek çözünürlüklü fotoğraflarda (örn. 6000x4000) hem hız hem leke temizliği için 1800 px'e orantılı örnekle
            SKBitmap workBmp = sourceBitmap;
            bool ownsWorkBmp = false;
            int maxDim = Math.Max(sourceBitmap.Width, sourceBitmap.Height);
            if (maxDim > 1800)
            {
                double downScale = 1800.0 / maxDim;
                int nw = Math.Max(4, (int)Math.Round(sourceBitmap.Width * downScale));
                int nh = Math.Max(4, (int)Math.Round(sourceBitmap.Height * downScale));
                workBmp = sourceBitmap.Resize(new SKImageInfo(nw, nh, SKColorType.Bgra8888, SKAlphaType.Unpremul), SKFilterQuality.Medium);
                ownsWorkBmp = workBmp != null;
                if (workBmp == null) workBmp = sourceBitmap;
            }

            try
            {
                int w = workBmp.Width;
                int h = workBmp.Height;

                float[,] field = BuildNormalizedForegroundField(workBmp, options, out int usedThreshold);
                result.UsedThreshold = usedThreshold;

                List<List<Point2D>> rawLoops = ExtractSubpixelMarchingSquaresLoops(field, w, h);

                double mmPerPx = options.TargetWidthMm > 0.01
                    ? (options.TargetWidthMm / w)
                    : 0.25;

                double maxErrPx = options.EffectiveMaxErrorPx;

                for (int i = 0; i < rawLoops.Count; i++)
                {
                    List<Point2D> loopPx = rawLoops[i];
                    if (loopPx.Count < 4)
                        continue;

                    bool isClosed = loopPx[0].DistanceTo(loopPx[loopPx.Count - 1]) <= 1.25;
                    if (isClosed && loopPx.Count > 3 && loopPx[0].DistanceTo(loopPx[loopPx.Count - 1]) <= 1e-4)
                        loopPx.RemoveAt(loopPx.Count - 1);

                    double perimPx = ComputeLoopPerimeter(loopPx, isClosed);
                    if (perimPx < options.MinPerimeterPx)
                        continue;

                    if (isClosed)
                    {
                        double areaPx = Math.Abs(ComputeSignedArea(loopPx));
                        if (areaPx < 4.5)
                            continue;
                    }

                    // Köşeleri koruyarak 1-piksellik merdiven titremesini sönümle
                    bool[] sharpMask = DetectSharpCorners(loopPx, isClosed, cornerAngleDegThreshold: 27.0);
                    List<Point2D> smoothedPx = ApplyCornerPreservingTaubinSmooth(loopPx, sharpMask, isClosed, iterations: 2);

                    // Piksel -> CAD Dünya (mm, Y yukarı) dönüşümü
                    var worldPts = new List<Point2D>(smoothedPx.Count);
                    for (int k = 0; k < smoothedPx.Count; k++)
                    {
                        double wx = options.OriginWorld.X + smoothedPx[k].X * mmPerPx;
                        double wy = options.OriginWorld.Y + (h - smoothedPx[k].Y) * mmPerPx;
                        worldPts.Add(new Point2D(wx, wy));
                    }

                    double maxErrMm = maxErrPx * mmPerPx;

                    // 1. Dahili Tam Çember (CadCircle) Testi
                    if (isClosed && worldPts.Count >= 10 && TryFitExactCircle(worldPts, mmPerPx, out Point2D circleCenter, out double circleRadius))
                    {
                        result.Entities.Add(new CadCircle(circleCenter, circleRadius));
                        result.DetectedCircleCount++;
                        result.TotalSegmentCount++;
                        continue;
                    }

                    // 2. Minimum Segmentli Doğru + Dairesel Yay (Bulge) Kontur Uydurma
                    CadEntity fitted = FitOptimalCadContour(worldPts, sharpMask, isClosed, maxErrMm);
                    if (fitted != null)
                    {
                        result.Entities.Add(fitted);
                        result.PolylineContourCount++;
                        if (fitted is CadPolyline pl)
                            result.TotalSegmentCount += pl.SegmentCount;
                        else
                            result.TotalSegmentCount++;
                    }
                }

                return result;
            }
            finally
            {
                if (ownsWorkBmp && workBmp != null && !ReferenceEquals(workBmp, sourceBitmap))
                    workBmp.Dispose();
            }
        }

        #region 1. Ön-Plan Alanı (Alfa + Otsu + Koyu/Açık Arka Plan Algılama)

        private static float[,] BuildNormalizedForegroundField(SKBitmap bmp, VectorizeOptions options, out int usedThreshold)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            var rawLum = new byte[w, h];
            var rawAlpha = new byte[w, h];

            int minAlpha = 255;
            int maxAlpha = 0;
            int transparentCount = 0;

            SKColor[] pixels = bmp.Pixels;
            int total = w * h;
            for (int y = 0; y < h; y++)
            {
                int rowOffset = y * w;
                for (int x = 0; x < w; x++)
                {
                    SKColor c = pixels[rowOffset + x];
                    byte a = c.Alpha;
                    rawAlpha[x, y] = a;
                    if (a < minAlpha) minAlpha = a;
                    if (a > maxAlpha) maxAlpha = a;
                    if (a < 128) transparentCount++;

                    // Saydam pikselleri beyaz zeminle harmanla
                    int r = (c.Red * a + 255 * (255 - a)) / 255;
                    int g = (c.Green * a + 255 * (255 - a)) / 255;
                    int b = (c.Blue * a + 255 * (255 - a)) / 255;
                    rawLum[x, y] = (byte)((r * 77 + g * 150 + b * 29) >> 8);
                }
            }

            // Saydam arka planlı PNG ise doğrudan alfa kanalının siluetini kullan!
            bool useAlphaSilhouette = minAlpha < 32 &&
                                      maxAlpha > 200 &&
                                      transparentCount > total * 0.04 &&
                                      transparentCount < total * 0.98;

            var scalar = new float[w + 2, h + 2]; // 1 piksel dış boşluk çerçevesi konturların kenarda temiz kapanmasını sağlar

            if (useAlphaSilhouette && options.Threshold <= 0)
            {
                usedThreshold = 128;
                bool inv = options.InvertPolarity;
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        float v = rawAlpha[x, y] / 255.0f;
                        scalar[x + 1, y + 1] = inv ? (1.0f - v) : v;
                    }
                }
            }
            else
            {
                usedThreshold = (options.Threshold >= 1 && options.Threshold <= 254)
                    ? options.Threshold
                    : ComputeOtsuThreshold(rawLum, w, h);

                // Dış çerçeve ortalamasına bakarak zeminin koyu mu (örn. AutoCAD ekran görüntüsü) yoksa açık mı olduğunu otomatik bul
                long borderSum = 0;
                int borderSamples = 0;
                for (int x = 0; x < w; x++)
                {
                    borderSum += rawLum[x, 0] + rawLum[x, h - 1];
                    borderSamples += 2;
                }
                for (int y = 1; y < h - 1; y++)
                {
                    borderSum += rawLum[0, y] + rawLum[w - 1, y];
                    borderSamples += 2;
                }
                double borderAvg = borderSamples > 0 ? (double)borderSum / borderSamples : 255.0;
                bool darkBackground = borderAvg < usedThreshold;
                if (options.InvertPolarity)
                    darkBackground = !darkBackground;

                float thrNorm = usedThreshold / 255.0f;
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        float lumNorm = rawLum[x, y] / 255.0f;
                        // İzo-seviye 0.5 olacak şekilde normalize et
                        float diff = darkBackground ? (lumNorm - thrNorm) : (thrNorm - lumNorm);
                        float mapped = 0.5f + diff * 1.6f;
                        if (mapped < 0f) mapped = 0f;
                        else if (mapped > 1f) mapped = 1f;
                        scalar[x + 1, y + 1] = mapped;
                    }
                }
            }

            // Hafif 3x3 Gauss yumuşatma (JPEG bloklanmasını ve tek piksel merdivenini kırar)
            int fw = w + 2;
            int fh = h + 2;
            var blurred = new float[fw, fh];
            for (int y = 1; y < fh - 1; y++)
            {
                for (int x = 1; x < fw - 1; x++)
                {
                    float sum =
                        scalar[x - 1, y - 1] + 2f * scalar[x, y - 1] + scalar[x + 1, y - 1] +
                        2f * scalar[x - 1, y] + 4f * scalar[x, y] + 2f * scalar[x + 1, y] +
                        scalar[x - 1, y + 1] + 2f * scalar[x, y + 1] + scalar[x + 1, y + 1];
                    blurred[x, y] = sum * (1.0f / 16.0f);
                }
            }

            return blurred;
        }

        private static int ComputeOtsuThreshold(byte[,] lum, int w, int h)
        {
            int[] hist = new int[256];
            int total = w * h;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    hist[lum[x, y]]++;

            double sumAll = 0.0;
            for (int i = 0; i < 256; i++)
                sumAll += i * (double)hist[i];

            double sumB = 0.0;
            int wB = 0;
            double maxVar = -1.0;
            int bestThr = 128;

            for (int t = 1; t < 255; t++)
            {
                wB += hist[t - 1];
                if (wB == 0) continue;
                int wF = total - wB;
                if (wF == 0) break;

                sumB += (t - 1) * (double)hist[t - 1];
                double mB = sumB / wB;
                double mF = (sumAll - sumB) / wF;
                double diff = mB - mF;
                double betweenVar = (double)wB * wF * diff * diff;
                if (betweenVar > maxVar)
                {
                    maxVar = betweenVar;
                    bestThr = t;
                }
            }

            return Math.Max(20, Math.Min(235, bestThr));
        }

        #endregion

        #region 2. Bilinear Alt-Piksel Marching Squares Kontur Çıkarımı

        private static List<List<Point2D>> ExtractSubpixelMarchingSquaresLoops(float[,] field, int origW, int origH)
        {
            const float iso = 0.5f;
            int cellsX = origW + 1;
            int cellsY = origH + 1;

            // Her hücre kenarına benzersiz tamsayı anahtarı vererek yönlü kenarları O(N) zamanda zincirle!
            // Yatay kenar (x, y) -> (x+1, y): key = 2 * (y * (cellsX + 1) + x)
            // Dikey kenar (x, y) -> (x, y+1): key = 2 * (y * (cellsX + 1) + x) + 1
            int stride = cellsX + 1;
            int HEdgeKey(int x, int y) => 2 * (y * stride + x);
            int VEdgeKey(int x, int y) => 2 * (y * stride + x) + 1;

            Point2D InterpH(int x, int y, float v0, float v1)
            {
                float denom = v1 - v0;
                double t = Math.Abs(denom) > 1e-6f ? (iso - v0) / denom : 0.5;
                if (t < 0.0) t = 0.0; else if (t > 1.0) t = 1.0;
                // 1 piksellik dış çerçeve ofsetini (-0.5) geri çıkar
                return new Point2D((x - 0.5) + t, (y - 0.5));
            }

            Point2D InterpV(int x, int y, float v0, float v1)
            {
                float denom = v1 - v0;
                double t = Math.Abs(denom) > 1e-6f ? (iso - v0) / denom : 0.5;
                if (t < 0.0) t = 0.0; else if (t > 1.0) t = 1.0;
                return new Point2D((x - 0.5), (y - 0.5) + t);
            }

            var outgoing = new Dictionary<int, DirectedEdge>(origW * 4);

            void AddSeg(int startEdgeKey, Point2D startPt, int endEdgeKey, Point2D endPt)
            {
                if (!outgoing.ContainsKey(startEdgeKey))
                {
                    outgoing[startEdgeKey] = new DirectedEdge
                    {
                        Start = startPt,
                        End = endPt,
                        NextKey = endEdgeKey
                    };
                }
            }

            for (int y = 0; y < cellsY; y++)
            {
                for (int x = 0; x < cellsX; x++)
                {
                    float vTL = field[x, y];
                    float vTR = field[x + 1, y];
                    float vBR = field[x + 1, y + 1];
                    float vBL = field[x, y + 1];

                    int mask = 0;
                    if (vTL >= iso) mask |= 8;
                    if (vTR >= iso) mask |= 4;
                    if (vBR >= iso) mask |= 2;
                    if (vBL >= iso) mask |= 1;

                    if (mask == 0 || mask == 15)
                        continue;

                    int kTop = HEdgeKey(x, y);
                    int kRight = VEdgeKey(x + 1, y);
                    int kBottom = HEdgeKey(x, y + 1);
                    int kLeft = VEdgeKey(x, y);

                    Point2D pTop = default, pRight = default, pBottom = default, pLeft = default;
                    if (((mask >> 3) & 1) != ((mask >> 2) & 1)) pTop = InterpH(x, y, vTL, vTR);
                    if (((mask >> 2) & 1) != ((mask >> 1) & 1)) pRight = InterpV(x + 1, y, vTR, vBR);
                    if (((mask >> 1) & 1) != (mask & 1)) pBottom = InterpH(x, y + 1, vBL, vBR);
                    if (((mask >> 3) & 1) != (mask & 1)) pLeft = InterpV(x, y, vTL, vBL);

                    switch (mask)
                    {
                        case 1: AddSeg(kBottom, pBottom, kLeft, pLeft); break;
                        case 2: AddSeg(kRight, pRight, kBottom, pBottom); break;
                        case 3: AddSeg(kRight, pRight, kLeft, pLeft); break;
                        case 4: AddSeg(kTop, pTop, kRight, pRight); break;
                        case 6: AddSeg(kTop, pTop, kBottom, pBottom); break;
                        case 7: AddSeg(kTop, pTop, kLeft, pLeft); break;
                        case 8: AddSeg(kLeft, pLeft, kTop, pTop); break;
                        case 9: AddSeg(kBottom, pBottom, kTop, pTop); break;
                        case 11: AddSeg(kRight, pRight, kTop, pTop); break;
                        case 12: AddSeg(kLeft, pLeft, kRight, pRight); break;
                        case 13: AddSeg(kBottom, pBottom, kRight, pRight); break;
                        case 14: AddSeg(kLeft, pLeft, kBottom, pBottom); break;

                        case 5: // Eyer noktası (TR + BL dolu)
                        {
                            float centerAvg = 0.25f * (vTL + vTR + vBR + vBL);
                            if (centerAvg >= iso)
                            {
                                AddSeg(kTop, pTop, kLeft, pLeft);
                                AddSeg(kBottom, pBottom, kRight, pRight);
                            }
                            else
                            {
                                AddSeg(kTop, pTop, kRight, pRight);
                                AddSeg(kBottom, pBottom, kLeft, pLeft);
                            }
                            break;
                        }

                        case 10: // Eyer noktası (TL + BR dolu)
                        {
                            float centerAvg = 0.25f * (vTL + vTR + vBR + vBL);
                            if (centerAvg >= iso)
                            {
                                AddSeg(kRight, pRight, kTop, pTop);
                                AddSeg(kLeft, pLeft, kBottom, pBottom);
                            }
                            else
                            {
                                AddSeg(kLeft, pLeft, kTop, pTop);
                                AddSeg(kRight, pRight, kBottom, pBottom);
                            }
                            break;
                        }
                    }
                }
            }

            var loops = new List<List<Point2D>>();
            var visited = new HashSet<int>();

            foreach (var kv in outgoing)
            {
                int startKey = kv.Key;
                if (visited.Contains(startKey))
                    continue;

                var pts = new List<Point2D>(64);
                int curKey = startKey;
                int guard = 0;
                const int maxSteps = 200000;

                while (guard++ < maxSteps && !visited.Contains(curKey) && outgoing.TryGetValue(curKey, out DirectedEdge edge))
                {
                    visited.Add(curKey);
                    if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(edge.Start) > 1e-4)
                        pts.Add(edge.Start);
                    curKey = edge.NextKey;
                }

                if (curKey == startKey && pts.Count >= 3)
                {
                    pts.Add(pts[0]); // Kapalı döngü
                }

                if (pts.Count >= 4)
                    loops.Add(pts);
            }

            return loops;
        }

        #endregion

        #region 3. Köşe Tespiti ve Köşe Koruyucu Taubin Yumuşatma

        private static bool[] DetectSharpCorners(List<Point2D> pts, bool isClosed, double cornerAngleDegThreshold)
        {
            int n = pts.Count;
            var corners = new bool[n];
            if (n < 6) return corners;

            const int arm = 3;
            var angles = new double[n];
            int start = isClosed ? 0 : arm;
            int end = isClosed ? n : (n - arm);

            for (int i = start; i < end; i++)
            {
                Point2D pPrev = pts[(i - arm + n) % n];
                Point2D pCur = pts[i];
                Point2D pNext = pts[(i + arm) % n];

                double v1x = pCur.X - pPrev.X;
                double v1y = pCur.Y - pPrev.Y;
                double v2x = pNext.X - pCur.X;
                double v2y = pNext.Y - pCur.Y;

                double len1 = Math.Sqrt(v1x * v1x + v1y * v1y);
                double len2 = Math.Sqrt(v2x * v2x + v2y * v2y);
                if (len1 < 1e-6 || len2 < 1e-6) continue;

                double cos = Math.Max(-1.0, Math.Min(1.0, (v1x * v2x + v1y * v2y) / (len1 * len2)));
                angles[i] = Math.Acos(cos) * 180.0 / Math.PI;
            }

            // Yerel maksimum bastırma (aynı köşede art arda 3 nokta seçilmesin)
            for (int i = start; i < end; i++)
            {
                double a = angles[i];
                if (a < cornerAngleDegThreshold) continue;

                bool isLocalMax = true;
                for (int d = -2; d <= 2; d++)
                {
                    if (d == 0) continue;
                    int idx = isClosed ? ((i + d + n) % n) : (i + d);
                    if (idx < 0 || idx >= n) continue;
                    if (angles[idx] > a)
                    {
                        isLocalMax = false;
                        break;
                    }
                }
                if (isLocalMax)
                    corners[i] = true;
            }

            if (!isClosed && n >= 2)
            {
                corners[0] = true;
                corners[n - 1] = true;
            }

            return corners;
        }

        private static List<Point2D> ApplyCornerPreservingTaubinSmooth(List<Point2D> pts, bool[] lockedCorners, bool isClosed, int iterations)
        {
            int n = pts.Count;
            if (n < 5) return new List<Point2D>(pts);

            var cur = new Point2D[n];
            var next = new Point2D[n];
            pts.CopyTo(cur);

            const double lambda = 0.42;
            const double mu = -0.44;

            void Step(double factor)
            {
                for (int i = 0; i < n; i++)
                {
                    if (lockedCorners[i] || (!isClosed && (i == 0 || i == n - 1)))
                    {
                        next[i] = cur[i];
                        continue;
                    }

                    int prevIdx = (i - 1 + n) % n;
                    int nextIdx = (i + 1) % n;
                    double avgX = 0.5 * (cur[prevIdx].X + cur[nextIdx].X);
                    double avgY = 0.5 * (cur[prevIdx].Y + cur[nextIdx].Y);

                    next[i] = new Point2D(
                        cur[i].X + factor * (avgX - cur[i].X),
                        cur[i].Y + factor * (avgY - cur[i].Y));
                }

                var tmp = cur;
                cur = next;
                next = tmp;
            }

            for (int it = 0; it < iterations; it++)
            {
                Step(lambda);
                Step(mu);
            }

            return new List<Point2D>(cur);
        }

        #endregion

        #region 4. Doğal Çember Tanıma & Minimum Segmentli Doğru + Dairesel Yay (Bulge) Uydurma

        private static bool TryFitExactCircle(List<Point2D> pts, double mmPerPx, out Point2D center, out double radius)
        {
            center = Point2D.Zero;
            radius = 0.0;
            int n = pts.Count;
            if (n < 8) return false;

            // Kåsa Cebirsel En Küçük Kareler Çember Uydurma (merkez kaydırmalı kararlı form)
            double meanX = 0.0, meanY = 0.0;
            for (int i = 0; i < n; i++)
            {
                meanX += pts[i].X;
                meanY += pts[i].Y;
            }
            meanX /= n;
            meanY /= n;

            double suu = 0.0, suv = 0.0, svv = 0.0;
            double suuu = 0.0, svvv = 0.0, suvv = 0.0, svuu = 0.0;

            for (int i = 0; i < n; i++)
            {
                double u = pts[i].X - meanX;
                double v = pts[i].Y - meanY;
                double uu = u * u;
                double vv = v * v;
                suu += uu;
                svv += vv;
                suv += u * v;
                suuu += uu * u;
                svvv += vv * v;
                suvv += u * vv;
                svuu += v * uu;
            }

            double det = suu * svv - suv * suv;
            if (Math.Abs(det) < 1e-10)
                return false;

            double rhs1 = 0.5 * (suuu + suvv);
            double rhs2 = 0.5 * (svvv + svuu);

            double uc = (rhs1 * svv - rhs2 * suv) / det;
            double vc = (suu * rhs2 - suv * rhs1) / det;

            center = new Point2D(meanX + uc, meanY + vc);

            double sumR = 0.0;
            for (int i = 0; i < n; i++)
                sumR += center.DistanceTo(pts[i]);
            radius = sumR / n;

            if (radius <= 1e-4)
                return false;

            // Tüm noktaların çembere radyal sapmasını (piksel + oransal RMS ve tepe sınırı) ve 360° açısal kapsamasını denetle
            double maxAllowedPeak = Math.Max(1.15 * mmPerPx, radius * 0.022);
            double maxAllowedRms = Math.Max(0.48 * mmPerPx, radius * 0.009);
            double maxErr = 0.0;
            double sumErrSq = 0.0;
            int octantMask = 0;
            for (int i = 0; i < n; i++)
            {
                double d = center.DistanceTo(pts[i]);
                double err = Math.Abs(d - radius);
                sumErrSq += err * err;
                if (err > maxErr)
                {
                    maxErr = err;
                    if (maxErr > maxAllowedPeak)
                        return false;
                }

                double ang = center.AngleToDegrees(pts[i]);
                int oct = ((int)Math.Floor(ang / 45.0)) & 7;
                octantMask |= (1 << oct);
            }

            double rmsErr = Math.Sqrt(sumErrSq / n);
            return octantMask == 0xFF && rmsErr <= maxAllowedRms; // 8 dilimin tamamını (360°) sarmalı ve RMS çok düşük olmalı
        }

        private static CadEntity FitOptimalCadContour(List<Point2D> worldPts, bool[] sharpCorners, bool isClosed, double maxErrMm)
        {
            int n = worldPts.Count;
            if (n < 2) return null;

            var cornerIndices = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (sharpCorners[i])
                    cornerIndices.Add(i);
            }

            var outVertices = new List<PolylineVertex>();

            if (isClosed)
            {
                // En belirgin köşeden (köşe yoksa en sol-alt noktadan) zinciri başlat
                int startIdx = cornerIndices.Count > 0 ? cornerIndices[0] : FindBottomLeftIndex(worldPts);

                var orderedPts = new List<Point2D>(n + 1);
                var orderedCornerIndices = new List<int> { 0 };

                for (int k = 0; k < n; k++)
                {
                    int origIdx = (startIdx + k) % n;
                    orderedPts.Add(worldPts[origIdx]);
                    if (k > 0 && sharpCorners[origIdx])
                        orderedCornerIndices.Add(k);
                }
                orderedPts.Add(worldPts[startIdx]); // Kapanış noktası
                orderedCornerIndices.Add(n);

                // Eğer hiç keskin köşe yoksa (yumuşak elips/oval/organik şekil), karşı uçtan 2 parçaya bölerek yay uydur
                if (orderedCornerIndices.Count == 2 && n >= 6)
                {
                    orderedCornerIndices.Insert(1, n / 2);
                }

                outVertices.Add(new PolylineVertex(orderedPts[0], 0.0));
                for (int s = 0; s < orderedCornerIndices.Count - 1; s++)
                {
                    int i0 = orderedCornerIndices[s];
                    int i1 = orderedCornerIndices[s + 1];
                    FitChainRecursive(orderedPts, i0, i1, maxErrMm, outVertices, depth: 0);
                }

                // Son kapanış noktasını kaldır (isClosed=true ilk noktaya bağlar; son segmentin bulge değeri sondan bir önceki köşededir)
                if (outVertices.Count >= 2 && outVertices[0].Position.DistanceTo(outVertices[outVertices.Count - 1].Position) <= 1e-5)
                {
                    outVertices.RemoveAt(outVertices.Count - 1);
                }

                SimplifyCollinearStraightRuns(outVertices, isClosed: true, maxErrMm);

                if (outVertices.Count < 2)
                    return null;

                return new CadPolyline(outVertices, isClosed: true);
            }
            else
            {
                if (cornerIndices.Count == 0 || cornerIndices[0] != 0)
                    cornerIndices.Insert(0, 0);
                if (cornerIndices[cornerIndices.Count - 1] != n - 1)
                    cornerIndices.Add(n - 1);

                outVertices.Add(new PolylineVertex(worldPts[0], 0.0));
                for (int s = 0; s < cornerIndices.Count - 1; s++)
                {
                    FitChainRecursive(worldPts, cornerIndices[s], cornerIndices[s + 1], maxErrMm, outVertices, depth: 0);
                }

                SimplifyCollinearStraightRuns(outVertices, isClosed: false, maxErrMm);

                if (outVertices.Count == 2)
                {
                    if (Math.Abs(outVertices[0].Bulge) <= 1e-6)
                        return new CadLine(outVertices[0].Position, outVertices[1].Position);
                }

                return outVertices.Count >= 2 ? new CadPolyline(outVertices, isClosed: false) : null;
            }
        }

        private static void FitChainRecursive(
            List<Point2D> pts,
            int iStart,
            int iEnd,
            double maxErrMm,
            List<PolylineVertex> outVertices,
            int depth)
        {
            Point2D pA = pts[iStart];
            Point2D pB = pts[iEnd];

            if (iEnd - iStart <= 1 || depth >= 14)
            {
                AppendSegmentToVertices(outVertices, pB, 0.0);
                return;
            }

            // 1. ÖNCE TEK DÜZ ÇİZGİ DENE (Minimum çizgi sayısı!)
            double maxLineErr = 0.0;
            int worstLineIdx = (iStart + iEnd) / 2;
            for (int i = iStart + 1; i < iEnd; i++)
            {
                double d = GeometryMath.DistancePointToSegment(pts[i], pA, pB, out _);
                if (d > maxLineErr)
                {
                    maxLineErr = d;
                    worstLineIdx = i;
                }
            }

            if (maxLineErr <= maxErrMm)
            {
                AppendSegmentToVertices(outVertices, pB, 0.0);
                return;
            }

            // 2. TEK DAİRESEL YAY (BULGE) DENE (Eğrileri minimum yay ile pürüzsüz yakala!)
            if (iEnd - iStart >= 3)
            {
                int midIdx = FindMidArcLengthIndex(pts, iStart, iEnd);
                Point2D pMid = pts[midIdx];

                if (GeometryMath.TryArcFrom3Points(pA, pMid, pB, out Point2D arcC, out double arcR, out double sDeg, out double eDeg))
                {
                    double sweep = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                    if (sweep > 1.5 && sweep < 215.0 && arcR < pA.DistanceTo(pB) * 200.0)
                    {
                        double maxArcErr = 0.0;
                        int worstArcIdx = midIdx;
                        for (int i = iStart + 1; i < iEnd; i++)
                        {
                            double d = GeometryMath.DistancePointToArc(pts[i], arcC, arcR, sDeg, eDeg, out _);
                            if (d > maxArcErr)
                            {
                                maxArcErr = d;
                                worstArcIdx = i;
                            }
                        }

                        if (maxArcErr <= maxErrMm)
                        {
                            double bulge = GripManager.ComputeBulgeThroughPoint(pA, pB, pMid);
                            AppendSegmentToVertices(outVertices, pB, bulge);
                            return;
                        }
                    }
                }
            }

            // 3. ŞEKİLDEN ŞAŞMAMAK İÇİN EN FAZLA SAPMA NOKTASINDAN İKİYE BÖL VE DEVAM ET!
            int splitIdx = worstLineIdx;
            if (splitIdx <= iStart) splitIdx = iStart + 1;
            if (splitIdx >= iEnd) splitIdx = iEnd - 1;

            FitChainRecursive(pts, iStart, splitIdx, maxErrMm, outVertices, depth + 1);
            FitChainRecursive(pts, splitIdx, iEnd, maxErrMm, outVertices, depth + 1);
        }

        private static void AppendSegmentToVertices(List<PolylineVertex> outVertices, Point2D endPoint, double bulgeFromPrev)
        {
            if (outVertices.Count == 0)
            {
                outVertices.Add(new PolylineVertex(endPoint, 0.0));
                return;
            }

            int last = outVertices.Count - 1;
            if (outVertices[last].Position.DistanceTo(endPoint) <= 1e-6)
                return;

            outVertices[last] = new PolylineVertex(outVertices[last].Position, bulgeFromPrev);
            outVertices.Add(new PolylineVertex(endPoint, 0.0));
        }

        private static void SimplifyCollinearStraightRuns(List<PolylineVertex> verts, bool isClosed, double maxErrMm)
        {
            if (verts.Count < 3) return;

            bool changed = true;
            while (changed && verts.Count >= (isClosed ? 3 : 3))
            {
                changed = false;
                int limit = isClosed ? verts.Count : (verts.Count - 1);
                for (int i = isClosed ? 0 : 1; i < limit; i++)
                {
                    int prev = (i - 1 + verts.Count) % verts.Count;
                    int next = (i + 1) % verts.Count;
                    if (prev == next) break;

                    // Yalnızca art arda iki düz kenar kolineerse ara noktayı birleştir
                    if (Math.Abs(verts[prev].Bulge) > 1e-6 || Math.Abs(verts[i].Bulge) > 1e-6)
                        continue;

                    double dev = GeometryMath.DistancePointToSegment(verts[i].Position, verts[prev].Position, verts[next].Position, out _);
                    if (dev <= maxErrMm * 0.45)
                    {
                        verts.RemoveAt(i);
                        changed = true;
                        break;
                    }
                }
            }
        }

        private static int FindMidArcLengthIndex(List<Point2D> pts, int iStart, int iEnd)
        {
            double total = 0.0;
            for (int i = iStart; i < iEnd; i++)
                total += pts[i].DistanceTo(pts[i + 1]);

            double half = total * 0.5;
            double acc = 0.0;
            for (int i = iStart; i < iEnd; i++)
            {
                acc += pts[i].DistanceTo(pts[i + 1]);
                if (acc >= half)
                    return Math.Max(iStart + 1, Math.Min(iEnd - 1, i));
            }
            return (iStart + iEnd) / 2;
        }

        private static int FindBottomLeftIndex(List<Point2D> pts)
        {
            int best = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                if (pts[i].Y < pts[best].Y - 1e-6 ||
                    (Math.Abs(pts[i].Y - pts[best].Y) <= 1e-6 && pts[i].X < pts[best].X))
                {
                    best = i;
                }
            }
            return best;
        }

        private static double ComputeLoopPerimeter(List<Point2D> pts, bool closed)
        {
            double p = 0.0;
            for (int i = 0; i < pts.Count - 1; i++)
                p += pts[i].DistanceTo(pts[i + 1]);
            if (closed && pts.Count >= 3)
                p += pts[pts.Count - 1].DistanceTo(pts[0]);
            return p;
        }

        private static double ComputeSignedArea(List<Point2D> pts)
        {
            double area2 = 0.0;
            int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                Point2D p0 = pts[i];
                Point2D p1 = pts[(i + 1) % n];
                area2 += p0.X * p1.Y - p1.X * p0.Y;
            }
            return area2 * 0.5;
        }

        #endregion
    }
}
