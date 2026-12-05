using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using NMDRAW.Core;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public enum NestRotationMode
    {
        /// <summary>0°, 90°, 180°, 270° ve karşılıklı (0°+180°) iç içe kenetlemeli maksimum verim modu.</summary>
        AllAnglesInterlock,
        /// <summary>Yalnızca 0° ve 180° (Strafor lif/tel yönünü koruyarak karşılıklı iç içe kenetleme).</summary>
        ZeroAnd180Only,
        /// <summary>Döndürme kapalı (Yalnızca 0°).</summary>
        FixedZeroOnly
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
        public Point2D SheetOrigin { get; set; } = Point2D.Zero;
        public double SheetWidth { get; set; } = 1000.0;
        public double SheetHeight { get; set; } = 500.0;
        public double PartSpacing { get; set; } = 2.0;
        public double EdgeMargin { get; set; } = 5.0;
        public NestRotationMode RotationMode { get; set; } = NestRotationMode.AllAnglesInterlock;
        public bool CreateSheetBorder { get; set; } = true;
    }

    public class NestingResult
    {
        public List<NestPlacement> Placements { get; } = new List<NestPlacement>();
        public List<CadEntity> GeneratedEntities { get; } = new List<CadEntity>();
        public CadPolyline SheetBorderEntity { get; set; }
        public int TotalCount => Placements.Count;
        public double SinglePartAreaMm2 { get; set; }
        public double SheetAreaMm2 { get; set; }
        public double UtilizationPercent => SheetAreaMm2 > 1e-6
            ? Math.Min(100.0, (TotalCount * SinglePartAreaMm2 / SheetAreaMm2) * 100.0)
            : 0.0;
        public string StrategyName { get; set; } = string.Empty;
    }

    /// <summary>
    /// Strafor / CNC Gerçek-Şekil (True-Shape) ve Karşılıklı İç İçe Kenetlemeli (0°+180° Interlocking)
    /// Otomatik Yerleştirme (Nesting) Motoru.
    /// Clipper2 tabanlı çarpışma testi ile söve/kartonpiyer gibi içbükey profilleri birbirinin boşluğuna
    /// yerleştirerek plakadan çıkabilecek maksimum parça adedini hesaplar.
    /// </summary>
    public class NestingEngine
    {
        private const double Scale = 1000.0; // 0.001 mm hassasiyetli hızlı 64-bit Clipper2 ölçeği

        private sealed class OrientedVariant
        {
            public double AngleDegrees;
            public double NormDx;
            public double NormDy;
            public double TrueWidth;
            public double TrueHeight;
            public Paths64 CollisionPaths; // (0,0) tabanlı, Spacing/2 şişirilmiş çarpışma poligonu
            public double HalfGap;
        }

        private sealed class CandidateLayout
        {
            public List<NestPlacement> Placements = new List<NestPlacement>();
            public double CompactnessScore;
            public string Name;
        }

        public NestingResult ComputeBestNesting(IReadOnlyList<CadEntity> sourceEntities, NestingParameters parameters)
        {
            var result = new NestingResult();
            if (sourceEntities == null || sourceEntities.Count == 0 || parameters == null)
                return result;

            double sheetW = Math.Max(1.0, parameters.SheetWidth);
            double sheetH = Math.Max(1.0, parameters.SheetHeight);
            double margin = Math.Max(0.0, parameters.EdgeMargin);
            double spacing = Math.Max(0.0, parameters.PartSpacing);

            result.SheetAreaMm2 = sheetW * sheetH;

            double usableW = sheetW - 2.0 * margin;
            double usableH = sheetH - 2.0 * margin;
            if (usableW <= 0.1 || usableH <= 0.1)
                return result;

            BoundingBox2D srcBounds = BoundingBox2D.Empty;
            foreach (var e in sourceEntities)
                srcBounds.Include(e.GetBounds());
            if (srcBounds.IsEmpty)
                return result;

            Point2D pivot = srcBounds.Center;

            // 1. Seçili nesnelerden gerçek katı siluet poligonunu oluştur
            Paths64 baseSolid = ExtractSolidSilhouette(sourceEntities, out double partAreaMm2);
            if (baseSolid.Count == 0)
                return result;

            result.SinglePartAreaMm2 = partAreaMm2;

            // 2. İzin verilen açılar için normalize edilmiş çarpışma varyantlarını hazırla
            double[] allowedAngles;
            if (parameters.RotationMode == NestRotationMode.FixedZeroOnly)
                allowedAngles = new[] { 0.0 };
            else if (parameters.RotationMode == NestRotationMode.ZeroAnd180Only)
                allowedAngles = new[] { 0.0, 180.0 };
            else
                allowedAngles = new[] { 0.0, 90.0, 180.0, 270.0 };

            double halfGap = Math.Max(0.005, spacing * 0.5);
            var variants = new Dictionary<int, OrientedVariant>();
            foreach (double ang in allowedAngles)
            {
                var v = BuildOrientedVariant(baseSolid, pivot, ang, halfGap);
                if (v != null)
                    variants[(int)Math.Round(ang)] = v;
            }

            if (variants.Count == 0)
                return result;

            var candidates = new List<CandidateLayout>();

            // Strateji A: Tek yönlü sıkı kafes + kaydırmalı (petek/staggered) dizilim + artık alan doldurma
            foreach (var kv in variants)
            {
                candidates.Add(EvaluateSingleLattice(kv.Value, variants.Values.ToList(), usableW, usableH, staggered: false));
                candidates.Add(EvaluateSingleLattice(kv.Value, variants.Values.ToList(), usableW, usableH, staggered: true));
            }

            // Strateji B: Karşılıklı İç İçe Kenetlemeli Çift (0°+180° ve 90°+270° Söve / Kartonpiyer Kenetleme!)
            if (variants.TryGetValue(0, out OrientedVariant v0) && variants.TryGetValue(180, out OrientedVariant v180))
            {
                candidates.Add(EvaluateInterlockedPairStrategy(v0, v180, variants.Values.ToList(), usableW, usableH, verticalPairing: true));
                candidates.Add(EvaluateInterlockedPairStrategy(v0, v180, variants.Values.ToList(), usableW, usableH, verticalPairing: false));
            }

            if (variants.TryGetValue(90, out OrientedVariant v90) && variants.TryGetValue(270, out OrientedVariant v270))
            {
                candidates.Add(EvaluateInterlockedPairStrategy(v90, v270, variants.Values.ToList(), usableW, usableH, verticalPairing: true));
                candidates.Add(EvaluateInterlockedPairStrategy(v90, v270, variants.Values.ToList(), usableW, usableH, verticalPairing: false));
            }

            // En yüksek parça adedini veren (eşitlikte en kompakt alanı kullanan) stratejiyi seç!
            CandidateLayout winner = candidates
                .Where(c => c != null && c.Placements.Count > 0)
                .OrderByDescending(c => c.Placements.Count)
                .ThenBy(c => c.CompactnessScore)
                .FirstOrDefault();

            Point2D usableOrigin = new Point2D(parameters.SheetOrigin.X + margin, parameters.SheetOrigin.Y + margin);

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

            if (winner == null)
                return result;

            result.StrategyName = winner.Name;
            result.Placements.AddRange(winner.Placements);

            // Seçilen yerleşimleri gerçek CAD nesnelerine dönüştür (tüm Yay/Bulge/Katman/Renk özellikleri korunur)
            foreach (var pl in winner.Placements)
            {
                double worldShiftX = pl.NormDx + usableOrigin.X + pl.LocalX;
                double worldShiftY = pl.NormDy + usableOrigin.Y + pl.LocalY;

                foreach (var src in sourceEntities)
                {
                    var clone = src.Clone();
                    if (Math.Abs(pl.AngleDegrees) > 1e-6)
                        EntityTransformService.RotateInPlace(clone, pivot, pl.AngleDegrees);
                    EntityTransformService.TranslateInPlace(clone, worldShiftX, worldShiftY);
                    result.GeneratedEntities.Add(clone);
                }
            }

            return result;
        }

        #region 1. Gerçek Şekil Siluet Çıkarımı & Dönüşüm

        private static Paths64 ExtractSolidSilhouette(IReadOnlyList<CadEntity> entities, out double areaMm2)
        {
            areaMm2 = 0.0;
            var clones = entities.Where(e => e != null).Select(e => e.Clone()).ToList();

            // Açık çizgi ve yaylardan oluşan kapalı söve/profil konturlarını geçici olarak birleştir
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
                        var pts = SamplePolyline(poly, chordTolMm: 0.25);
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
                }
            }

            var combined = new Paths64();
            if (closedSolids.Count > 0)
            {
                // Tüm kapalı konturların içini dolu strafor gövdesi olarak birleştir
                combined.AddRange(Clipper.Union(closedSolids, FillRule.Positive));
            }

            if (openStrokes.Count > 0)
            {
                var co = new ClipperOffset();
                co.AddPaths(openStrokes, JoinType.Round, EndType.Round);
                var strokePolys = new Paths64();
                co.Execute(0.6 * Scale, strokePolys);
                combined.AddRange(strokePolys);
                combined = Clipper.Union(combined, FillRule.NonZero);
            }

            if (combined.Count == 0)
                return combined;

            combined = Clipper.SimplifyPaths(combined, 0.12 * Scale, isClosedPaths: true);
            double rawArea = Math.Abs(Clipper.Area(combined)) / (Scale * Scale);
            areaMm2 = Math.Max(1.0, rawArea);
            return combined;
        }

        private static OrientedVariant BuildOrientedVariant(Paths64 baseSolid, Point2D pivot, double angleDeg, double halfGap)
        {
            double rad = angleDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double pivX = pivot.X * Scale;
            double pivY = pivot.Y * Scale;

            var rotated = new Paths64(baseSolid.Count);
            foreach (var path in baseSolid)
            {
                var rp = new Path64(path.Count);
                foreach (var pt in path)
                {
                    double dx = pt.X - pivX;
                    double dy = pt.Y - pivY;
                    long rx = (long)Math.Round(pivX + dx * cos - dy * sin);
                    long ry = (long)Math.Round(pivY + dx * sin + dy * cos);
                    rp.Add(new Point64(rx, ry));
                }
                rotated.Add(rp);
            }

            Rect64 tightBounds = Clipper.GetBounds(rotated);
            if (tightBounds.Width <= 0 || tightBounds.Height <= 0)
                return null;

            long shiftX = -tightBounds.left;
            long shiftY = -tightBounds.top;
            Paths64 normalizedSolid = Clipper.TranslatePaths(rotated, shiftX, shiftY);

            double trueW = tightBounds.Width / Scale;
            double trueH = tightBounds.Height / Scale;

            // Parçalar arası tam 'spacing' boşluğu garantilemek için her parçayı halfGap kadar dışa şişir
            var co = new ClipperOffset(miterLimit: 2.2, arcTolerance: 0.15 * Scale);
            co.AddPaths(normalizedSolid, JoinType.Miter, EndType.Polygon);
            var inflated = new Paths64();
            co.Execute(halfGap * Scale, inflated);
            inflated = Clipper.SimplifyPaths(inflated, 0.12 * Scale, isClosedPaths: true);

            return new OrientedVariant
            {
                AngleDegrees = angleDeg,
                NormDx = shiftX / Scale,
                NormDy = shiftY / Scale,
                TrueWidth = trueW,
                TrueHeight = trueH,
                CollisionPaths = inflated,
                HalfGap = halfGap
            };
        }

        #endregion

        #region 2. Karşılıklı İç İçe Kenetlemeli Çift (0° + 180°) Stratejisi

        private static CandidateLayout EvaluateInterlockedPairStrategy(
            OrientedVariant vA,
            OrientedVariant vB,
            List<OrientedVariant> allVariants,
            double usableW,
            double usableH,
            bool verticalPairing)
        {
            var layout = new CandidateLayout
            {
                Name = verticalPairing ? "Karşılıklı Dikey Kenetleme (0°+180°)" : "Karşılıklı Yatay Kenetleme (0°+180°)"
            };

            if (vA.TrueWidth > usableW + 1e-5 || vA.TrueHeight > usableH + 1e-5)
                return layout;

            // En sıkı iç içe geçen (A, B) çift bağıl konum adaylarını (relX, relY) tara!
            var rawPairs = new List<(double RelX, double RelY, double PairW, double PairH, bool IsFlush)>();

            const int transverseSamples = 25;
            if (verticalPairing)
            {
                // B'yi A'nın üstüne/içine dikey yaklaştır (dx = 0 tam hizalı söve kenetlemesi dahil!)
                for (int i = 0; i < transverseSamples; i++)
                {
                    double frac = (i == 0) ? 0.0 : (-0.60 + 1.20 * (i - 1) / (transverseSamples - 2));
                    double testDx = frac * vA.TrueWidth;

                    double minX = Math.Min(0.0, testDx);
                    double maxX = Math.Max(vA.TrueWidth, testDx + vB.TrueWidth);
                    if (maxX - minX > usableW + 1e-5)
                        continue;

                    // Hem yukarıdan aşağıya (+Y) hem aşağıdan yukarıya (-Y) kenetlemeyi dene!
                    foreach (double dirSign in new[] { 1.0, -1.0 })
                    {
                        double contactDist = FindMinContactDistance(
                            vA.CollisionPaths,
                            vB.CollisionPaths,
                            testDx,
                            0.0,
                            0.0,
                            dirSign,
                            maxDist: vA.TrueHeight + vB.TrueHeight + vA.HalfGap * 3.0);

                        double ry = dirSign * contactDist;
                        double minY = Math.Min(0.0, ry);
                        double maxY = Math.Max(vA.TrueHeight, ry + vB.TrueHeight);
                        double pairH = maxY - minY;
                        double pairW = maxX - minX;

                        if (pairH > usableH + 1e-5)
                            continue;

                        rawPairs.Add((testDx, ry, pairW, pairH, Math.Abs(testDx) < 1e-6));
                    }
                }
            }
            else
            {
                // Yatay kenetleme: B'yi A'nın sağına/soluna iç içe yaklaştır
                for (int i = 0; i < transverseSamples; i++)
                {
                    double frac = (i == 0) ? 0.0 : (-0.60 + 1.20 * (i - 1) / (transverseSamples - 2));
                    double testDy = frac * vA.TrueHeight;

                    double minY = Math.Min(0.0, testDy);
                    double maxY = Math.Max(vA.TrueHeight, testDy + vB.TrueHeight);
                    if (maxY - minY > usableH + 1e-5)
                        continue;

                    foreach (double dirSign in new[] { 1.0, -1.0 })
                    {
                        double contactDist = FindMinContactDistance(
                            vA.CollisionPaths,
                            vB.CollisionPaths,
                            0.0,
                            testDy,
                            dirSign,
                            0.0,
                            maxDist: vA.TrueWidth + vB.TrueWidth + vA.HalfGap * 3.0);

                        double rx = dirSign * contactDist;
                        double minX = Math.Min(0.0, rx);
                        double maxX = Math.Max(vA.TrueWidth, rx + vB.TrueWidth);
                        double pairW = maxX - minX;
                        double pairH = maxY - minY;

                        if (pairW > usableW + 1e-5)
                            continue;

                        rawPairs.Add((rx, testDy, pairW, pairH, Math.Abs(testDy) < 1e-6));
                    }
                }
            }

            if (rawPairs.Count == 0)
                return layout;

            // Farklı plaka oranlarında sütun/satır kaybı yaşamamak için en güçlü finalist çiftleri seç
            var finalists = new List<(double RelX, double RelY)>();
            void AddFinalist((double RelX, double RelY, double PairW, double PairH, bool IsFlush) cand)
            {
                foreach (var f in finalists)
                {
                    if (Math.Abs(f.RelX - cand.RelX) < 0.4 && Math.Abs(f.RelY - cand.RelY) < 0.4)
                        return;
                }
                finalists.Add((cand.RelX, cand.RelY));
            }

            var bestFlush = rawPairs.Where(p => p.IsFlush).OrderBy(p => p.PairW * p.PairH).FirstOrDefault();
            if (rawPairs.Any(p => p.IsFlush)) AddFinalist(bestFlush);
            AddFinalist(rawPairs.OrderBy(p => p.PairW * p.PairH).First());
            AddFinalist(rawPairs.OrderBy(p => p.PairH).ThenBy(p => p.PairW).First());
            AddFinalist(rawPairs.OrderBy(p => p.PairW).ThenBy(p => p.PairH).First());
            AddFinalist(rawPairs.OrderByDescending(p => Math.Floor(usableW / Math.Max(1.0, p.PairW)) * Math.Floor(usableH / Math.Max(1.0, p.PairH)))
                                .ThenBy(p => p.PairW * p.PairH).First());

            CandidateLayout bestFinalLayout = layout;
            foreach (var fin in finalists)
            {
                var trial = BuildPairGridLayout(layout.Name, vA, vB, allVariants, usableW, usableH, fin.RelX, fin.RelY);
                if (trial.Placements.Count > bestFinalLayout.Placements.Count ||
                    (trial.Placements.Count == bestFinalLayout.Placements.Count &&
                     trial.Placements.Count > 0 &&
                     trial.CompactnessScore < bestFinalLayout.CompactnessScore))
                {
                    bestFinalLayout = trial;
                }
            }

            return bestFinalLayout;
        }

        private static CandidateLayout BuildPairGridLayout(
            string strategyName,
            OrientedVariant vA,
            OrientedVariant vB,
            List<OrientedVariant> allVariants,
            double usableW,
            double usableH,
            double bestRelX,
            double bestRelY)
        {
            var layout = new CandidateLayout { Name = strategyName };

            // Çifti sol-alt köşesi (0,0) olacak şekilde normalize et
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

            // Ardışık çiftlerin birbirine ne kadar yaklaşabildiğini (stepX, stepY) hesapla
            double stepX = FindMinContactDistance(pairCollision, pairCollision, 0.0, 0.0, 1.0, 0.0, pairWidth + vA.HalfGap * 4.0);
            double stepY = FindMinContactDistance(pairCollision, pairCollision, 0.0, 0.0, 0.0, 1.0, pairHeight + vA.HalfGap * 4.0);
            stepX = Math.Max(0.5, stepX);
            stepY = Math.Max(0.5, stepY);

            int cols = (int)Math.Floor((usableW - pairWidth + 1e-5) / stepX) + 1;
            int rows = (int)Math.Floor((usableH - pairHeight + 1e-5) / stepY) + 1;
            if (cols <= 0 || rows <= 0)
                return layout;

            var placedObstacle = new Paths64();
            for (int c = 0; c < cols; c++)
            {
                double baseX = c * stepX;
                if (baseX + pairWidth > usableW + 1e-4) break;

                for (int r = 0; r < rows; r++)
                {
                    double baseY = r * stepY;
                    if (baseY + pairHeight > usableH + 1e-4) break;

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
                }
            }

            // Çiftlerin dışında plaka sağında ve üstünde kalan boş şeritlere sığabilen tekil parçaları ekle!
            double usedRightX = (cols - 1) * stepX + pairWidth;
            double usedTopY = (rows - 1) * stepY + pairHeight;
            FillResidualStrips(layout, placedObstacle, allVariants, usableW, usableH, usedRightX, usedTopY);

            layout.CompactnessScore = ComputeCompactness(layout.Placements, allVariants);
            return layout;
        }

        #endregion

        #region 3. Tek Yönlü Sıkı Kafes & Petek (Staggered) Stratejisi + Artık Şerit Doldurma

        private static CandidateLayout EvaluateSingleLattice(
            OrientedVariant primary,
            List<OrientedVariant> allVariants,
            double usableW,
            double usableH,
            bool staggered)
        {
            var layout = new CandidateLayout
            {
                Name = string.Format("Sıkı Dizilim ({0:0}°{1})", primary.AngleDegrees, staggered ? " Kaydırmalı" : "")
            };

            if (primary.TrueWidth > usableW + 1e-5 || primary.TrueHeight > usableH + 1e-5)
                return layout;

            double stepX = FindMinContactDistance(
                primary.CollisionPaths,
                primary.CollisionPaths,
                0.0,
                0.0,
                1.0,
                0.0,
                primary.TrueWidth + primary.HalfGap * 4.0);
            stepX = Math.Max(0.5, stepX);

            double staggerX = staggered ? (stepX * 0.5) : 0.0;
            double stepY;

            if (staggered)
            {
                // Tek satırdaki iki komşu parçaya karşı üst satırın petek (yarım adım kaydırmalı) yaklaşma mesafesi
                Paths64 twoRowBase = new Paths64();
                twoRowBase.AddRange(primary.CollisionPaths);
                twoRowBase.AddRange(TranslateMm(primary.CollisionPaths, stepX, 0.0));
                twoRowBase = Clipper.Union(twoRowBase, FillRule.NonZero);

                stepY = FindMinContactDistance(
                    twoRowBase,
                    primary.CollisionPaths,
                    staggerX,
                    0.0,
                    0.0,
                    1.0,
                    primary.TrueHeight + primary.HalfGap * 4.0);
            }
            else
            {
                stepY = FindMinContactDistance(
                    primary.CollisionPaths,
                    primary.CollisionPaths,
                    0.0,
                    0.0,
                    0.0,
                    1.0,
                    primary.TrueHeight + primary.HalfGap * 4.0);
            }
            stepY = Math.Max(0.5, stepY);

            var placedObstacle = new Paths64();
            double maxRight = 0.0;
            double maxTop = 0.0;

            int row = 0;
            while (true)
            {
                double y = row * stepY;
                if (y + primary.TrueHeight > usableH + 1e-4)
                    break;

                double rowOffsetX = (staggered && (row % 2 == 1)) ? staggerX : 0.0;
                int col = 0;
                while (true)
                {
                    double x = rowOffsetX + col * stepX;
                    if (x + primary.TrueWidth > usableW + 1e-4)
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

            FillResidualStrips(layout, placedObstacle, allVariants, usableW, usableH, maxRight, maxTop);
            layout.CompactnessScore = ComputeCompactness(layout.Placements, allVariants);
            return layout;
        }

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

            Paths64 obstacles = placedObstacles.Count > 0
                ? Clipper.Union(placedObstacles, FillRule.NonZero)
                : new Paths64();

            // 1) Sağda kalan dikey şeridi doldur (her satırda bağımsız sola kaydırarak içbükey boşluklara yerleştir)
            foreach (var v in variants.OrderBy(x => x.TrueWidth))
            {
                if (v.TrueWidth > usableW + 1e-4 || v.TrueHeight > usableH + 1e-4) continue;

                double stepX = Math.Max(1.0, v.TrueWidth + v.HalfGap * 2.0);
                double stepY = Math.Max(1.0, v.TrueHeight + v.HalfGap * 2.0);

                for (double y = 0.0; y + v.TrueHeight <= usableH + 1e-4; y += stepY)
                {
                    double rowStartX = Math.Max(0.0, usedRightX - v.TrueWidth * 0.45);
                    if (obstacles.Count > 0)
                    {
                        double slideX = FindSlidePositionFromRight(obstacles, v, usableW, y);
                        if (slideX + v.TrueWidth <= usableW + 1e-4)
                            rowStartX = slideX;
                        else
                            continue;
                    }

                    for (double x = rowStartX; x + v.TrueWidth <= usableW + 1e-4; x += stepX)
                    {
                        Paths64 cand = TranslateMm(v.CollisionPaths, x, y);
                        if (!HasOverlap(obstacles, cand))
                        {
                            layout.Placements.Add(new NestPlacement
                            {
                                AngleDegrees = v.AngleDegrees,
                                NormDx = v.NormDx,
                                NormDy = v.NormDy,
                                LocalX = x,
                                LocalY = y
                            });
                            obstacles.AddRange(cand);
                        }
                    }
                }
            }

            // 2) Üstte kalan yatay şeridi doldur (her sütunda bağımsız aşağı kaydırarak içbükey boşluklara yerleştir)
            foreach (var v in variants.OrderBy(x => x.TrueHeight))
            {
                if (v.TrueWidth > usableW + 1e-4 || v.TrueHeight > usableH + 1e-4) continue;

                double stepX = Math.Max(1.0, v.TrueWidth + v.HalfGap * 2.0);
                double stepY = Math.Max(1.0, v.TrueHeight + v.HalfGap * 2.0);

                for (double x = 0.0; x + v.TrueWidth <= usableW + 1e-4; x += stepX)
                {
                    double colStartY = Math.Max(0.0, usedTopY - v.TrueHeight * 0.45);
                    if (obstacles.Count > 0)
                    {
                        double slideY = FindSlidePositionFromTop(obstacles, v, x, usableH);
                        if (slideY + v.TrueHeight <= usableH + 1e-4)
                            colStartY = slideY;
                        else
                            continue;
                    }

                    for (double y = colStartY; y + v.TrueHeight <= usableH + 1e-4; y += stepY)
                    {
                        Paths64 cand = TranslateMm(v.CollisionPaths, x, y);
                        if (!HasOverlap(obstacles, cand))
                        {
                            layout.Placements.Add(new NestPlacement
                            {
                                AngleDegrees = v.AngleDegrees,
                                NormDx = v.NormDx,
                                NormDy = v.NormDy,
                                LocalX = x,
                                LocalY = y
                            });
                            obstacles.AddRange(cand);
                        }
                    }
                }
            }
        }

        private static double FindSlidePositionFromRight(Paths64 obstacles, OrientedVariant v, double usableW, double y)
        {
            double hi = usableW - v.TrueWidth;
            if (hi < 0.0) return usableW + 10.0;
            if (HasOverlap(obstacles, TranslateMm(v.CollisionPaths, hi, y)))
                return usableW + 10.0;

            double lo = 0.0;
            for (int iter = 0; iter < 11; iter++)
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
            double hi = usableH - v.TrueHeight;
            if (hi < 0.0) return usableH + 10.0;
            if (HasOverlap(obstacles, TranslateMm(v.CollisionPaths, x, hi)))
                return usableH + 10.0;

            double lo = 0.0;
            for (int iter = 0; iter < 11; iter++)
            {
                double mid = 0.5 * (lo + hi);
                if (HasOverlap(obstacles, TranslateMm(v.CollisionPaths, x, mid)))
                    lo = mid;
                else
                    hi = mid;
            }
            return hi;
        }

        #endregion

        #region 4. Clipper2 İkili Arama (Binary Search) Temas Çözücüsü ve Örnekleme Yardımcıları

        /// <summary>
        /// Sabit A poligonuna göre B poligonunu (baseX + t*dirX, baseY + t*dirY) doğrultusunda kaydırarak
        /// çakışmanın bittiği en küçük t >= 0 temas mesafesini bulur.
        /// </summary>
        private static double FindMinContactDistance(
            Paths64 fixedA,
            Paths64 movingB,
            double baseX,
            double baseY,
            double dirX,
            double dirY,
            double maxDist)
        {
            // Önce kaba tarama ile dıştan içeri doğru ilk çakışma sınırını yakala (içbükey cep atlamalarını önler!)
            const int coarseSteps = 16;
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

            if (safeHi <= 1e-6)
                return 0.0;

            double lo = collideLo;
            double hi = safeHi;
            for (int iter = 0; iter < 12; iter++)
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

            return Math.Abs(Clipper.Area(inter)) > (0.0005 * Scale * Scale);
        }

        private static Paths64 TranslateMm(Paths64 paths, double dxMm, double dyMm)
        {
            long dx = (long)Math.Round(dxMm * Scale);
            long dy = (long)Math.Round(dyMm * Scale);
            return Clipper.TranslatePaths(paths, dx, dy);
        }

        private static double ComputeCompactness(List<NestPlacement> placements, List<OrientedVariant> variants)
        {
            if (placements.Count == 0) return double.PositiveInfinity;
            double maxX = 0.0;
            double maxY = 0.0;
            foreach (var p in placements)
            {
                var v = variants.FirstOrDefault(x => Math.Abs(x.AngleDegrees - p.AngleDegrees) < 0.5);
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
                        : (Math.PI / 6.0);
                    int steps = Math.Max(4, Math.Min(64, (int)Math.Ceiling(sweepRad / Math.Max(0.05, maxStepRad))));

                    for (int k = 1; k <= steps; k++)
                    {
                        Point2D pt = (k == steps)
                            ? p2
                            : Point2D.Polar(center, radius, originDeg + dir * sweepDeg * k / steps);
                        if (pts[pts.Count - 1].DistanceTo(pt) > 1e-4)
                            pts.Add(pt);
                    }
                }
                else
                {
                    if (pts[pts.Count - 1].DistanceTo(p2) > 1e-4)
                        pts.Add(p2);
                }
            }
            return pts;
        }

        private static Path64 SampleArcOrCircle(Point2D center, double radius, double startDeg, double endDeg, bool fullCircle)
        {
            double sweep = fullCircle ? 360.0 : GeometryMath.GetSweepDegreesCCW(startDeg, endDeg);
            int steps = Math.Max(16, Math.Min(96, (int)Math.Ceiling(sweep / 5.0)));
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
