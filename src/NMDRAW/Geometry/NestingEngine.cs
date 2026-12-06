using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Clipper2Lib;
using NMDRAW.Core;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public enum NestRotationMode
    {
        /// <summary>0°, 90°, 180°, 270° (ve çok açılı modda ara açılar) ile maksimum verim.</summary>
        AllAnglesInterlock,
        /// <summary>Yalnızca 0° ve 180° (Karşılıklı iç içe kenetleme).</summary>
        ZeroAnd180Only,
        /// <summary>Döndürme kapalı (Yalnızca 0°).</summary>
        FixedZeroOnly
    }

    public enum NestLayoutMethod
    {
        /// <summary>Tüm dizilim yöntemlerini yarıştırıp en yüksek adet ve en sıkı yerleşimi seçer.</summary>
        AutoMax = 0,
        /// <summary>Satır ve sütunları tam hizalı düz ızgara dizilimi (örn. 54 boyda 6×9 tam satır).</summary>
        GridStraight = 1,
        /// <summary>Tek satırları yatay kaydıran tuğla / bal peteği dizilimi (daire, altıgen, oval için ideal).</summary>
        StaggeredHorizontal = 2,
        /// <summary>Tek sütunları dikey kaydıran sütun peteği dizilimi.</summary>
        StaggeredVertical = 3,
        /// <summary>0° ve 180° parçaları baş-aşağı iç içe kenetleyen çiftli dizilim.</summary>
        InterlockPair0_180 = 4,
        /// <summary>90° ve 270° parçaları dikey/yatay iç içe kenetleyen çiftli dizilim.</summary>
        InterlockPair90_270 = 5,
        /// <summary>Ardışık satır veya sütunları ters-düz (0° / 180°) döndüren tam satır dizilimi.</summary>
        AlternatingRowMirror = 6,
        /// <summary>Ana bloğu 0°, kalan yan/üst alanı 90° blokla tamamlayan karma tam alan dizilimi.</summary>
        MixedBlock0_90 = 7,
        /// <summary>15° adımlarla tüm açıları ve kenetlemeleri tarayan hassas serbest açı dizilimi.</summary>
        MultiAngleOptimal = 8
    }

    public enum NestAlignmentMode
    {
        /// <summary>Net kullanım alanının sol-alt başlangıç köşesine yaslar.</summary>
        BottomLeft = 0,
        /// <summary>Yerleşen parça grubunu net kullanım alanının tam ortasına merkezler.</summary>
        Center = 1,
        /// <summary>Kalan boşluğu satır ve sütunlar arasına eşit dağıtarak tam alana yayar.</summary>
        DistributeEvenly = 2
    }

    public struct NestPlacement
    {
        public double AngleDegrees;
        public double NormDx;
        public double NormDy;
        public double LocalX;
        public double LocalY;
    }

    public class NestingParameters
    {
        private double _marginLeft = 5.0;
        private double _marginRight = 5.0;
        private double _marginBottom = 5.0;
        private double _marginTop = 5.0;

        public Point2D SheetOrigin { get; set; } = Point2D.Zero;
        public double SheetWidth { get; set; } = 1000.0;
        public double SheetHeight { get; set; } = 500.0;
        public double PartSpacing { get; set; } = 2.0;

        /// <summary>
        /// Dört kenar payını tek seferde okumak veya eşitlemek için kısayol özellik.
        /// Bağımsız yan/üst-alt boşlukları için MarginLeft, MarginRight, MarginBottom, MarginTop kullanılır.
        /// </summary>
        public double EdgeMargin
        {
            get => _marginLeft;
            set
            {
                double v = Math.Max(0.0, value);
                _marginLeft = v;
                _marginRight = v;
                _marginBottom = v;
                _marginTop = v;
            }
        }

        public double MarginLeft
        {
            get => _marginLeft;
            set => _marginLeft = Math.Max(0.0, value);
        }

        public double MarginRight
        {
            get => _marginRight;
            set => _marginRight = Math.Max(0.0, value);
        }

        public double MarginBottom
        {
            get => _marginBottom;
            set => _marginBottom = Math.Max(0.0, value);
        }

        public double MarginTop
        {
            get => _marginTop;
            set => _marginTop = Math.Max(0.0, value);
        }

        public NestRotationMode RotationMode { get; set; } = NestRotationMode.AllAnglesInterlock;
        public NestLayoutMethod LayoutMethod { get; set; } = NestLayoutMethod.AutoMax;
        public NestAlignmentMode Alignment { get; set; } = NestAlignmentMode.BottomLeft;
        public bool FillResidualGaps { get; set; } = true;
        public bool CreateSheetBorder { get; set; } = true;
    }

    public class NestingResult
    {
        public List<NestPlacement> Placements { get; } = new List<NestPlacement>();
        public List<CadEntity> GeneratedEntities { get; } = new List<CadEntity>();
        public CadPolyline SheetBorderEntity { get; set; }
        public int TotalCount => Placements.Count;
        public double SinglePartAreaMm2 { get; set; }
        public double PartBoundsWidthMm { get; set; }
        public double PartBoundsHeightMm { get; set; }
        public double SheetAreaMm2 { get; set; }
        public double UsableOriginX { get; set; }
        public double UsableOriginY { get; set; }
        public double UsableWidthMm { get; set; }
        public double UsableHeightMm { get; set; }
        public double UsedBoundsWidthMm { get; set; }
        public double UsedBoundsHeightMm { get; set; }
        public double RemainingSlackXMm => Math.Max(0.0, UsableWidthMm - UsedBoundsWidthMm);
        public double RemainingSlackYMm => Math.Max(0.0, UsableHeightMm - UsedBoundsHeightMm);

        public double UtilizationPercent => SheetAreaMm2 > 1e-6
            ? Math.Min(100.0, (TotalCount * SinglePartAreaMm2 / SheetAreaMm2) * 100.0)
            : 0.0;

        public double NetUsableUtilizationPercent
        {
            get
            {
                double usableArea = UsableWidthMm * UsableHeightMm;
                return usableArea > 1e-6
                    ? Math.Min(100.0, (TotalCount * SinglePartAreaMm2 / usableArea) * 100.0)
                    : 0.0;
            }
        }

        public string StrategyName { get; set; } = string.Empty;
    }

    /// <summary>
    /// 0.0001 mm hassasiyetli Gerçek-Şekil (True-Shape), Tam Sınır Sığdırmalı (örn. 54 boyda 6×9 = 54 tam satır)
    /// ve Çoklu Stratejili (Düz Izgara, Yatay/Dikey Petek, 0°+180° Çift, Ters-Düz Satır, Karma 0°+90° Blok, 15° Çok Açılı)
    /// Gelişmiş 2D Dizilim (Nesting) Motoru.
    /// </summary>
    public class NestingEngine
    {
        // AGENTS.md standardı: 64-bit Clipper2 ölçeği 10000.0 = 0.0001 mm hassasiyet
        private const double Scale = 10000.0;

        // Tam kat sığdırmada (örn. 6 * 9.0 == 54.0) kayan nokta yuvarlama kaybını önleyen 1 mikronluk sınır toleransı
        private const double BoundaryFitEpsMm = 1e-3;

        private sealed class OrientedVariant
        {
            public int AngleKey;
            public double AngleDegrees;
            public double NormDx;
            public double NormDy;
            public double TrueWidth;
            public double TrueHeight;
            public Paths64 RawSolidPaths;      // (0,0) tabanlı tam siluet
            public Paths64 CollisionPaths;     // Spacing == 0 ise tam siluet; Spacing > 0 ise Spacing/2 dışa yuvarlatılmış Minkowski poligonu
            public double Spacing;
            public double HalfGap;
        }

        private sealed class CandidateLayout
        {
            public List<NestPlacement> Placements = new List<NestPlacement>();
            public double CompactnessScore;
            public int PrimaryAnglePriority;
            public string Name;
        }

        public NestingResult ComputeBestNesting(IReadOnlyList<CadEntity> sourceEntities, NestingParameters parameters)
        {
            var result = new NestingResult();
            if (sourceEntities == null || sourceEntities.Count == 0 || parameters == null)
                return result;

            double sheetW = Math.Max(0.5, parameters.SheetWidth);
            double sheetH = Math.Max(0.5, parameters.SheetHeight);
            double mLeft = Math.Max(0.0, parameters.MarginLeft);
            double mRight = Math.Max(0.0, parameters.MarginRight);
            double mBottom = Math.Max(0.0, parameters.MarginBottom);
            double mTop = Math.Max(0.0, parameters.MarginTop);
            double spacing = Math.Max(0.0, parameters.PartSpacing);

            Point2D usableOrigin = new Point2D(parameters.SheetOrigin.X + mLeft, parameters.SheetOrigin.Y + mBottom);
            double usableW = sheetW - mLeft - mRight;
            double usableH = sheetH - mBottom - mTop;

            result.SheetAreaMm2 = sheetW * sheetH;
            result.UsableOriginX = usableOrigin.X;
            result.UsableOriginY = usableOrigin.Y;
            result.UsableWidthMm = Math.Max(0.0, usableW);
            result.UsableHeightMm = Math.Max(0.0, usableH);

            if (parameters.CreateSheetBorder)
            {
                double x0 = parameters.SheetOrigin.X;
                double y0 = parameters.SheetOrigin.Y;
                result.SheetBorderEntity = new CadPolyline(new[]
                {
                    new PolylineVertex(new Point2D(x0, y0), 0.0),
                    new PolylineVertex(new Point2D(x0 + sheetW, y0), 0.0),
                    new PolylineVertex(new Point2D(x0 + sheetW, y0 + sheetH), 0.0),
                    new PolylineVertex(new Point2D(x0, y0 + sheetH), 0.0)
                }, isClosed: true)
                {
                    Layer = "REFERANS",
                    Color = CadColor.White
                };
            }

            if (usableW <= 0.05 || usableH <= 0.05)
                return result;

            BoundingBox2D srcBounds = BoundingBox2D.Empty;
            foreach (var e in sourceEntities)
            {
                if (e != null)
                    srcBounds.Include(e.GetBounds());
            }
            if (srcBounds.IsEmpty || srcBounds.Width <= 1e-6 || srcBounds.Height <= 1e-6)
                return result;

            result.PartBoundsWidthMm = srcBounds.Width;
            result.PartBoundsHeightMm = srcBounds.Height;

            Point2D pivot = srcBounds.Center;

            // 1. Seçili nesnelerden gerçek katı siluet poligonunu çıkar (açık çizgilerde dış taşma yapmadan)
            Paths64 baseSolid = ExtractSolidSilhouette(sourceEntities, srcBounds, out double partAreaMm2);
            if (baseSolid.Count == 0)
                return result;

            result.SinglePartAreaMm2 = partAreaMm2;

            // 2. Seçilen dizilim yöntemi ve açı iznine göre gerekli açıları belirle
            HashSet<int> neededAngleKeys = DetermineNeededAngles(parameters.LayoutMethod, parameters.RotationMode);
            var variantMap = new Dictionary<int, OrientedVariant>();
            foreach (int angKey in neededAngleKeys.OrderBy(a => a))
            {
                var v = BuildOrientedVariant(sourceEntities, baseSolid, pivot, angKey, spacing);
                if (v != null)
                    variantMap[angKey] = v;
            }

            if (variantMap.Count == 0)
                return result;

            // Artık boşluk doldurma (FillResidualStrips) için izinli temel açılar
            List<OrientedVariant> fillVariants = parameters.FillResidualGaps
                ? GetAllowedFillerVariants(variantMap, parameters.RotationMode, parameters.LayoutMethod)
                : new List<OrientedVariant>();

            var candidates = new List<CandidateLayout>();
            NestLayoutMethod method = parameters.LayoutMethod;

            // === STRATEJİ DEĞERLENDİRME ===
            if (method == NestLayoutMethod.GridStraight || method == NestLayoutMethod.AutoMax)
            {
                foreach (int ang in GetOrthogonalAnglesForRotation(parameters.RotationMode))
                {
                    if (variantMap.TryGetValue(ang, out OrientedVariant v))
                        candidates.Add(EvaluateStraightGrid(v, fillVariants, usableW, usableH));
                }
            }

            if (method == NestLayoutMethod.StaggeredHorizontal || method == NestLayoutMethod.AutoMax)
            {
                foreach (int ang in GetOrthogonalAnglesForRotation(parameters.RotationMode))
                {
                    if (variantMap.TryGetValue(ang, out OrientedVariant v))
                        candidates.Add(EvaluateStaggeredHorizontal(v, fillVariants, usableW, usableH));
                }
            }

            if (method == NestLayoutMethod.StaggeredVertical || method == NestLayoutMethod.AutoMax)
            {
                foreach (int ang in GetOrthogonalAnglesForRotation(parameters.RotationMode))
                {
                    if (variantMap.TryGetValue(ang, out OrientedVariant v))
                        candidates.Add(EvaluateStaggeredVertical(v, fillVariants, usableW, usableH));
                }
            }

            if (method == NestLayoutMethod.InterlockPair0_180 ||
                (method == NestLayoutMethod.AutoMax && parameters.RotationMode != NestRotationMode.FixedZeroOnly))
            {
                if (variantMap.TryGetValue(0, out OrientedVariant v0) && variantMap.TryGetValue(180, out OrientedVariant v180))
                {
                    candidates.Add(EvaluateInterlockedPairStrategy(v0, v180, fillVariants, usableW, usableH, verticalPairing: true));
                    candidates.Add(EvaluateInterlockedPairStrategy(v0, v180, fillVariants, usableW, usableH, verticalPairing: false));
                }
            }

            if (method == NestLayoutMethod.InterlockPair90_270 ||
                (method == NestLayoutMethod.AutoMax && parameters.RotationMode == NestRotationMode.AllAnglesInterlock))
            {
                if (variantMap.TryGetValue(90, out OrientedVariant v90) && variantMap.TryGetValue(270, out OrientedVariant v270))
                {
                    candidates.Add(EvaluateInterlockedPairStrategy(v90, v270, fillVariants, usableW, usableH, verticalPairing: true));
                    candidates.Add(EvaluateInterlockedPairStrategy(v90, v270, fillVariants, usableW, usableH, verticalPairing: false));
                }
            }

            if (method == NestLayoutMethod.AlternatingRowMirror ||
                (method == NestLayoutMethod.AutoMax && parameters.RotationMode != NestRotationMode.FixedZeroOnly))
            {
                if (variantMap.TryGetValue(0, out OrientedVariant v0) && variantMap.TryGetValue(180, out OrientedVariant v180))
                {
                    candidates.Add(EvaluateAlternatingRowsOrCols(v0, v180, fillVariants, usableW, usableH, alternateRows: true));
                    candidates.Add(EvaluateAlternatingRowsOrCols(v0, v180, fillVariants, usableW, usableH, alternateRows: false));
                }
                if ((method == NestLayoutMethod.AlternatingRowMirror || method == NestLayoutMethod.AutoMax) &&
                    parameters.RotationMode == NestRotationMode.AllAnglesInterlock &&
                    variantMap.TryGetValue(90, out OrientedVariant v90) &&
                    variantMap.TryGetValue(270, out OrientedVariant v270))
                {
                    candidates.Add(EvaluateAlternatingRowsOrCols(v90, v270, fillVariants, usableW, usableH, alternateRows: true));
                    candidates.Add(EvaluateAlternatingRowsOrCols(v90, v270, fillVariants, usableW, usableH, alternateRows: false));
                }
            }

            if (method == NestLayoutMethod.MixedBlock0_90 ||
                (method == NestLayoutMethod.AutoMax && parameters.RotationMode == NestRotationMode.AllAnglesInterlock))
            {
                if (variantMap.TryGetValue(0, out OrientedVariant v0) && variantMap.TryGetValue(90, out OrientedVariant v90))
                {
                    candidates.Add(EvaluateMixedZeroNinetyBlocks(v0, v90, fillVariants, usableW, usableH));
                }
            }

            if (method == NestLayoutMethod.MultiAngleOptimal ||
                (method == NestLayoutMethod.AutoMax && parameters.RotationMode == NestRotationMode.AllAnglesInterlock))
            {
                int[] fineAngles = method == NestLayoutMethod.MultiAngleOptimal
                    ? new[] { 0, 15, 30, 45, 60, 75, 90, 105, 120, 135, 150, 165 }
                    : new[] { 30, 45, 60, 120, 135, 150 };

                var scoredAngles = new List<(int Ang, double PitchArea)>();
                foreach (int ang in fineAngles)
                {
                    if (!variantMap.TryGetValue(ang, out OrientedVariant va))
                        continue;

                    candidates.Add(EvaluateStraightGrid(va, fillVariants, usableW, usableH));
                    candidates.Add(EvaluateStaggeredHorizontal(va, fillVariants, usableW, usableH));
                    scoredAngles.Add((ang, va.TrueWidth * va.TrueHeight));
                }

                if (method == NestLayoutMethod.MultiAngleOptimal)
                {
                    foreach (var topAng in scoredAngles.OrderBy(s => s.PitchArea).Take(3))
                    {
                        int mateAng = (topAng.Ang + 180) % 360;
                        if (!variantMap.TryGetValue(mateAng, out OrientedVariant vMate))
                        {
                            vMate = BuildOrientedVariant(sourceEntities, baseSolid, pivot, mateAng, spacing);
                            if (vMate != null) variantMap[mateAng] = vMate;
                        }
                        if (vMate != null && variantMap.TryGetValue(topAng.Ang, out OrientedVariant vMain))
                        {
                            candidates.Add(EvaluateInterlockedPairStrategy(vMain, vMate, fillVariants, usableW, usableH, verticalPairing: true));
                            candidates.Add(EvaluateInterlockedPairStrategy(vMain, vMate, fillVariants, usableW, usableH, verticalPairing: false));
                        }
                    }
                }
            }

            // En yüksek parça adedini veren, eşitlikte 0° düz hizalamayı ve en kompakt kaplama alanını seçen kazananı bul!
            CandidateLayout winner = candidates
                .Where(c => c != null && c.Placements.Count > 0)
                .OrderByDescending(c => c.Placements.Count)
                .ThenBy(c => Math.Round(c.CompactnessScore, 1))
                .ThenBy(c => c.PrimaryAnglePriority)
                .FirstOrDefault();

            if (winner == null)
                return result;

            // Sınır taşma mikro-düzeltmesi ve Hizalama (Sol-Alt / Ortala / Eşit Dağıt)
            ClampAndAlignPlacements(winner.Placements, variantMap, usableW, usableH, parameters.Alignment, out double usedW, out double usedH);

            result.StrategyName = winner.Name;
            result.UsedBoundsWidthMm = usedW;
            result.UsedBoundsHeightMm = usedH;
            result.Placements.AddRange(winner.Placements);

            // Seçilen yerleşimleri gerçek CAD nesnelerine dönüştür (tüm Yay/Bulge/Katman/Renk özellikleri korunur)
            foreach (var pl in winner.Placements)
            {
                double worldShiftX = pl.NormDx + usableOrigin.X + pl.LocalX;
                double worldShiftY = pl.NormDy + usableOrigin.Y + pl.LocalY;

                foreach (var src in sourceEntities)
                {
                    if (src == null) continue;
                    var clone = src.Clone();
                    if (Math.Abs(pl.AngleDegrees) > 1e-6)
                        EntityTransformService.RotateInPlace(clone, pivot, pl.AngleDegrees);
                    EntityTransformService.TranslateInPlace(clone, worldShiftX, worldShiftY);
                    result.GeneratedEntities.Add(clone);
                }
            }

            return result;
        }

        private static HashSet<int> DetermineNeededAngles(NestLayoutMethod method, NestRotationMode rotMode)
        {
            var set = new HashSet<int> { 0 };
            if (rotMode == NestRotationMode.ZeroAnd180Only)
            {
                set.Add(180);
            }
            else if (rotMode == NestRotationMode.AllAnglesInterlock)
            {
                set.Add(90);
                set.Add(180);
                set.Add(270);
            }

            switch (method)
            {
                case NestLayoutMethod.InterlockPair0_180:
                case NestLayoutMethod.AlternatingRowMirror:
                    set.Add(0);
                    set.Add(180);
                    if (rotMode == NestRotationMode.AllAnglesInterlock)
                    {
                        set.Add(90);
                        set.Add(270);
                    }
                    break;

                case NestLayoutMethod.InterlockPair90_270:
                    set.Add(90);
                    set.Add(270);
                    break;

                case NestLayoutMethod.MixedBlock0_90:
                    set.Add(0);
                    set.Add(90);
                    break;

                case NestLayoutMethod.MultiAngleOptimal:
                    for (int a = 0; a < 180; a += 15)
                        set.Add(a);
                    set.Add(180);
                    set.Add(270);
                    break;

                case NestLayoutMethod.AutoMax:
                    if (rotMode == NestRotationMode.AllAnglesInterlock)
                    {
                        set.Add(30);
                        set.Add(45);
                        set.Add(60);
                        set.Add(120);
                        set.Add(135);
                        set.Add(150);
                    }
                    break;
            }

            return set;
        }

        private static int[] GetOrthogonalAnglesForRotation(NestRotationMode rotMode)
        {
            if (rotMode == NestRotationMode.FixedZeroOnly)
                return new[] { 0 };
            if (rotMode == NestRotationMode.ZeroAnd180Only)
                return new[] { 0, 180 };
            return new[] { 0, 90, 180, 270 };
        }

        private static List<OrientedVariant> GetAllowedFillerVariants(
            Dictionary<int, OrientedVariant> variantMap,
            NestRotationMode rotMode,
            NestLayoutMethod method)
        {
            var list = new List<OrientedVariant>();
            int[] allowed;
            if (method == NestLayoutMethod.MultiAngleOptimal)
                allowed = new[] { 0, 30, 45, 60, 90, 120, 135, 150, 180, 270 };
            else if (method == NestLayoutMethod.MixedBlock0_90)
                allowed = new[] { 0, 90 };
            else if (method == NestLayoutMethod.InterlockPair90_270)
                allowed = new[] { 90, 270, 0, 180 };
            else if (method == NestLayoutMethod.InterlockPair0_180)
                allowed = rotMode == NestRotationMode.AllAnglesInterlock ? new[] { 0, 180, 90, 270 } : new[] { 0, 180 };
            else
                allowed = GetOrthogonalAnglesForRotation(rotMode);

            foreach (int a in allowed)
            {
                if (variantMap.TryGetValue(a, out OrientedVariant v))
                    list.Add(v);
            }
            return list;
        }

        #region 1. Hassas Gerçek Şekil Siluet Çıkarımı & Tam Sınır Varyant Oluşturma

        private static Paths64 ExtractSolidSilhouette(IReadOnlyList<CadEntity> entities, BoundingBox2D exactSrcBounds, out double areaMm2)
        {
            areaMm2 = 0.0;
            var clones = entities.Where(e => e != null).Select(e => e.Clone()).ToList();

            // Açık çizgi ve yaylardan oluşan kapalı konturları otomatik birleştir
            var joinSvc = new PeditJoinService();
            var joinRes = joinSvc.JoinEntities(clones, 0.05);

            var workingSet = new List<CadEntity>();
            var joinedSet = new HashSet<CadEntity>(joinRes.RemovedEntities);
            foreach (var c in clones)
            {
                if (!joinedSet.Contains(c))
                    workingSet.Add(c);
            }
            workingSet.AddRange(joinRes.CreatedPolylines);

            var closedSolids = new Paths64();
            var openStrokes = new Paths64();

            foreach (var ent in workingSet)
            {
                switch (ent)
                {
                    case CadCircle cir:
                    {
                        var path = SampleArcOrCircle(cir.Center, cir.Radius, 0.0, 360.0, fullCircle: true);
                        EnsurePositiveOrientation(path);
                        closedSolids.Add(path);
                        break;
                    }

                    case CadPolyline poly:
                    {
                        var pts = SamplePolyline(poly, chordTolMm: 0.02);
                        if (pts.Count < 2) break;
                        bool isClosed = poly.IsClosed || (pts.Count >= 3 && pts[0].DistanceTo(pts[pts.Count - 1]) <= 0.05);
                        if (isClosed && pts.Count >= 3)
                        {
                            var path = ToPath64(pts);
                            EnsurePositiveOrientation(path);
                            closedSolids.Add(path);
                        }
                        else
                        {
                            openStrokes.Add(ToPath64(pts));
                        }
                        break;
                    }

                    case CadArc arc:
                    {
                        openStrokes.Add(SampleArcOrCircle(arc.Center, arc.Radius, arc.StartAngle, arc.EndAngle, fullCircle: false));
                        break;
                    }

                    case CadLine line:
                    {
                        openStrokes.Add(ToPath64(new List<Point2D> { line.Start, line.End }));
                        break;
                    }

                    case CadText txt:
                    {
                        var b = txt.GetBounds();
                        if (!b.IsEmpty)
                        {
                            var rectPts = new List<Point2D>
                            {
                                new Point2D(b.MinX, b.MinY),
                                new Point2D(b.MaxX, b.MinY),
                                new Point2D(b.MaxX, b.MaxY),
                                new Point2D(b.MinX, b.MaxY)
                            };
                            var path = ToPath64(rectPts);
                            EnsurePositiveOrientation(path);
                            closedSolids.Add(path);
                        }
                        break;
                    }

                    case CadRasterImage img:
                    {
                        var b = img.GetBounds();
                        if (!b.IsEmpty)
                        {
                            var rectPts = new List<Point2D>
                            {
                                new Point2D(b.MinX, b.MinY),
                                new Point2D(b.MaxX, b.MinY),
                                new Point2D(b.MaxX, b.MaxY),
                                new Point2D(b.MinX, b.MaxY)
                            };
                            var path = ToPath64(rectPts);
                            EnsurePositiveOrientation(path);
                            closedSolids.Add(path);
                        }
                        break;
                    }
                }
            }

            var combined = new Paths64();
            if (closedSolids.Count > 0)
            {
                // Dış konturları birleştir (iç delikler parça siluetinin içinde kaldığı için dış zarfı koru)
                combined.AddRange(Clipper.Union(closedSolids, FillRule.NonZero));
            }

            if (openStrokes.Count > 0)
            {
                // Açık çizgilere yalnızca ince temas kalınlığı (0.02 mm) ver ve parçanın gerçek dış sınırına kırp
                // Böylece 9.0 yüksekliğindeki açık çizgi grubunun boyu asla 9.0'ı aşmaz!
                var co = new ClipperOffset();
                co.AddPaths(openStrokes, JoinType.Square, EndType.Butt);
                var strokePolys = new Paths64();
                co.Execute(0.02 * Scale, strokePolys);

                var clipBox = new Path64
                {
                    new Point64((long)Math.Round(exactSrcBounds.MinX * Scale), (long)Math.Round(exactSrcBounds.MinY * Scale)),
                    new Point64((long)Math.Round(exactSrcBounds.MaxX * Scale), (long)Math.Round(exactSrcBounds.MinY * Scale)),
                    new Point64((long)Math.Round(exactSrcBounds.MaxX * Scale), (long)Math.Round(exactSrcBounds.MaxY * Scale)),
                    new Point64((long)Math.Round(exactSrcBounds.MinX * Scale), (long)Math.Round(exactSrcBounds.MaxY * Scale))
                };
                strokePolys = Clipper.Intersect(strokePolys, new Paths64 { clipBox }, FillRule.NonZero);

                combined.AddRange(strokePolys);
                combined = Clipper.Union(combined, FillRule.NonZero);
            }

            if (combined.Count == 0)
            {
                // Yedek: sınır kutusu poligonu
                var fallbackRect = new Path64
                {
                    new Point64((long)Math.Round(exactSrcBounds.MinX * Scale), (long)Math.Round(exactSrcBounds.MinY * Scale)),
                    new Point64((long)Math.Round(exactSrcBounds.MaxX * Scale), (long)Math.Round(exactSrcBounds.MinY * Scale)),
                    new Point64((long)Math.Round(exactSrcBounds.MaxX * Scale), (long)Math.Round(exactSrcBounds.MaxY * Scale)),
                    new Point64((long)Math.Round(exactSrcBounds.MinX * Scale), (long)Math.Round(exactSrcBounds.MaxY * Scale))
                };
                combined.Add(fallbackRect);
            }

            combined = Clipper.SimplifyPaths(combined, 0.002 * Scale, isClosedPaths: true);
            double rawArea = Math.Abs(Clipper.Area(combined)) / (Scale * Scale);
            areaMm2 = Math.Max(0.01, rawArea);
            return combined;
        }

        private static OrientedVariant BuildOrientedVariant(
            IReadOnlyList<CadEntity> sourceEntities,
            Paths64 baseSolid,
            Point2D pivot,
            int angleKey,
            double spacing)
        {
            double angleDeg = angleKey;

            // 1) CAD nesnelerinin analitik döndürülmüş tam sınır kutusunu hesapla (kiriş yaklaşıklama hatası = 0!)
            BoundingBox2D exactRotBounds = BoundingBox2D.Empty;
            foreach (var src in sourceEntities)
            {
                if (src == null) continue;
                var clone = src.Clone();
                if (Math.Abs(angleDeg) > 1e-9)
                    EntityTransformService.RotateInPlace(clone, pivot, angleDeg);
                exactRotBounds.Include(clone.GetBounds());
            }

            if (exactRotBounds.IsEmpty || exactRotBounds.Width <= 1e-6 || exactRotBounds.Height <= 1e-6)
                return null;

            double trueW = exactRotBounds.Width;
            double trueH = exactRotBounds.Height;
            double normDx = -exactRotBounds.MinX;
            double normDy = -exactRotBounds.MinY;

            long maxX64 = (long)Math.Round(trueW * Scale);
            long maxY64 = (long)Math.Round(trueH * Scale);
            if (maxX64 <= 0 || maxY64 <= 0)
                return null;

            double rad = angleDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            var normalizedSolid = new Paths64(baseSolid.Count);
            foreach (var path in baseSolid)
            {
                var rp = new Path64(path.Count);
                foreach (var pt in path)
                {
                    double wx = pt.X / Scale;
                    double wy = pt.Y / Scale;
                    double dx = wx - pivot.X;
                    double dy = wy - pivot.Y;
                    double rx = pivot.X + dx * cos - dy * sin + normDx;
                    double ry = pivot.Y + dx * sin + dy * cos + normDy;
                    long ix = Math.Max(0L, Math.Min(maxX64, (long)Math.Round(rx * Scale)));
                    long iy = Math.Max(0L, Math.Min(maxY64, (long)Math.Round(ry * Scale)));
                    rp.Add(new Point64(ix, iy));
                }
                normalizedSolid.Add(rp);
            }

            double halfGap = spacing > 1e-6 ? spacing * 0.5 : 0.0;
            Paths64 collisionPaths;

            if (halfGap <= 1e-6)
            {
                // Boşluk = 0 modunda yapay şişirme YAPILMAZ!
                // Böylece 54 boyundaki alana 9 boyundaki parçadan tam 6 satır (6 × 9 = 54) sıfır kayıpla sığar!
                collisionPaths = normalizedSolid;
            }
            else
            {
                // Boşluk > 0 modunda Öklid mesafesini koruyan yuvarlak köşe (Round) ofset kullan
                // (Miter köşe sivriltmesi yıldız/üçgen gibi dar açılı parçalarda gereksiz mesafe açmasını önler)
                var co = new ClipperOffset(miterLimit: 2.0, arcTolerance: Math.Max(2.0, 0.005 * Scale));
                co.AddPaths(normalizedSolid, JoinType.Round, EndType.Polygon);
                var inflated = new Paths64();
                co.Execute(halfGap * Scale, inflated);
                collisionPaths = Clipper.SimplifyPaths(inflated, 0.003 * Scale, isClosedPaths: true);
                if (collisionPaths.Count == 0)
                    collisionPaths = normalizedSolid;
            }

            return new OrientedVariant
            {
                AngleKey = angleKey,
                AngleDegrees = angleDeg,
                NormDx = normDx,
                NormDy = normDy,
                TrueWidth = trueW,
                TrueHeight = trueH,
                RawSolidPaths = normalizedSolid,
                CollisionPaths = collisionPaths,
                Spacing = spacing,
                HalfGap = halfGap
            };
        }

        private static int GetAnglePriority(double angleDeg)
        {
            int a = ((int)Math.Round(angleDeg) % 360 + 360) % 360;
            if (a == 0) return 0;
            if (a == 90 || a == 180 || a == 270) return 1;
            return 2;
        }

        #endregion

        #region 2. Düz Izgara & Yatay/Dikey Petek (Kaydırmalı) Dizilim Yöntemleri

        private static CandidateLayout EvaluateStraightGrid(
            OrientedVariant primary,
            List<OrientedVariant> fillVariants,
            double usableW,
            double usableH)
        {
            var layout = new CandidateLayout
            {
                Name = string.Format(CultureInfo.InvariantCulture, "Düz Izgara ({0:0}°)", primary.AngleDegrees),
                PrimaryAnglePriority = GetAnglePriority(primary.AngleDegrees)
            };

            if (primary.TrueWidth > usableW + BoundaryFitEpsMm || primary.TrueHeight > usableH + BoundaryFitEpsMm)
                return layout;

            double stepX = ComputeSelfPitchX(primary);
            double stepY = ComputeSelfPitchY(primary);

            var placedObstacle = new Paths64();
            double maxRight = 0.0;
            double maxTop = 0.0;

            int row = 0;
            while (true)
            {
                double y = row * stepY;
                if (y + primary.TrueHeight > usableH + BoundaryFitEpsMm)
                    break;

                int col = 0;
                while (true)
                {
                    double x = col * stepX;
                    if (x + primary.TrueWidth > usableW + BoundaryFitEpsMm)
                        break;

                    layout.Placements.Add(new NestPlacement
                    {
                        AngleDegrees = primary.AngleDegrees,
                        NormDx = primary.NormDx,
                        NormDy = primary.NormDy,
                        LocalX = x,
                        LocalY = y
                    });

                    placedObstacle.AddRange(TranslateMm(primary.CollisionPaths, x, y));
                    if (x + primary.TrueWidth > maxRight) maxRight = x + primary.TrueWidth;
                    if (y + primary.TrueHeight > maxTop) maxTop = y + primary.TrueHeight;
                    col++;
                }
                row++;
            }

            if (fillVariants != null && fillVariants.Count > 0)
                FillResidualStrips(layout, placedObstacle, fillVariants, usableW, usableH, maxRight, maxTop);

            layout.CompactnessScore = ComputeCompactness(layout.Placements, primary, fillVariants);
            return layout;
        }

        private static CandidateLayout EvaluateStaggeredHorizontal(
            OrientedVariant primary,
            List<OrientedVariant> fillVariants,
            double usableW,
            double usableH)
        {
            var best = new CandidateLayout
            {
                Name = string.Format(CultureInfo.InvariantCulture, "Yatay Petek Kaydırmalı ({0:0}°)", primary.AngleDegrees),
                PrimaryAnglePriority = GetAnglePriority(primary.AngleDegrees)
            };

            if (primary.TrueWidth > usableW + BoundaryFitEpsMm || primary.TrueHeight > usableH + BoundaryFitEpsMm)
                return best;

            double stepX = ComputeSelfPitchX(primary);

            Paths64 periodicRowBase = BuildPeriodicStripX(primary.CollisionPaths, stepX);

            // Farklı şekiller (daire = 0.5, asimetrik L/üçgen = 0.25..0.75) için en derin cep kaydırma oranlarını tara
            double[] testFractions = { 0.5, 1.0 / 3.0, 2.0 / 3.0, 0.25, 0.75 };
            foreach (double frac in testFractions)
            {
                double staggerX = stepX * frac;
                double maxPossibleStepY = primary.TrueHeight + primary.Spacing;
                double rawStepY = FindMinContactDistance(
                    periodicRowBase,
                    primary.CollisionPaths,
                    staggerX,
                    0.0,
                    0.0,
                    1.0,
                    maxPossibleStepY + primary.HalfGap * 2.0 + 1.0);

                double stepY = ClampExactPitch(rawStepY, maxPossibleStepY);
                stepY = Math.Max(0.05, stepY);

                var trial = new CandidateLayout
                {
                    Name = best.Name,
                    PrimaryAnglePriority = best.PrimaryAnglePriority
                };

                var placedObstacle = new Paths64();
                double maxRight = 0.0;
                double maxTop = 0.0;

                int row = 0;
                while (true)
                {
                    double y = row * stepY;
                    if (y + primary.TrueHeight > usableH + BoundaryFitEpsMm)
                        break;

                    double rowOffsetX = (row % 2 == 1) ? staggerX : 0.0;
                    // Eğer kaydırılmış satıra 1 parça bile sığmıyorsa kaydırmasız dene (ancak çakışma kontrolüyle)
                    int col = 0;
                    while (true)
                    {
                        double x = rowOffsetX + col * stepX;
                        if (x + primary.TrueWidth > usableW + BoundaryFitEpsMm)
                            break;

                        trial.Placements.Add(new NestPlacement
                        {
                            AngleDegrees = primary.AngleDegrees,
                            NormDx = primary.NormDx,
                            NormDy = primary.NormDy,
                            LocalX = x,
                            LocalY = y
                        });

                        placedObstacle.AddRange(TranslateMm(primary.CollisionPaths, x, y));
                        if (x + primary.TrueWidth > maxRight) maxRight = x + primary.TrueWidth;
                        if (y + primary.TrueHeight > maxTop) maxTop = y + primary.TrueHeight;
                        col++;
                    }
                    row++;
                }

                if (fillVariants != null && fillVariants.Count > 0)
                    FillResidualStrips(trial, placedObstacle, fillVariants, usableW, usableH, maxRight, maxTop);

                trial.CompactnessScore = ComputeCompactness(trial.Placements, primary, fillVariants);
                if (IsBetterCandidate(trial, best))
                    best = trial;
            }

            return best;
        }

        private static CandidateLayout EvaluateStaggeredVertical(
            OrientedVariant primary,
            List<OrientedVariant> fillVariants,
            double usableW,
            double usableH)
        {
            var best = new CandidateLayout
            {
                Name = string.Format(CultureInfo.InvariantCulture, "Dikey Petek Kaydırmalı ({0:0}°)", primary.AngleDegrees),
                PrimaryAnglePriority = GetAnglePriority(primary.AngleDegrees)
            };

            if (primary.TrueWidth > usableW + BoundaryFitEpsMm || primary.TrueHeight > usableH + BoundaryFitEpsMm)
                return best;

            double stepY = ComputeSelfPitchY(primary);

            Paths64 periodicColBase = BuildPeriodicStripY(primary.CollisionPaths, stepY);

            double[] testFractions = { 0.5, 1.0 / 3.0, 2.0 / 3.0 };
            foreach (double frac in testFractions)
            {
                double staggerY = stepY * frac;
                double maxPossibleStepX = primary.TrueWidth + primary.Spacing;
                double rawStepX = FindMinContactDistance(
                    periodicColBase,
                    primary.CollisionPaths,
                    0.0,
                    staggerY,
                    1.0,
                    0.0,
                    maxPossibleStepX + primary.HalfGap * 2.0 + 1.0);

                double stepX = ClampExactPitch(rawStepX, maxPossibleStepX);
                stepX = Math.Max(0.05, stepX);

                var trial = new CandidateLayout
                {
                    Name = best.Name,
                    PrimaryAnglePriority = best.PrimaryAnglePriority
                };

                var placedObstacle = new Paths64();
                double maxRight = 0.0;
                double maxTop = 0.0;

                int col = 0;
                while (true)
                {
                    double x = col * stepX;
                    if (x + primary.TrueWidth > usableW + BoundaryFitEpsMm)
                        break;

                    double colOffsetY = (col % 2 == 1) ? staggerY : 0.0;
                    int row = 0;
                    while (true)
                    {
                        double y = colOffsetY + row * stepY;
                        if (y + primary.TrueHeight > usableH + BoundaryFitEpsMm)
                            break;

                        trial.Placements.Add(new NestPlacement
                        {
                            AngleDegrees = primary.AngleDegrees,
                            NormDx = primary.NormDx,
                            NormDy = primary.NormDy,
                            LocalX = x,
                            LocalY = y
                        });

                        placedObstacle.AddRange(TranslateMm(primary.CollisionPaths, x, y));
                        if (x + primary.TrueWidth > maxRight) maxRight = x + primary.TrueWidth;
                        if (y + primary.TrueHeight > maxTop) maxTop = y + primary.TrueHeight;
                        row++;
                    }
                    col++;
                }

                if (fillVariants != null && fillVariants.Count > 0)
                    FillResidualStrips(trial, placedObstacle, fillVariants, usableW, usableH, maxRight, maxTop);

                trial.CompactnessScore = ComputeCompactness(trial.Placements, primary, fillVariants);
                if (IsBetterCandidate(trial, best))
                    best = trial;
            }

            return best;
        }

        #endregion

        #region 3. Karşılıklı Çift (0°+180° / 90°+270°) & Satır Dönüşümlü Ters-Düz Stratejileri

        private static CandidateLayout EvaluateInterlockedPairStrategy(
            OrientedVariant vA,
            OrientedVariant vB,
            List<OrientedVariant> fillVariants,
            double usableW,
            double usableH,
            bool verticalPairing)
        {
            string anglePairLabel = string.Format(CultureInfo.InvariantCulture, "{0:0}°+{1:0}°", vA.AngleDegrees, vB.AngleDegrees);
            var layout = new CandidateLayout
            {
                Name = verticalPairing
                    ? ("Karşılıklı Dikey Çift (" + anglePairLabel + ")")
                    : ("Karşılıklı Yatay Çift (" + anglePairLabel + ")"),
                PrimaryAnglePriority = GetAnglePriority(vA.AngleDegrees)
            };

            if (vA.TrueWidth > usableW + BoundaryFitEpsMm || vA.TrueHeight > usableH + BoundaryFitEpsMm)
                return layout;

            var rawPairs = new List<(double RelX, double RelY, double PairW, double PairH, bool IsFlush)>();
            const int transverseSamples = 37;

            if (verticalPairing)
            {
                for (int i = 0; i < transverseSamples; i++)
                {
                    double frac = (i == 0) ? 0.0 : (-0.75 + 1.50 * (i - 1) / (transverseSamples - 2));
                    double testDx = frac * vA.TrueWidth;

                    double minX = Math.Min(0.0, testDx);
                    double maxX = Math.Max(vA.TrueWidth, testDx + vB.TrueWidth);
                    if (maxX - minX > usableW + BoundaryFitEpsMm)
                        continue;

                    foreach (double dirSign in new[] { 1.0, -1.0 })
                    {
                        double maxDist = vA.TrueHeight + vB.TrueHeight + vA.Spacing + 1.0;
                        double contactDist = FindMinContactDistance(
                            vA.CollisionPaths,
                            vB.CollisionPaths,
                            testDx,
                            0.0,
                            0.0,
                            dirSign,
                            maxDist);

                        double ry = dirSign * contactDist;
                        double minY = Math.Min(0.0, ry);
                        double maxY = Math.Max(vA.TrueHeight, ry + vB.TrueHeight);
                        double pairH = maxY - minY;
                        double pairW = maxX - minX;

                        if (pairH > usableH + BoundaryFitEpsMm)
                            continue;

                        rawPairs.Add((testDx, ry, pairW, pairH, Math.Abs(testDx) < 1e-6));
                    }
                }
            }
            else
            {
                for (int i = 0; i < transverseSamples; i++)
                {
                    double frac = (i == 0) ? 0.0 : (-0.75 + 1.50 * (i - 1) / (transverseSamples - 2));
                    double testDy = frac * vA.TrueHeight;

                    double minY = Math.Min(0.0, testDy);
                    double maxY = Math.Max(vA.TrueHeight, testDy + vB.TrueHeight);
                    if (maxY - minY > usableH + BoundaryFitEpsMm)
                        continue;

                    foreach (double dirSign in new[] { 1.0, -1.0 })
                    {
                        double maxDist = vA.TrueWidth + vB.TrueWidth + vA.Spacing + 1.0;
                        double contactDist = FindMinContactDistance(
                            vA.CollisionPaths,
                            vB.CollisionPaths,
                            0.0,
                            testDy,
                            dirSign,
                            0.0,
                            maxDist);

                        double rx = dirSign * contactDist;
                        double minX = Math.Min(0.0, rx);
                        double maxX = Math.Max(vA.TrueWidth, rx + vB.TrueWidth);
                        double pairW = maxX - minX;
                        double pairH = maxY - minY;

                        if (pairW > usableW + BoundaryFitEpsMm)
                            continue;

                        rawPairs.Add((rx, testDy, pairW, pairH, Math.Abs(testDy) < 1e-6));
                    }
                }
            }

            if (rawPairs.Count == 0)
                return layout;

            var finalists = new List<(double RelX, double RelY)>();
            void AddFinalist((double RelX, double RelY, double PairW, double PairH, bool IsFlush) cand)
            {
                foreach (var f in finalists)
                {
                    if (Math.Abs(f.RelX - cand.RelX) < 0.25 && Math.Abs(f.RelY - cand.RelY) < 0.25)
                        return;
                }
                finalists.Add((cand.RelX, cand.RelY));
            }

            if (rawPairs.Any(p => p.IsFlush))
                AddFinalist(rawPairs.Where(p => p.IsFlush).OrderBy(p => p.PairW * p.PairH).First());
            AddFinalist(rawPairs.OrderBy(p => p.PairW * p.PairH).First());
            AddFinalist(rawPairs.OrderBy(p => p.PairH).ThenBy(p => p.PairW).First());
            AddFinalist(rawPairs.OrderBy(p => p.PairW).ThenBy(p => p.PairH).First());
            AddFinalist(rawPairs.OrderByDescending(p =>
                Math.Floor((usableW + BoundaryFitEpsMm) / Math.Max(0.1, p.PairW)) *
                Math.Floor((usableH + BoundaryFitEpsMm) / Math.Max(0.1, p.PairH)))
                .ThenBy(p => p.PairW * p.PairH).First());

            CandidateLayout bestFinalLayout = layout;
            foreach (var fin in finalists)
            {
                var trial = BuildPairGridLayout(layout.Name, vA, vB, fillVariants, usableW, usableH, fin.RelX, fin.RelY);
                if (IsBetterCandidate(trial, bestFinalLayout))
                    bestFinalLayout = trial;
            }

            return bestFinalLayout;
        }

        private static CandidateLayout BuildPairGridLayout(
            string strategyName,
            OrientedVariant vA,
            OrientedVariant vB,
            List<OrientedVariant> fillVariants,
            double usableW,
            double usableH,
            double bestRelX,
            double bestRelY)
        {
            var layout = new CandidateLayout
            {
                Name = strategyName,
                PrimaryAnglePriority = GetAnglePriority(vA.AngleDegrees)
            };

            double pairShiftX = -Math.Min(0.0, bestRelX);
            double pairShiftY = -Math.Min(0.0, bestRelY);
            double aOffX = pairShiftX;
            double aOffY = pairShiftY;
            double bOffX = pairShiftX + bestRelX;
            double bOffY = pairShiftY + bestRelY;

            double pairWidth = Math.Max(aOffX + vA.TrueWidth, bOffX + vB.TrueWidth);
            double pairHeight = Math.Max(aOffY + vA.TrueHeight, bOffY + vB.TrueHeight);

            Paths64 pairCollision = new Paths64();
            pairCollision.AddRange(TranslateMm(vA.CollisionPaths, aOffX, aOffY));
            pairCollision.AddRange(TranslateMm(vB.CollisionPaths, bOffX, bOffY));
            pairCollision = Clipper.Union(pairCollision, FillRule.NonZero);

            double maxStepX = pairWidth + vA.Spacing;
            double maxStepY = pairHeight + vA.Spacing;
            double stepX = ClampExactPitch(
                FindMinContactDistance(pairCollision, pairCollision, 0.0, 0.0, 1.0, 0.0, maxStepX + vA.HalfGap * 2.0 + 1.0),
                maxStepX);
            double stepY = ClampExactPitch(
                FindMinContactDistance(pairCollision, pairCollision, 0.0, 0.0, 0.0, 1.0, maxStepY + vA.HalfGap * 2.0 + 1.0),
                maxStepY);
            stepX = Math.Max(0.05, stepX);
            stepY = Math.Max(0.05, stepY);

            if (pairWidth > usableW + BoundaryFitEpsMm || pairHeight > usableH + BoundaryFitEpsMm)
                return layout;

            int cols = (int)Math.Floor((usableW - pairWidth + BoundaryFitEpsMm) / stepX) + 1;
            int rows = (int)Math.Floor((usableH - pairHeight + BoundaryFitEpsMm) / stepY) + 1;
            if (cols <= 0 || rows <= 0)
                return layout;

            var placedObstacle = new Paths64();
            double usedRightX = 0.0;
            double usedTopY = 0.0;

            for (int c = 0; c < cols; c++)
            {
                double baseX = c * stepX;
                if (baseX + pairWidth > usableW + BoundaryFitEpsMm) break;

                for (int r = 0; r < rows; r++)
                {
                    double baseY = r * stepY;
                    if (baseY + pairHeight > usableH + BoundaryFitEpsMm) break;

                    layout.Placements.Add(new NestPlacement
                    {
                        AngleDegrees = vA.AngleDegrees,
                        NormDx = vA.NormDx,
                        NormDy = vA.NormDy,
                        LocalX = baseX + aOffX,
                        LocalY = baseY + aOffY
                    });

                    layout.Placements.Add(new NestPlacement
                    {
                        AngleDegrees = vB.AngleDegrees,
                        NormDx = vB.NormDx,
                        NormDy = vB.NormDy,
                        LocalX = baseX + bOffX,
                        LocalY = baseY + bOffY
                    });

                    placedObstacle.AddRange(TranslateMm(pairCollision, baseX, baseY));
                    if (baseX + pairWidth > usedRightX) usedRightX = baseX + pairWidth;
                    if (baseY + pairHeight > usedTopY) usedTopY = baseY + pairHeight;
                }
            }

            // Kalan alana tekil 0°/180°/90° parçalar da (tek sayıda satır/sütun sığıyorsa!) otomatik yerleşsin
            var enrichFill = new List<OrientedVariant> { vA, vB };
            if (fillVariants != null)
            {
                foreach (var fv in fillVariants)
                {
                    if (!enrichFill.Contains(fv))
                        enrichFill.Add(fv);
                }
            }
            if (fillVariants != null && fillVariants.Count > 0)
                FillResidualStrips(layout, placedObstacle, enrichFill, usableW, usableH, usedRightX, usedTopY);

            layout.CompactnessScore = ComputeCompactness(layout.Placements, vA, enrichFill);
            return layout;
        }

        /// <summary>
        /// Satır veya sütun bazında tam dönüşümlü (1. satır 0°, 2. satır 180°, 3. satır 0°...) dizilim.
        /// Çiftli blokların aksine TEK SAYIDA satır/sütun (örn. 3, 5, 7 satır) gereken alanlarda kayıpsız çalışır!
        /// </summary>
        private static CandidateLayout EvaluateAlternatingRowsOrCols(
            OrientedVariant vEven,
            OrientedVariant vOdd,
            List<OrientedVariant> fillVariants,
            double usableW,
            double usableH,
            bool alternateRows)
        {
            string label = string.Format(
                CultureInfo.InvariantCulture,
                alternateRows ? "Satır Dönüşümlü Ters-Düz ({0:0}°/{1:0}°)" : "Sütun Dönüşümlü Ters-Düz ({0:0}°/{1:0}°)",
                vEven.AngleDegrees,
                vOdd.AngleDegrees);

            var best = new CandidateLayout
            {
                Name = label,
                PrimaryAnglePriority = GetAnglePriority(vEven.AngleDegrees)
            };

            if (vEven.TrueWidth > usableW + BoundaryFitEpsMm || vEven.TrueHeight > usableH + BoundaryFitEpsMm)
                return best;

            if (alternateRows)
            {
                double stepX = Math.Max(ComputeSelfPitchX(vEven), ComputeSelfPitchX(vOdd));

                Paths64 evenStrip = BuildPeriodicStripX(vEven.CollisionPaths, stepX);
                Paths64 oddStrip = BuildPeriodicStripX(vOdd.CollisionPaths, stepX);

                double[] shiftFracs = { 0.0, 0.5, 0.25, 0.75, 1.0 / 3.0, 2.0 / 3.0 };
                foreach (double frac in shiftFracs)
                {
                    double oddShiftX = stepX * frac;
                    double maxStep = vEven.TrueHeight + vEven.Spacing;

                    double dyEvenToOdd = ClampExactPitch(
                        FindMinContactDistance(evenStrip, vOdd.CollisionPaths, oddShiftX, 0.0, 0.0, 1.0, maxStep + vEven.HalfGap * 2.0 + 1.0),
                        maxStep);
                    double dyOddToEven = ClampExactPitch(
                        FindMinContactDistance(oddStrip, vEven.CollisionPaths, -oddShiftX, 0.0, 0.0, 1.0, maxStep + vEven.HalfGap * 2.0 + 1.0),
                        maxStep);

                    dyEvenToOdd = Math.Max(0.05, dyEvenToOdd);
                    dyOddToEven = Math.Max(0.05, dyOddToEven);

                    var trial = new CandidateLayout { Name = label, PrimaryAnglePriority = best.PrimaryAnglePriority };
                    var placedObstacle = new Paths64();
                    double maxRight = 0.0;
                    double maxTop = 0.0;

                    double y = 0.0;
                    int row = 0;
                    while (true)
                    {
                        bool isOdd = (row % 2 == 1);
                        OrientedVariant curV = isOdd ? vOdd : vEven;
                        if (y + curV.TrueHeight > usableH + BoundaryFitEpsMm)
                            break;

                        double rowOffX = isOdd ? oddShiftX : 0.0;
                        int col = 0;
                        while (true)
                        {
                            double x = rowOffX + col * stepX;
                            if (x + curV.TrueWidth > usableW + BoundaryFitEpsMm)
                                break;

                            trial.Placements.Add(new NestPlacement
                            {
                                AngleDegrees = curV.AngleDegrees,
                                NormDx = curV.NormDx,
                                NormDy = curV.NormDy,
                                LocalX = x,
                                LocalY = y
                            });

                            placedObstacle.AddRange(TranslateMm(curV.CollisionPaths, x, y));
                            if (x + curV.TrueWidth > maxRight) maxRight = x + curV.TrueWidth;
                            if (y + curV.TrueHeight > maxTop) maxTop = y + curV.TrueHeight;
                            col++;
                        }

                        y += isOdd ? dyOddToEven : dyEvenToOdd;
                        row++;
                    }

                    if (fillVariants != null && fillVariants.Count > 0)
                        FillResidualStrips(trial, placedObstacle, fillVariants, usableW, usableH, maxRight, maxTop);

                    trial.CompactnessScore = ComputeCompactness(trial.Placements, vEven, fillVariants);
                    if (IsBetterCandidate(trial, best))
                        best = trial;
                }
            }
            else
            {
                double stepY = Math.Max(ComputeSelfPitchY(vEven), ComputeSelfPitchY(vOdd));

                Paths64 evenCol = BuildPeriodicStripY(vEven.CollisionPaths, stepY);
                Paths64 oddCol = BuildPeriodicStripY(vOdd.CollisionPaths, stepY);

                double[] shiftFracs = { 0.0, 0.5, 0.25, 0.75 };
                foreach (double frac in shiftFracs)
                {
                    double oddShiftY = stepY * frac;
                    double maxStep = vEven.TrueWidth + vEven.Spacing;

                    double dxEvenToOdd = ClampExactPitch(
                        FindMinContactDistance(evenCol, vOdd.CollisionPaths, 0.0, oddShiftY, 1.0, 0.0, maxStep + vEven.HalfGap * 2.0 + 1.0),
                        maxStep);
                    double dxOddToEven = ClampExactPitch(
                        FindMinContactDistance(oddCol, vEven.CollisionPaths, 0.0, -oddShiftY, 1.0, 0.0, maxStep + vEven.HalfGap * 2.0 + 1.0),
                        maxStep);

                    dxEvenToOdd = Math.Max(0.05, dxEvenToOdd);
                    dxOddToEven = Math.Max(0.05, dxOddToEven);

                    var trial = new CandidateLayout { Name = label, PrimaryAnglePriority = best.PrimaryAnglePriority };
                    var placedObstacle = new Paths64();
                    double maxRight = 0.0;
                    double maxTop = 0.0;

                    double x = 0.0;
                    int col = 0;
                    while (true)
                    {
                        bool isOdd = (col % 2 == 1);
                        OrientedVariant curV = isOdd ? vOdd : vEven;
                        if (x + curV.TrueWidth > usableW + BoundaryFitEpsMm)
                            break;

                        double colOffY = isOdd ? oddShiftY : 0.0;
                        int row = 0;
                        while (true)
                        {
                            double y = colOffY + row * stepY;
                            if (y + curV.TrueHeight > usableH + BoundaryFitEpsMm)
                                break;

                            trial.Placements.Add(new NestPlacement
                            {
                                AngleDegrees = curV.AngleDegrees,
                                NormDx = curV.NormDx,
                                NormDy = curV.NormDy,
                                LocalX = x,
                                LocalY = y
                            });

                            placedObstacle.AddRange(TranslateMm(curV.CollisionPaths, x, y));
                            if (x + curV.TrueWidth > maxRight) maxRight = x + curV.TrueWidth;
                            if (y + curV.TrueHeight > maxTop) maxTop = y + curV.TrueHeight;
                            row++;
                        }

                        x += isOdd ? dxOddToEven : dxEvenToOdd;
                        col++;
                    }

                    if (fillVariants != null && fillVariants.Count > 0)
                        FillResidualStrips(trial, placedObstacle, fillVariants, usableW, usableH, maxRight, maxTop);

                    trial.CompactnessScore = ComputeCompactness(trial.Placements, vEven, fillVariants);
                    if (IsBetterCandidate(trial, best))
                        best = trial;
                }
            }

            return best;
        }

        #endregion

        #region 4. Karma 0° + 90° Guillotine Blok Tamamlama Stratejisi (Tam Alan Kullanımı)

        /// <summary>
        /// Alanı tüm olası dikey (Sol 0° + Sağ 90°) ve yatay (Alt 0° + Üst 90°) bölme noktalarında test ederek
        /// dikdörtgenimsi veya uzun parçaların kalan boşluklara 90° döndürülerek maksimum adette sığmasını sağlar.
        /// </summary>
        private static CandidateLayout EvaluateMixedZeroNinetyBlocks(
            OrientedVariant v0,
            OrientedVariant v90,
            List<OrientedVariant> fillVariants,
            double usableW,
            double usableH)
        {
            var best = new CandidateLayout
            {
                Name = "Karma Blok (0° + 90° Tam Alan)",
                PrimaryAnglePriority = 0
            };

            double pitch0X = ComputeSelfPitchX(v0);
            double pitch0Y = ComputeSelfPitchY(v0);
            double pitch90X = ComputeSelfPitchX(v90);
            double pitch90Y = ComputeSelfPitchY(v90);

            // 1) Dikey Bölme: Sol tarafta k sütun vA, kalan sağ şeritte vB (hem (0°,90°) hem (90°,0°))
            EvaluateVerticalBlockSplits(v0, pitch0X, pitch0Y, v90, pitch90X, pitch90Y, fillVariants, usableW, usableH, ref best);
            EvaluateVerticalBlockSplits(v90, pitch90X, pitch90Y, v0, pitch0X, pitch0Y, fillVariants, usableW, usableH, ref best);

            // 2) Yatay Bölme: Alt tarafta k satır vA, kalan üst şeritte vB
            EvaluateHorizontalBlockSplits(v0, pitch0X, pitch0Y, v90, pitch90X, pitch90Y, fillVariants, usableW, usableH, ref best);
            EvaluateHorizontalBlockSplits(v90, pitch90X, pitch90Y, v0, pitch0X, pitch0Y, fillVariants, usableW, usableH, ref best);

            return best;
        }

        private static void EvaluateVerticalBlockSplits(
            OrientedVariant leftV, double leftPitchX, double leftPitchY,
            OrientedVariant rightV, double rightPitchX, double rightPitchY,
            List<OrientedVariant> fillVariants,
            double usableW, double usableH,
            ref CandidateLayout best)
        {
            if (leftV.TrueHeight > usableH + BoundaryFitEpsMm)
                return;

            int maxLeftCols = leftV.TrueWidth <= usableW + BoundaryFitEpsMm
                ? (int)Math.Floor((usableW - leftV.TrueWidth + BoundaryFitEpsMm) / leftPitchX) + 1
                : 0;
            int leftRows = (int)Math.Floor((usableH - leftV.TrueHeight + BoundaryFitEpsMm) / leftPitchY) + 1;
            if (maxLeftCols <= 0 || leftRows <= 0)
                return;

            int stepCol = Math.Max(1, maxLeftCols / 24);
            for (int cLeft = 1; cLeft <= maxLeftCols; cLeft += stepCol)
            {
                double usedLeftW = (cLeft - 1) * leftPitchX + leftV.TrueWidth;
                double rightStartX = usedLeftW + leftV.Spacing;
                double remW = usableW - rightStartX;

                int rightCols = (remW + BoundaryFitEpsMm >= rightV.TrueWidth && usableH + BoundaryFitEpsMm >= rightV.TrueHeight)
                    ? (int)Math.Floor((remW - rightV.TrueWidth + BoundaryFitEpsMm) / rightPitchX) + 1
                    : 0;
                int rightRows = rightCols > 0
                    ? (int)Math.Floor((usableH - rightV.TrueHeight + BoundaryFitEpsMm) / rightPitchY) + 1
                    : 0;

                if (rightCols <= 0 || rightRows <= 0)
                    continue;

                var trial = new CandidateLayout
                {
                    Name = "Karma Blok (0° + 90° Tam Alan)",
                    PrimaryAnglePriority = 0
                };

                var obstacles = new Paths64();
                double maxR = 0.0;
                double maxT = 0.0;

                for (int c = 0; c < cLeft; c++)
                {
                    double x = c * leftPitchX;
                    for (int r = 0; r < leftRows; r++)
                    {
                        double y = r * leftPitchY;
                        trial.Placements.Add(new NestPlacement
                        {
                            AngleDegrees = leftV.AngleDegrees,
                            NormDx = leftV.NormDx,
                            NormDy = leftV.NormDy,
                            LocalX = x,
                            LocalY = y
                        });
                        if (fillVariants != null && fillVariants.Count > 0)
                            obstacles.AddRange(TranslateMm(leftV.CollisionPaths, x, y));
                        if (x + leftV.TrueWidth > maxR) maxR = x + leftV.TrueWidth;
                        if (y + leftV.TrueHeight > maxT) maxT = y + leftV.TrueHeight;
                    }
                }

                for (int c = 0; c < rightCols; c++)
                {
                    double x = rightStartX + c * rightPitchX;
                    for (int r = 0; r < rightRows; r++)
                    {
                        double y = r * rightPitchY;
                        trial.Placements.Add(new NestPlacement
                        {
                            AngleDegrees = rightV.AngleDegrees,
                            NormDx = rightV.NormDx,
                            NormDy = rightV.NormDy,
                            LocalX = x,
                            LocalY = y
                        });
                        if (fillVariants != null && fillVariants.Count > 0)
                            obstacles.AddRange(TranslateMm(rightV.CollisionPaths, x, y));
                        if (x + rightV.TrueWidth > maxR) maxR = x + rightV.TrueWidth;
                        if (y + rightV.TrueHeight > maxT) maxT = y + rightV.TrueHeight;
                    }
                }

                if (fillVariants != null && fillVariants.Count > 0)
                    FillResidualStrips(trial, obstacles, fillVariants, usableW, usableH, maxR, maxT);

                trial.CompactnessScore = ComputeCompactness(trial.Placements, leftV, new List<OrientedVariant> { leftV, rightV });
                if (IsBetterCandidate(trial, best))
                    best = trial;
            }
        }

        private static void EvaluateHorizontalBlockSplits(
            OrientedVariant botV, double botPitchX, double botPitchY,
            OrientedVariant topV, double topPitchX, double topPitchY,
            List<OrientedVariant> fillVariants,
            double usableW, double usableH,
            ref CandidateLayout best)
        {
            if (botV.TrueWidth > usableW + BoundaryFitEpsMm)
                return;

            int botCols = (int)Math.Floor((usableW - botV.TrueWidth + BoundaryFitEpsMm) / botPitchX) + 1;
            int maxBotRows = botV.TrueHeight <= usableH + BoundaryFitEpsMm
                ? (int)Math.Floor((usableH - botV.TrueHeight + BoundaryFitEpsMm) / botPitchY) + 1
                : 0;
            if (botCols <= 0 || maxBotRows <= 0)
                return;

            int stepRow = Math.Max(1, maxBotRows / 24);
            for (int rBot = 1; rBot <= maxBotRows; rBot += stepRow)
            {
                double usedBotH = (rBot - 1) * botPitchY + botV.TrueHeight;
                double topStartY = usedBotH + botV.Spacing;
                double remH = usableH - topStartY;

                int topRows = (remH + BoundaryFitEpsMm >= topV.TrueHeight && usableW + BoundaryFitEpsMm >= topV.TrueWidth)
                    ? (int)Math.Floor((remH - topV.TrueHeight + BoundaryFitEpsMm) / topPitchY) + 1
                    : 0;
                int topCols = topRows > 0
                    ? (int)Math.Floor((usableW - topV.TrueWidth + BoundaryFitEpsMm) / topPitchX) + 1
                    : 0;

                if (topCols <= 0 || topRows <= 0)
                    continue;

                var trial = new CandidateLayout
                {
                    Name = "Karma Blok (0° + 90° Tam Alan)",
                    PrimaryAnglePriority = 0
                };

                var obstacles = new Paths64();
                double maxR = 0.0;
                double maxT = 0.0;

                for (int r = 0; r < rBot; r++)
                {
                    double y = r * botPitchY;
                    for (int c = 0; c < botCols; c++)
                    {
                        double x = c * botPitchX;
                        trial.Placements.Add(new NestPlacement
                        {
                            AngleDegrees = botV.AngleDegrees,
                            NormDx = botV.NormDx,
                            NormDy = botV.NormDy,
                            LocalX = x,
                            LocalY = y
                        });
                        if (fillVariants != null && fillVariants.Count > 0)
                            obstacles.AddRange(TranslateMm(botV.CollisionPaths, x, y));
                        if (x + botV.TrueWidth > maxR) maxR = x + botV.TrueWidth;
                        if (y + botV.TrueHeight > maxT) maxT = y + botV.TrueHeight;
                    }
                }

                for (int r = 0; r < topRows; r++)
                {
                    double y = topStartY + r * topPitchY;
                    for (int c = 0; c < topCols; c++)
                    {
                        double x = c * topPitchX;
                        trial.Placements.Add(new NestPlacement
                        {
                            AngleDegrees = topV.AngleDegrees,
                            NormDx = topV.NormDx,
                            NormDy = topV.NormDy,
                            LocalX = x,
                            LocalY = y
                        });
                        if (fillVariants != null && fillVariants.Count > 0)
                            obstacles.AddRange(TranslateMm(topV.CollisionPaths, x, y));
                        if (x + topV.TrueWidth > maxR) maxR = x + topV.TrueWidth;
                        if (y + topV.TrueHeight > maxT) maxT = y + topV.TrueHeight;
                    }
                }

                if (fillVariants != null && fillVariants.Count > 0)
                    FillResidualStrips(trial, obstacles, fillVariants, usableW, usableH, maxR, maxT);

                trial.CompactnessScore = ComputeCompactness(trial.Placements, botV, new List<OrientedVariant> { botV, topV });
                if (IsBetterCandidate(trial, best))
                    best = trial;
            }
        }

        #endregion

        #region 5. Artık Boşluk Doldurma & Hizalama (Sol-Alt / Ortala / Eşit Dağıt)

        private static void FillResidualStrips(
            CandidateLayout layout,
            Paths64 placedObstacles,
            List<OrientedVariant> variants,
            double usableW,
            double usableH,
            double usedRightX,
            double usedTopY)
        {
            if (variants == null || variants.Count == 0)
                return;

            // Eğer zaten tam alan dolmuşsa (sağ ve üstte en dar parçanın yarısı kadar bile boşluk yoksa) erken çık
            double minVarW = variants.Min(v => v.TrueWidth);
            double minVarH = variants.Min(v => v.TrueHeight);
            if (usableW - usedRightX < minVarW * 0.25 && usableH - usedTopY < minVarH * 0.25)
                return;

            Paths64 obstacles = placedObstacles.Count > 0
                ? Clipper.Union(placedObstacles, FillRule.NonZero)
                : new Paths64();

            // 1) Sağda kalan dikey şeridi doldur (her satırda bağımsız sola kaydırarak içbükey ceplere oturt)
            foreach (var v in variants.OrderBy(x => x.TrueWidth))
            {
                if (v.TrueWidth > usableW + BoundaryFitEpsMm || v.TrueHeight > usableH + BoundaryFitEpsMm)
                    continue;

                double stepX = ComputeSelfPitchX(v);
                double stepY = ComputeSelfPitchY(v);

                for (double y = 0.0; y + v.TrueHeight <= usableH + BoundaryFitEpsMm; y += stepY)
                {
                    double clampedY = Math.Min(y, Math.Max(0.0, usableH - v.TrueHeight));
                    double rowStartX = Math.Max(0.0, usedRightX - v.TrueWidth * 0.5);
                    if (obstacles.Count > 0)
                    {
                        double slideX = FindSlidePositionFromRight(obstacles, v, usableW, clampedY);
                        if (slideX + v.TrueWidth <= usableW + BoundaryFitEpsMm)
                            rowStartX = slideX;
                        else
                            continue;
                    }

                    for (double x = rowStartX; x + v.TrueWidth <= usableW + BoundaryFitEpsMm; x += stepX)
                    {
                        double clampedX = Math.Min(x, Math.Max(0.0, usableW - v.TrueWidth));
                        Paths64 cand = TranslateMm(v.CollisionPaths, clampedX, clampedY);
                        if (!HasOverlap(obstacles, cand))
                        {
                            layout.Placements.Add(new NestPlacement
                            {
                                AngleDegrees = v.AngleDegrees,
                                NormDx = v.NormDx,
                                NormDy = v.NormDy,
                                LocalX = clampedX,
                                LocalY = clampedY
                            });
                            obstacles.AddRange(cand);
                        }
                    }
                }
            }

            // 2) Üstte kalan yatay şeridi doldur (her sütunda bağımsız aşağı kaydırarak içbükey ceplere oturt)
            foreach (var v in variants.OrderBy(x => x.TrueHeight))
            {
                if (v.TrueWidth > usableW + BoundaryFitEpsMm || v.TrueHeight > usableH + BoundaryFitEpsMm)
                    continue;

                double stepX = ComputeSelfPitchX(v);
                double stepY = ComputeSelfPitchY(v);

                for (double x = 0.0; x + v.TrueWidth <= usableW + BoundaryFitEpsMm; x += stepX)
                {
                    double clampedX = Math.Min(x, Math.Max(0.0, usableW - v.TrueWidth));
                    double colStartY = Math.Max(0.0, usedTopY - v.TrueHeight * 0.5);
                    if (obstacles.Count > 0)
                    {
                        double slideY = FindSlidePositionFromTop(obstacles, v, clampedX, usableH);
                        if (slideY + v.TrueHeight <= usableH + BoundaryFitEpsMm)
                            colStartY = slideY;
                        else
                            continue;
                    }

                    for (double y = colStartY; y + v.TrueHeight <= usableH + BoundaryFitEpsMm; y += stepY)
                    {
                        double clampedY = Math.Min(y, Math.Max(0.0, usableH - v.TrueHeight));
                        Paths64 cand = TranslateMm(v.CollisionPaths, clampedX, clampedY);
                        if (!HasOverlap(obstacles, cand))
                        {
                            layout.Placements.Add(new NestPlacement
                            {
                                AngleDegrees = v.AngleDegrees,
                                NormDx = v.NormDx,
                                NormDy = v.NormDy,
                                LocalX = clampedX,
                                LocalY = clampedY
                            });
                            obstacles.AddRange(cand);
                        }
                    }
                }
            }
        }

        private static double FindSlidePositionFromRight(Paths64 obstacles, OrientedVariant v, double usableW, double y)
        {
            double hi = Math.Max(0.0, usableW - v.TrueWidth);
            if (v.TrueWidth > usableW + BoundaryFitEpsMm)
                return usableW + 10.0;
            if (HasOverlap(obstacles, TranslateMm(v.CollisionPaths, hi, y)))
                return usableW + 10.0;

            double lo = 0.0;
            for (int iter = 0; iter < 16; iter++)
            {
                double mid = 0.5 * (lo + hi);
                if (HasOverlap(obstacles, TranslateMm(v.CollisionPaths, mid, y)))
                    lo = mid;
                else
                    hi = mid;
            }
            return hi;
        }

        private static double FindSlidePositionFromTop(Paths64 obstacles, OrientedVariant v, double x, double usableH)
        {
            double hi = Math.Max(0.0, usableH - v.TrueHeight);
            if (v.TrueHeight > usableH + BoundaryFitEpsMm)
                return usableH + 10.0;
            if (HasOverlap(obstacles, TranslateMm(v.CollisionPaths, x, hi)))
                return usableH + 10.0;

            double lo = 0.0;
            for (int iter = 0; iter < 16; iter++)
            {
                double mid = 0.5 * (lo + hi);
                if (HasOverlap(obstacles, TranslateMm(v.CollisionPaths, x, mid)))
                    lo = mid;
                else
                    hi = mid;
            }
            return hi;
        }

        private static void ClampAndAlignPlacements(
            List<NestPlacement> placements,
            Dictionary<int, OrientedVariant> variantMap,
            double usableW,
            double usableH,
            NestAlignmentMode alignment,
            out double usedW,
            out double usedH)
        {
            usedW = 0.0;
            usedH = 0.0;
            if (placements == null || placements.Count == 0)
                return;

            // 1) BoundaryFitEpsMm dahilindeki mikro taşmaları (örn. 54.0002 -> 54.0000) tam sınır içine sabitle
            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = 0.0;
            double maxY = 0.0;

            for (int i = 0; i < placements.Count; i++)
            {
                var p = placements[i];
                GetVariantDimensions(variantMap, p.AngleDegrees, out double w, out double h);

                if (p.LocalX < 0.0) p.LocalX = 0.0;
                if (p.LocalY < 0.0) p.LocalY = 0.0;
                if (p.LocalX + w > usableW && p.LocalX + w <= usableW + BoundaryFitEpsMm * 2.0)
                    p.LocalX = Math.Max(0.0, usableW - w);
                if (p.LocalY + h > usableH && p.LocalY + h <= usableH + BoundaryFitEpsMm * 2.0)
                    p.LocalY = Math.Max(0.0, usableH - h);

                placements[i] = p;
                if (p.LocalX < minX) minX = p.LocalX;
                if (p.LocalY < minY) minY = p.LocalY;
                if (p.LocalX + w > maxX) maxX = p.LocalX + w;
                if (p.LocalY + h > maxY) maxY = p.LocalY + h;
            }

            usedW = Math.Max(0.0, maxX - minX);
            usedH = Math.Max(0.0, maxY - minY);

            if (alignment == NestAlignmentMode.BottomLeft)
            {
                if (minX > 1e-6 || minY > 1e-6)
                {
                    for (int i = 0; i < placements.Count; i++)
                    {
                        var p = placements[i];
                        p.LocalX -= minX;
                        p.LocalY -= minY;
                        placements[i] = p;
                    }
                }
                return;
            }

            if (alignment == NestAlignmentMode.Center)
            {
                double shiftX = Math.Max(0.0, (usableW - usedW) * 0.5) - minX;
                double shiftY = Math.Max(0.0, (usableH - usedH) * 0.5) - minY;
                for (int i = 0; i < placements.Count; i++)
                {
                    var p = placements[i];
                    p.LocalX += shiftX;
                    p.LocalY += shiftY;
                    placements[i] = p;
                }
                return;
            }

            if (alignment == NestAlignmentMode.DistributeEvenly)
            {
                // Çoklu satır/sütun varsa kalan boşluğu aralıklar arasında eşit dağıt; tek satır/sütunsa o eksende ortala!
                double alphaX = double.PositiveInfinity;
                double alphaY = double.PositiveInfinity;
                bool hasMultiX = false;
                bool hasMultiY = false;

                for (int i = 0; i < placements.Count; i++)
                {
                    var p = placements[i];
                    GetVariantDimensions(variantMap, p.AngleDegrees, out double w, out double h);
                    double dx = p.LocalX - minX;
                    double dy = p.LocalY - minY;
                    if (dx > 1e-3)
                    {
                        hasMultiX = true;
                        double lim = (usableW - w) / dx - 1.0;
                        if (lim < alphaX) alphaX = lim;
                    }
                    if (dy > 1e-3)
                    {
                        hasMultiY = true;
                        double lim = (usableH - h) / dy - 1.0;
                        if (lim < alphaY) alphaY = lim;
                    }
                }

                alphaX = hasMultiX ? Math.Max(0.0, alphaX) : 0.0;
                alphaY = hasMultiY ? Math.Max(0.0, alphaY) : 0.0;
                double centerFallbackX = hasMultiX ? 0.0 : Math.Max(0.0, (usableW - usedW) * 0.5);
                double centerFallbackY = hasMultiY ? 0.0 : Math.Max(0.0, (usableH - usedH) * 0.5);

                var distributed = new List<NestPlacement>(placements.Count);
                for (int i = 0; i < placements.Count; i++)
                {
                    var p = placements[i];
                    p.LocalX = hasMultiX ? ((p.LocalX - minX) * (1.0 + alphaX)) : (p.LocalX - minX + centerFallbackX);
                    p.LocalY = hasMultiY ? ((p.LocalY - minY) * (1.0 + alphaY)) : (p.LocalY - minY + centerFallbackY);
                    distributed.Add(p);
                }

                // İçbükey kanca/cep kilitli parçalarda açılma çakışma üretmiyorsa uygula; aksi halde güvenli ortalama yap
                if (!HasAnyInternalCollision(distributed, variantMap))
                {
                    placements.Clear();
                    placements.AddRange(distributed);
                    if (hasMultiX) usedW = usableW;
                    if (hasMultiY) usedH = usableH;
                }
                else
                {
                    double shiftX = Math.Max(0.0, (usableW - usedW) * 0.5) - minX;
                    double shiftY = Math.Max(0.0, (usableH - usedH) * 0.5) - minY;
                    for (int i = 0; i < placements.Count; i++)
                    {
                        var p = placements[i];
                        p.LocalX += shiftX;
                        p.LocalY += shiftY;
                        placements[i] = p;
                    }
                }
            }
        }

        private static bool HasAnyInternalCollision(List<NestPlacement> placements, Dictionary<int, OrientedVariant> variantMap)
        {
            if (placements.Count <= 1 || placements.Count > 250)
                return false;

            var polys = new List<(Rect64 Box, Paths64 Shape)>(placements.Count);
            foreach (var p in placements)
            {
                int key = ((int)Math.Round(p.AngleDegrees) % 360 + 360) % 360;
                if (!variantMap.TryGetValue(key, out OrientedVariant v))
                    continue;
                Paths64 tr = TranslateMm(v.CollisionPaths, p.LocalX, p.LocalY);
                polys.Add((Clipper.GetBounds(tr), tr));
            }

            for (int i = 0; i < polys.Count; i++)
            {
                var a = polys[i];
                for (int j = i + 1; j < polys.Count; j++)
                {
                    var b = polys[j];
                    if (a.Box.right <= b.Box.left || b.Box.right <= a.Box.left ||
                        a.Box.bottom <= b.Box.top || b.Box.bottom <= a.Box.top)
                        continue;

                    if (HasOverlap(a.Shape, b.Shape))
                        return true;
                }
            }
            return false;
        }

        private static void GetVariantDimensions(Dictionary<int, OrientedVariant> variantMap, double angleDeg, out double w, out double h)
        {
            int key = ((int)Math.Round(angleDeg) % 360 + 360) % 360;
            if (variantMap != null && variantMap.TryGetValue(key, out OrientedVariant v))
            {
                w = v.TrueWidth;
                h = v.TrueHeight;
                return;
            }
            w = 1.0;
            h = 1.0;
        }

        #endregion

        #region 6. Yüksek Hassasiyetli İkili Arama (Binary Search) Temas Çözücüsü & Yardımcılar

        private static Paths64 BuildPeriodicStripX(Paths64 shape, double stepX)
        {
            var strip = new Paths64();
            strip.AddRange(TranslateMm(shape, -stepX, 0.0));
            strip.AddRange(shape);
            strip.AddRange(TranslateMm(shape, stepX, 0.0));
            strip.AddRange(TranslateMm(shape, stepX * 2.0, 0.0));
            return Clipper.Union(strip, FillRule.NonZero);
        }

        private static Paths64 BuildPeriodicStripY(Paths64 shape, double stepY)
        {
            var strip = new Paths64();
            strip.AddRange(TranslateMm(shape, 0.0, -stepY));
            strip.AddRange(shape);
            strip.AddRange(TranslateMm(shape, 0.0, stepY));
            strip.AddRange(TranslateMm(shape, 0.0, stepY * 2.0));
            return Clipper.Union(strip, FillRule.NonZero);
        }

        private static double ComputeSelfPitchX(OrientedVariant v)
        {
            double maxAnalytic = v.TrueWidth + v.Spacing;
            double raw = FindMinContactDistance(
                v.CollisionPaths,
                v.CollisionPaths,
                0.0,
                0.0,
                1.0,
                0.0,
                maxAnalytic + v.HalfGap * 2.0 + 1.0);
            return Math.Max(0.05, ClampExactPitch(raw, maxAnalytic));
        }

        private static double ComputeSelfPitchY(OrientedVariant v)
        {
            double maxAnalytic = v.TrueHeight + v.Spacing;
            double raw = FindMinContactDistance(
                v.CollisionPaths,
                v.CollisionPaths,
                0.0,
                0.0,
                0.0,
                1.0,
                maxAnalytic + v.HalfGap * 2.0 + 1.0);
            return Math.Max(0.05, ClampExactPitch(raw, maxAnalytic));
        }

        /// <summary>
        /// İki özdeş sınır kutusu (TrueSize + Spacing) mesafede matematiksel olarak kesinlikle çakışmaz.
        /// İkili arama veya kiriş yuvarlaması bu analitik sınırı mikron düzeyinde aşarsa tam analitik değere kenetler!
        /// </summary>
        private static double ClampExactPitch(double measuredPitch, double analyticBound)
        {
            if (measuredPitch > analyticBound)
                return analyticBound;
            if (Math.Abs(measuredPitch - analyticBound) <= 0.0005)
                return analyticBound;
            return measuredPitch;
        }

        private static bool IsBetterCandidate(CandidateLayout candidate, CandidateLayout currentBest)
        {
            if (candidate == null || candidate.Placements.Count == 0)
                return false;
            if (currentBest == null || currentBest.Placements.Count == 0)
                return true;
            if (candidate.Placements.Count != currentBest.Placements.Count)
                return candidate.Placements.Count > currentBest.Placements.Count;
            if (Math.Abs(candidate.CompactnessScore - currentBest.CompactnessScore) > 0.5)
                return candidate.CompactnessScore < currentBest.CompactnessScore;
            return candidate.PrimaryAnglePriority < currentBest.PrimaryAnglePriority;
        }

        private static double FindMinContactDistance(
            Paths64 fixedA,
            Paths64 movingB,
            double baseX,
            double baseY,
            double dirX,
            double dirY,
            double maxDist)
        {
            const int coarseSteps = 24;
            double safeHi = maxDist;
            double collideLo = 0.0;

            for (int s = coarseSteps - 1; s >= 0; s--)
            {
                double d = maxDist * s / coarseSteps;
                Paths64 testB = TranslateMm(movingB, baseX + dirX * d, baseY + dirY * d);
                if (HasOverlap(fixedA, testB))
                {
                    collideLo = d;
                    break;
                }
                safeHi = d;
            }

            if (safeHi <= 1e-7)
                return 0.0;

            double lo = collideLo;
            double hi = safeHi;
            // 20 iterasyon -> < 0.00001 mm (10 nanometre) temas hassasiyeti!
            for (int iter = 0; iter < 20; iter++)
            {
                double mid = 0.5 * (lo + hi);
                Paths64 testB = TranslateMm(movingB, baseX + dirX * mid, baseY + dirY * mid);
                if (HasOverlap(fixedA, testB))
                    lo = mid;
                else
                    hi = mid;
            }

            return hi;
        }

        private static bool HasOverlap(Paths64 a, Paths64 b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0)
                return false;

            Rect64 ba = Clipper.GetBounds(a);
            Rect64 bb = Clipper.GetBounds(b);
            if (ba.right <= bb.left || bb.right <= ba.left || ba.bottom <= bb.top || bb.bottom <= ba.top)
                return false;

            Paths64 inter = Clipper.Intersect(a, b, FillRule.NonZero);
            if (inter.Count == 0)
                return false;

            // Yalnızca teğet dokunan kenarları (alan = 0) çakışma sayma; gerçek iç örtüşmeyi yakala
            return Math.Abs(Clipper.Area(inter)) > (0.0002 * Scale * Scale);
        }

        private static Paths64 TranslateMm(Paths64 paths, double dxMm, double dyMm)
        {
            long dx = (long)Math.Round(dxMm * Scale);
            long dy = (long)Math.Round(dyMm * Scale);
            return Clipper.TranslatePaths(paths, dx, dy);
        }

        private static double ComputeCompactness(List<NestPlacement> placements, OrientedVariant fallback, List<OrientedVariant> variants)
        {
            if (placements == null || placements.Count == 0)
                return double.PositiveInfinity;

            double maxX = 0.0;
            double maxY = 0.0;
            foreach (var p in placements)
            {
                OrientedVariant v = variants?.FirstOrDefault(x => Math.Abs(x.AngleDegrees - p.AngleDegrees) < 0.5) ?? fallback;
                double w = v != null ? v.TrueWidth : 10.0;
                double h = v != null ? v.TrueHeight : 10.0;
                if (p.LocalX + w > maxX) maxX = p.LocalX + w;
                if (p.LocalY + h > maxY) maxY = p.LocalY + h;
            }
            return maxX * maxY;
        }

        private static List<Point2D> SamplePolyline(CadPolyline poly, double chordTolMm)
        {
            var pts = new List<Point2D>();
            int segs = poly.SegmentCount;
            for (int i = 0; i < segs; i++)
            {
                poly.GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                if (pts.Count == 0)
                    pts.Add(p1);

                if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D center, out double radius, out double sDeg, out double eDeg))
                {
                    bool isCCW = bulge > 0.0;
                    double sweepDeg = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                    double originDeg = isCCW ? sDeg : eDeg;
                    double dir = isCCW ? 1.0 : -1.0;

                    double sweepRad = sweepDeg * Math.PI / 180.0;
                    double maxStepRad = radius > chordTolMm
                        ? 2.0 * Math.Acos(Math.Max(-1.0, Math.Min(1.0, 1.0 - chordTolMm / radius)))
                        : (Math.PI / 12.0);
                    int steps = Math.Max(8, Math.Min(128, (int)Math.Ceiling(sweepRad / Math.Max(0.02, maxStepRad))));

                    for (int k = 1; k <= steps; k++)
                    {
                        Point2D pt = (k == steps)
                            ? p2
                            : Point2D.Polar(center, radius, originDeg + dir * sweepDeg * k / steps);
                        if (pts[pts.Count - 1].DistanceTo(pt) > 1e-5)
                            pts.Add(pt);
                    }
                }
                else
                {
                    if (pts[pts.Count - 1].DistanceTo(p2) > 1e-5)
                        pts.Add(p2);
                }
            }
            return pts;
        }

        private static Path64 SampleArcOrCircle(Point2D center, double radius, double startDeg, double endDeg, bool fullCircle)
        {
            double sweep = fullCircle ? 360.0 : GeometryMath.GetSweepDegreesCCW(startDeg, endDeg);
            // Tam çemberlerde 144 adım (2.5°) ile 0°, 90°, 180°, 270° tepe noktaları %100 tam yakalanır!
            int steps = fullCircle
                ? 144
                : Math.Max(16, Math.Min(144, (int)Math.Ceiling(sweep / 2.5)));
            int count = fullCircle ? steps : (steps + 1);
            var path = new Path64(count);
            for (int i = 0; i < count; i++)
            {
                double ang = startDeg + sweep * i / steps;
                Point2D pt = Point2D.Polar(center, radius, ang);
                path.Add(new Point64((long)Math.Round(pt.X * Scale), (long)Math.Round(pt.Y * Scale)));
            }
            return path;
        }

        private static Path64 ToPath64(List<Point2D> pts)
        {
            var p = new Path64(pts.Count);
            for (int i = 0; i < pts.Count; i++)
                p.Add(new Point64((long)Math.Round(pts[i].X * Scale), (long)Math.Round(pts[i].Y * Scale)));
            return p;
        }

        private static void EnsurePositiveOrientation(Path64 path)
        {
            if (path.Count >= 3 && Clipper.Area(path) < 0.0)
                path.Reverse();
        }

        #endregion
    }
}
