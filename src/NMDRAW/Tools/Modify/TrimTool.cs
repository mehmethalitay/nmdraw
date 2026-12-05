using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class ExtendTool : TrimTool
    {
        public ExtendTool() : base(defaultExtendMode: true) { }
    }

    /// <summary>
    /// AutoCAD 2026 tarzı Eksiksiz Quick Trim (TR) ve Quick Extend (EX):
    /// 1) Tek tıklamayla kesişen alt parçayı budar; kesişimi olmayan / tek parça kalan çizgileri de tamamen silerek temizler!
    /// 2) Nesne üzerinden basılı sürüklenirse çizik (Fence) boyunca tüm çizgileri budar.
    /// 3) Boş alana tıklanıp (basılı tutmadan iki tıklamayla veya basılı sürükleyerek) dikdörtgen kutu açıldığında
    ///    seçilen bölgedeki TÜM çizgileri ve tekil parçaları eksiksiz trimler!
    /// 4) Shift tuşu basılı tutulduğunda anlık Trim ↔ Extend geçişi sağlar.
    /// </summary>
    public class TrimTool : IEditorTool
    {
        private const float DragThresholdPixels = 5.0f;
        private const double PickboxRadiusPixels = 8.5;
        private const double CutterHitTolerance = 1e-4;
        private const double SplitParamTolerance = 1e-5;

        private static readonly SKPaint TrimPreviewPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3.2f,
            Color = new SKColor(0xEF, 0x44, 0x44, 0xE6),
            PathEffect = SKPathEffect.CreateDash(new[] { 5f, 4f }, 0f),
            IsAntialias = true
        };

        private static readonly SKPaint ExtendPreviewPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.6f,
            Color = new SKColor(0x22, 0xC5, 0x5E, 0xEE),
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0f),
            IsAntialias = true
        };

        private static readonly SKPaint DragFencePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.8f,
            Color = new SKColor(0xFF, 0x57, 0x22, 0xDC),
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0f),
            IsAntialias = true
        };

        private static readonly SKPaint WindowTrimFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0xEF, 0x44, 0x44, 0x22),
            IsAntialias = true
        };

        private static readonly SKPaint WindowTrimBorder = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = new SKColor(0xEF, 0x44, 0x44),
            IsAntialias = true
        };

        private static readonly SKPaint CrossingTrimFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x10, 0x7C, 0x10, 0x28),
            IsAntialias = true
        };

        private static readonly SKPaint CrossingTrimBorder = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = new SKColor(0x22, 0xC5, 0x5E),
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0f),
            IsAntialias = true
        };

        private readonly bool _defaultExtendMode;
        private EditorContext _ctx;
        private CadEntity _hoverPreviewPiece;
        private bool _hoverIsExtend;

        // Sürüklemeli Fence kesimi (doğrudan nesne üzerinden başlarsa)
        private bool _isDraggingFence;
        private Point2D _lastDragWorld;
        private readonly List<Point2D> _fenceTrailWorld = new List<Point2D>();

        // Dikdörtgensel Bölge Trim / Extend (boş alandan 2 tıklama veya sürükleme ile!)
        private bool _pendingEmptyBoxPress;
        private bool _isDragBoxActive;
        private bool _isTwoClickBoxActive;
        private Point2D _boxStartWorld;
        private Point2D _boxCurrentWorld;
        private SKPoint _boxStartScreen;

        private bool IsAnyBoxActive => _isDragBoxActive || _isTwoClickBoxActive;

        public TrimTool(bool defaultExtendMode = false)
        {
            _defaultExtendMode = defaultExtendMode;
        }

        public string Name => _defaultExtendMode ? "EXTEND" : "TRIM";
        public bool ShowPickbox => !_isDraggingFence && !IsAnyBoxActive;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        private bool IsCurrentModeExtend(bool isShiftDown)
        {
            return _defaultExtendMode ^ isShiftDown;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            ResetStates();
            _ctx.Document.ClearSelection();

            if (_defaultExtendMode)
            {
                _ctx.LogMessage("Komut: EX (Quick Extend — Shift: Trim)");
                _ctx.SetPrompt("EXTEND — Uzatılacak çizgiye tıklayın veya alan seçin [Shift: Geçici Trim | Çıkış: Enter/Esc]:");
            }
            else
            {
                _ctx.LogMessage("Komut: TR (Quick Trim — Tek Tık, Dikdörtgen Kutu & Sürükle-Kes)");
                _ctx.SetPrompt("TRIM — Budanacak çizgiye tıklayın veya boş alandan dikdörtgen kutu açın [Shift: Extend | Çıkış: Enter/Esc]:");
            }
        }

        public void OnCancel()
        {
            ResetStates();
        }

        private void ResetStates()
        {
            _hoverPreviewPiece = null;
            _isDraggingFence = false;
            _fenceTrailWorld.Clear();
            _pendingEmptyBoxPress = false;
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            bool isShift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            bool extendMode = IsCurrentModeExtend(isShift);

            if (_isTwoClickBoxActive)
            {
                _boxCurrentWorld = rawWorld;
                _hoverPreviewPiece = null;
                _ctx.RequestRedraw();
                return;
            }

            if (_pendingEmptyBoxPress)
            {
                float dx = screenPos.X - _boxStartScreen.X;
                float dy = screenPos.Y - _boxStartScreen.Y;
                if (!_isDragBoxActive && Math.Sqrt(dx * dx + dy * dy) >= DragThresholdPixels)
                {
                    _isDragBoxActive = true;
                }
                if (_isDragBoxActive)
                {
                    _boxCurrentWorld = rawWorld;
                    _hoverPreviewPiece = null;
                    _ctx.RequestRedraw();
                }
                return;
            }

            if (_isDraggingFence)
            {
                if (_lastDragWorld.DistanceTo(rawWorld) > 1e-6)
                {
                    _fenceTrailWorld.Add(rawWorld);
                    ApplyFenceSegment(_lastDragWorld, rawWorld, extendMode);
                    _lastDragWorld = rawWorld;
                }
                _hoverPreviewPiece = null;
                _ctx.RequestRedraw();
                return;
            }

            UpdateHoverPreview(rawWorld, extendMode);
            _ctx.RequestRedraw();
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                if (IsAnyBoxActive || _pendingEmptyBoxPress)
                {
                    _pendingEmptyBoxPress = false;
                    _isDragBoxActive = false;
                    _isTwoClickBoxActive = false;
                    _ctx.RequestRedraw();
                    return;
                }
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            bool extendMode = IsCurrentModeExtend(isShiftDown);

            // 1. İki tıklamalı Dikdörtgen Trim kutusu açıksa -> 2. tıklama kutudaki TÜM çizgileri trimler!
            if (_isTwoClickBoxActive)
            {
                _pendingEmptyBoxPress = false;
                FinishBoxOperation(rawWorld, screenPos, extendMode);
                return;
            }

            // 2. Doğrudan bir nesneye tıklandıysa hemen işle ve sürüklenirse Fence ile kesmeye devam et
            if (ExecuteSingleAtPoint(rawWorld, extendMode))
            {
                _isDraggingFence = true;
                _lastDragWorld = rawWorld;
                _fenceTrailWorld.Clear();
                _fenceTrailWorld.Add(rawWorld);
                _hoverPreviewPiece = null;
                _ctx.RequestRedraw();
                return;
            }

            // 3. Boş alana tıklandı: Basılı sürüklenirse veya tek tıklayıp bırakılırsa Dikdörtgen Trim Kutusu açılır!
            _pendingEmptyBoxPress = true;
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;
            _boxStartWorld = rawWorld;
            _boxCurrentWorld = rawWorld;
            _boxStartScreen = screenPos;
            _hoverPreviewPiece = null;
            _ctx.RequestRedraw();
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            if (mouseButton != 0) return;

            if (_isDraggingFence)
            {
                _isDraggingFence = false;
                _fenceTrailWorld.Clear();
                _ctx.RequestRedraw();
                return;
            }

            if (_pendingEmptyBoxPress)
            {
                _pendingEmptyBoxPress = false;
                float dx = screenPos.X - _boxStartScreen.X;
                float dy = screenPos.Y - _boxStartScreen.Y;
                bool extendMode = IsCurrentModeExtend((Keyboard.Modifiers & ModifierKeys.Shift) != 0);

                if (_isDragBoxActive && Math.Sqrt(dx * dx + dy * dy) >= DragThresholdPixels)
                {
                    Point2D endWorld = _ctx.Camera.ScreenToWorld(screenPos);
                    FinishBoxOperation(endWorld, screenPos, extendMode);
                }
                else
                {
                    // Basılı tutmadan boş alana tek tıklandı -> İki Tıklamalı Dikdörtgen Trim Kutusunu aç!
                    _isDragBoxActive = false;
                    _isTwoClickBoxActive = true;
                    _boxCurrentWorld = _ctx.Camera.ScreenToWorld(screenPos);
                    _ctx.RequestRedraw();
                }
            }
        }

        public bool OnCommandInput(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                _ctx.ReturnToDefaultTool();
                return true;
            }
            return false;
        }

        #region Dikdörtgen Kutu ile Çoklu Eksiksiz Trim / Extend

        private void FinishBoxOperation(Point2D endWorld, SKPoint endScreen, bool extendMode)
        {
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;

            double s1x = _ctx.Camera.WorldToScreen(_boxStartWorld).X;
            bool crossing = endScreen.X < s1x;
            var box = new BoundingBox2D(_boxStartWorld, endWorld);
            if (box.Width <= 1e-7 && box.Height <= 1e-7)
            {
                _ctx.RequestRedraw();
                return;
            }

            var lockedOrHidden = new HashSet<string>(
                _ctx.Document.Layers.Where(l => !l.IsVisible || l.IsLocked).Select(l => l.Name),
                StringComparer.OrdinalIgnoreCase);

            // Tüm kesişimleri trim öncesi anlık görüntü (snapshot) üzerinden hesapla ki
            // birbirini kesen iki çizgiden biri silindiğinde diğerinin kesici sınırı kaybolmasın!
            var snapshot = _ctx.Document.Entities
                .Where(e => e != null && (string.IsNullOrEmpty(e.Layer) || !lockedOrHidden.Contains(e.Layer)))
                .ToList();

            if (extendMode)
            {
                var toRemoveExt = new List<CadEntity>();
                var toAddExt = new List<CadEntity>();
                Point2D boxCenter = box.Center;

                foreach (var ent in snapshot)
                {
                    if (!ent.HitTestWindow(box, crossing)) continue;
                    if (TryComputeExtendAgainstSnapshot(ent, boxCenter, snapshot, out _, out CadEntity extended))
                    {
                        toRemoveExt.Add(ent);
                        toAddExt.Add(extended);
                    }
                }

                if (toRemoveExt.Count > 0)
                    _ctx.Document.ApplyBatchEditWithUndo(toRemoveExt, toAddExt, "Çoklu Uzat (Extend)");

                _ctx.RequestRedraw();
                return;
            }

            var toRemove = new List<CadEntity>();
            var toAdd = new List<CadEntity>();
            var spatialIndex = new SpatialIndex2D();
            spatialIndex.Rebuild(snapshot);
            var boxCandidates = new List<CadEntity>(64);
            var cutterCandidates = new List<CadEntity>(32);
            spatialIndex.Query(box.Inflated(1e-3), boxCandidates);

            for (int idx = 0; idx < boxCandidates.Count; idx++)
            {
                var ent = boxCandidates[idx];
                // Window modunda tamamen kutu içindeyse hiçbir parça bırakmadan doğrudan sil!
                if (!crossing)
                {
                    if (box.Contains(ent.GetBounds()))
                    {
                        toRemove.Add(ent);
                        continue;
                    }
                    // Kısmen kutuya giren bir nesnenin alt parçası tamamen kutu içinde olabilir
                    if (!box.Intersects(ent.GetBounds()))
                        continue;
                }
                else
                {
                    if (!ent.HitTestWindow(box, crossing: true))
                        continue;
                }

                // Geometrik olmayan nesneler (örn. Text / Dimension) kutuyla seçildiyse doğrudan temizle
                if (!(ent is CadLine || ent is CadArc || ent is CadCircle || ent is CadPolyline))
                {
                    if (ent.HitTestWindow(box, crossing))
                        toRemove.Add(ent);
                    continue;
                }

                spatialIndex.Query(ent.GetBounds().Inflated(1e-2), cutterCandidates);
                var splitPoints = CollectIntersectionsAgainstSnapshot(ent, cutterCandidates);
                var parts = IntersectionSolver.SplitEntityAtPoints(ent, splitPoints, SplitParamTolerance);

                // Kesişimi olmayan / bölünemeyen çizgileri de eksiksiz trimle (sil)!
                if (parts.Count <= 1)
                {
                    if (ent.HitTestWindow(box, crossing))
                        toRemove.Add(ent);
                    continue;
                }

                bool removedAnyPart = false;
                var survivingParts = new List<CadEntity>(parts.Count);
                foreach (var part in parts)
                {
                    bool partHit = crossing
                        ? part.HitTestWindow(box, crossing: true)
                        : box.Contains(part.GetBounds());

                    if (partHit)
                        removedAnyPart = true;
                    else
                        survivingParts.Add(part);
                }

                if (removedAnyPart)
                {
                    toRemove.Add(ent);
                    toAdd.AddRange(survivingParts);
                }
            }

            if (toRemove.Count > 0)
            {
                _ctx.Document.ApplyBatchEditWithUndo(toRemove, toAdd, "Çoklu Buda (Trim)");
                _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "Trim: {0} nesne budandı.", toRemove.Count));
            }

            _ctx.RequestRedraw();
        }

        #endregion

        #region Tek Tıklama ve Sürüklemeli (Fence) Trim / Extend

        private void ApplyFenceSegment(Point2D p1, Point2D p2, bool extendMode)
        {
            if (p1.DistanceTo(p2) <= 1e-7) return;
            var swipeLine = new CadLine(p1, p2);

            var candidates = new List<CadEntity>(32);
            _ctx.Document.QuerySpatial(swipeLine.GetBounds().Inflated(1e-2), candidates);

            for (int i = 0; i < candidates.Count; i++)
            {
                var ent = candidates[i];
                if (!_ctx.Document.ContainsEntity(ent) || !_ctx.Document.IsLayerSelectable(ent.Layer))
                    continue;
                if (!(ent is CadLine || ent is CadArc || ent is CadCircle || ent is CadPolyline))
                    continue;

                var crossPts = IntersectionSolver.FindEntityIntersections(swipeLine, ent, extendFirst: false, extendSecond: false, tolerance: CutterHitTolerance);
                if (crossPts.Count > 0)
                {
                    Point2D hitPt = crossPts[0];
                    if (extendMode)
                    {
                        if (TryComputeExtend(ent, hitPt, out _, out CadEntity extended))
                            _ctx.Document.ApplyBatchEditWithUndo(new[] { ent }, new[] { extended }, "Uzat (Extend)");
                    }
                    else
                    {
                        if (TryComputeTrimForTarget(ent, hitPt, out _, out List<CadEntity> kept))
                            _ctx.Document.ApplyBatchEditWithUndo(new[] { ent }, kept, "Buda (Trim)");
                    }
                }
            }
        }

        private bool ExecuteSingleAtPoint(Point2D clickWorld, bool extendMode)
        {
            double pickTol = PickboxRadiusPixels / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
            var candidates = _ctx.Document.FindAllEntitiesAt(clickWorld, pickTol);
            if (candidates.Count == 0)
                return false;

            // En yakın uygun adayı işle
            CadEntity bestHit = null;
            double bestDist = double.PositiveInfinity;
            foreach (var c in candidates)
            {
                double d = c.DistanceTo(clickWorld, out _);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestHit = c;
                }
            }

            if (bestHit == null)
                return false;

            if (extendMode)
            {
                if (TryComputeExtend(bestHit, clickWorld, out _, out CadEntity extended))
                {
                    _ctx.Document.ApplyBatchEditWithUndo(new[] { bestHit }, new[] { extended }, "Uzat (Extend)");
                    return true;
                }
                return false;
            }

            if (TryComputeTrimForTarget(bestHit, clickWorld, out _, out List<CadEntity> kept))
            {
                _ctx.Document.ApplyBatchEditWithUndo(new[] { bestHit }, kept, "Buda (Trim)");
                return true;
            }
            return false;
        }

        private void UpdateHoverPreview(Point2D rawWorld, bool extendMode)
        {
            _hoverPreviewPiece = null;
            _hoverIsExtend = extendMode;

            double pickTol = PickboxRadiusPixels / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
            var hit = _ctx.Document.FindEntityAt(rawWorld, pickTol);
            if (hit == null) return;

            if (extendMode)
            {
                if (TryComputeExtend(hit, rawWorld, out CadEntity extSegPreview, out _))
                    _hoverPreviewPiece = extSegPreview;
            }
            else
            {
                if (TryComputeTrimForTarget(hit, rawWorld, out CadEntity removedPiece, out _))
                    _hoverPreviewPiece = removedPiece;
            }
        }

        private static List<Point2D> CollectIntersectionsAgainstSnapshot(CadEntity target, IReadOnlyList<CadEntity> snapshot)
        {
            var splitPoints = new List<Point2D>();
            for (int i = 0; i < snapshot.Count; i++)
            {
                var cutter = snapshot[i];
                if (cutter == null || ReferenceEquals(cutter, target))
                    continue;

                var pts = IntersectionSolver.FindEntityIntersections(
                    target,
                    cutter,
                    extendFirst: false,
                    extendSecond: false,
                    tolerance: CutterHitTolerance);

                for (int k = 0; k < pts.Count; k++)
                    IntersectionSolver.AddUniquePoint(splitPoints, pts[k], SplitParamTolerance);
            }
            return splitPoints;
        }

        private bool TryComputeTrimForTarget(
            CadEntity hit,
            Point2D clickWorld,
            out CadEntity removedPiece,
            out List<CadEntity> keptPieces)
        {
            removedPiece = null;
            keptPieces = null;
            if (hit == null) return false;

            if (!(hit is CadLine || hit is CadArc || hit is CadCircle || hit is CadPolyline))
            {
                removedPiece = hit.Clone();
                keptPieces = new List<CadEntity>();
                return true;
            }

            var nearbyCutters = new List<CadEntity>(32);
            _ctx.Document.QuerySpatial(hit.GetBounds().Inflated(1e-2), nearbyCutters);
            var splitPoints = CollectIntersectionsAgainstSnapshot(hit, nearbyCutters);
            var parts = IntersectionSolver.SplitEntityAtPoints(hit, splitPoints, SplitParamTolerance);

            // AutoCAD 2026 kuralı: İç kesişimi olmayan / tek parça kalan çizgi veya yayları da tamamen buda (sil)!
            if (parts.Count <= 1)
            {
                removedPiece = hit.Clone();
                keptPieces = new List<CadEntity>();
                return true;
            }

            int closestIdx = -1;
            double bestDist = double.PositiveInfinity;
            for (int i = 0; i < parts.Count; i++)
            {
                double d = parts[i].DistanceTo(clickWorld, out _);
                if (d < bestDist)
                {
                    bestDist = d;
                    closestIdx = i;
                }
            }

            if (closestIdx < 0)
                return false;

            removedPiece = parts[closestIdx];
            keptPieces = new List<CadEntity>(parts.Count - 1);
            for (int i = 0; i < parts.Count; i++)
            {
                if (i != closestIdx)
                    keptPieces.Add(parts[i]);
            }
            return true;
        }

        private bool TryComputeExtend(
            CadEntity hit,
            Point2D clickWorld,
            out CadEntity extensionPreviewSegment,
            out CadEntity extendedResultEntity)
        {
            return TryComputeExtendAgainstSnapshot(hit, clickWorld, _ctx.Document.Entities, out extensionPreviewSegment, out extendedResultEntity);
        }

        private static bool TryComputeExtendAgainstSnapshot(
            CadEntity hit,
            Point2D clickWorld,
            IReadOnlyList<CadEntity> boundaries,
            out CadEntity extensionPreviewSegment,
            out CadEntity extendedResultEntity)
        {
            extensionPreviewSegment = null;
            extendedResultEntity = null;

            if (hit is CadLine line)
            {
                double tClick = IntersectionSolver.GetLineParameter(line, clickWorld);
                bool extendEnd = tClick >= 0.5;

                Point2D bestPt = Point2D.Zero;
                double bestParamDelta = double.PositiveInfinity;
                bool found = false;

                for (int i = 0; i < boundaries.Count; i++)
                {
                    var boundary = boundaries[i];
                    if (boundary == null || ReferenceEquals(boundary, line)) continue;
                    var hits = IntersectionSolver.FindEntityIntersections(line, boundary, extendFirst: true, extendSecond: false, tolerance: CutterHitTolerance);
                    foreach (var ip in hits)
                    {
                        double tIp = IntersectionSolver.GetLineParameter(line, ip);
                        if (extendEnd && tIp > 1.0 + 1e-6)
                        {
                            double delta = tIp - 1.0;
                            if (delta < bestParamDelta && ip.DistanceTo(line.End) > 1e-6)
                            {
                                bestParamDelta = delta;
                                bestPt = ip;
                                found = true;
                            }
                        }
                        else if (!extendEnd && tIp < -1e-6)
                        {
                            double delta = -tIp;
                            if (delta < bestParamDelta && ip.DistanceTo(line.Start) > 1e-6)
                            {
                                bestParamDelta = delta;
                                bestPt = ip;
                                found = true;
                            }
                        }
                    }
                }

                if (!found) return false;

                extensionPreviewSegment = extendEnd
                    ? new CadLine(line.End, bestPt)
                    : new CadLine(bestPt, line.Start);

                var resLine = (CadLine)line.Clone();
                if (extendEnd) resLine.End = bestPt;
                else resLine.Start = bestPt;
                extendedResultEntity = resLine;
                return true;
            }

            if (hit is CadArc arc)
            {
                bool extendEnd = clickWorld.DistanceTo(arc.EndPoint) <= clickWorld.DistanceTo(arc.StartPoint);
                double bestAngleStep = double.PositiveInfinity;
                double bestHitAngle = 0.0;
                bool found = false;

                for (int i = 0; i < boundaries.Count; i++)
                {
                    var boundary = boundaries[i];
                    if (boundary == null || ReferenceEquals(boundary, arc)) continue;
                    var hits = IntersectionSolver.FindEntityIntersections(arc, boundary, extendFirst: true, extendSecond: false, tolerance: CutterHitTolerance);
                    foreach (var ip in hits)
                    {
                        double ang = arc.Center.AngleToDegrees(ip);
                        if (GeometryMath.IsAngleInSweepCCW(ang, arc.StartAngle, arc.EndAngle, 1e-3))
                            continue;

                        if (extendEnd)
                        {
                            double stepCcw = GeometryMath.NormalizeAngleDegrees(ang - arc.EndAngle);
                            if (stepCcw > 1e-4 && stepCcw < bestAngleStep)
                            {
                                bestAngleStep = stepCcw;
                                bestHitAngle = ang;
                                found = true;
                            }
                        }
                        else
                        {
                            double stepCw = GeometryMath.NormalizeAngleDegrees(arc.StartAngle - ang);
                            if (stepCw > 1e-4 && stepCw < bestAngleStep)
                            {
                                bestAngleStep = stepCw;
                                bestHitAngle = ang;
                                found = true;
                            }
                        }
                    }
                }

                if (!found) return false;

                extensionPreviewSegment = extendEnd
                    ? new CadArc(arc.Center, arc.Radius, arc.EndAngle, bestHitAngle)
                    : new CadArc(arc.Center, arc.Radius, bestHitAngle, arc.StartAngle);

                var resArc = (CadArc)arc.Clone();
                if (extendEnd) resArc.EndAngle = bestHitAngle;
                else resArc.StartAngle = bestHitAngle;
                extendedResultEntity = resArc;
                return true;
            }

            return false;
        }

        #endregion

        #region Önizleme Çizimi

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (IsAnyBoxActive)
            {
                camera.WorldToScreenDouble(_boxStartWorld.X, _boxStartWorld.Y, out double s1x, out double s1y);
                camera.WorldToScreenDouble(_boxCurrentWorld.X, _boxCurrentWorld.Y, out double s2x, out double s2y);
                bool crossing = s2x < s1x;

                float left = (float)Math.Max(-2000.0, Math.Min(s1x, s2x));
                float top = (float)Math.Max(-2000.0, Math.Min(s1y, s2y));
                float right = (float)Math.Min(camera.ViewportWidth + 2000.0, Math.Max(s1x, s2x));
                float bottom = (float)Math.Min(camera.ViewportHeight + 2000.0, Math.Max(s1y, s2y));

                var rect = new SKRect(left, top, right, bottom);
                canvas.DrawRect(rect, crossing ? CrossingTrimFill : WindowTrimFill);
                canvas.DrawRect(rect, crossing ? CrossingTrimBorder : WindowTrimBorder);
                return;
            }

            if (_isDraggingFence && _fenceTrailWorld.Count >= 2)
            {
                for (int i = 0; i < _fenceTrailWorld.Count - 1; i++)
                {
                    SkiaCanvasRenderer.DrawClippedWorldSegment(
                        canvas,
                        camera,
                        _fenceTrailWorld[i],
                        _fenceTrailWorld[i + 1],
                        DragFencePaint);
                }
                return;
            }

            if (_hoverPreviewPiece != null)
            {
                SkiaCanvasRenderer.DrawSingleEntity(
                    canvas,
                    camera,
                    _hoverPreviewPiece,
                    _hoverIsExtend ? ExtendPreviewPaint : TrimPreviewPaint);
            }
        }

        #endregion
    }
}
