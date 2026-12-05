using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using NMDRAW.Tools.Modify;
using SkiaSharp;

namespace NMDRAW.Tools
{
    public class SelectionTool : IEditorTool
    {
        public const float DragThresholdPixels = 5.0f;
        public const double PickboxRadiusPixels = 8.0;

        private EditorContext _ctx;

        // Dikdörtgensel seçim durumu:
        // 1) Boş alana tek tıklayıp bırakınca (_isTwoClickBoxActive = true): Basılı tutmadan fare hareketiyle dikdörtgen seçim kutusu açılır, 2. tıkta tamamlanır.
        // 2) Boş alana basılı tutup >= 5 px sürükleyince (_isDragBoxActive = true): Dikdörtgen seçim kutusu fare bırakıldığında tamamlanır.
        private bool _pendingEmptyPress;
        private bool _isDragBoxActive;
        private bool _isTwoClickBoxActive;
        private bool _boxShiftUnselect;
        private Point2D _boxStartWorld;
        private Point2D _boxCurrentWorld;
        private SKPoint _boxStartScreen;

        // Tutamaç (Grip Editing) durumu
        private readonly List<GripHandle> _grips = new List<GripHandle>();
        private GripHandle? _hoveredGrip;
        private GripHandle? _activeGrip;
        private Point2D _gripPreviewWorld;
        private Point2D _rawCursorWorld;
        private CadEntity _gripPreviewClone;

        // Çakışan nesne geçişi (Shift + Space)
        private int _overlapCycleIndex = -1;
        private Point2D _lastOverlapWorld;

        public event Action<GripHandle?, SKPoint> HoveredGripChanged;

        private readonly SKPaint _windowFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x00, 0x78, 0xD7, 0x28),
            IsAntialias = true
        };

        private readonly SKPaint _windowBorder = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = new SKColor(0x00, 0x78, 0xD7),
            IsAntialias = true
        };

        private readonly SKPaint _crossingFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x10, 0x7C, 0x10, 0x28),
            IsAntialias = true
        };

        private readonly SKPaint _crossingBorder = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = new SKColor(0x10, 0x7C, 0x10),
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0f),
            IsAntialias = true
        };

        private bool IsAnyBoxVisible => _isDragBoxActive || _isTwoClickBoxActive;

        public string Name => "SELECT";
        public bool ShowPickbox => !IsAnyBoxVisible && !_activeGrip.HasValue;
        public bool IsGripEditingActive => _activeGrip.HasValue;
        public bool IsIdleForContextMenu => !IsAnyBoxVisible && !_pendingEmptyPress && !_activeGrip.HasValue;

        public IReadOnlyList<GripHandle> VisibleGrips => _grips;
        public GripHandle? HighlightedGrip => _activeGrip ?? _hoveredGrip;

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            if (_activeGrip.HasValue)
                return new[] { _activeGrip.Value.WorldPosition };
            return null;
        }

        public Point2D? GetDynamicBasePoint()
        {
            if (!_activeGrip.HasValue)
                return null;

            if (_activeGrip.Value.Kind == GripKind.CircleQuadrant && _activeGrip.Value.Entity is CadCircle c)
                return c.Center;

            return _activeGrip.Value.WorldPosition;
        }

        public void RefreshGrips()
        {
            _grips.Clear();
            if (_ctx?.Document == null) return;
            _grips.AddRange(GripManager.CollectGrips(_ctx.Document.GetSelectedEntities()));
            if (_grips.Count == 0)
            {
                SetHoveredGrip(null, default);
                _activeGrip = null;
            }
        }

        public void StartCustomGripSession(GripHandle grip)
        {
            SetHoveredGrip(null, default);
            _pendingEmptyPress = false;
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;
            _activeGrip = grip;
            _gripPreviewWorld = grip.WorldPosition;
            _gripPreviewClone = GripManager.CreateStretchedClone(grip, _gripPreviewWorld);
            _ctx?.SetPrompt("Hedef konumu tıklayın veya mesafe/açı girin:");
            _ctx?.RequestRedraw();
        }

        public void CycleOverlappingEntity(Point2D cursorWorld)
        {
            if (_ctx?.Document == null) return;
            double pickTol = PickboxRadiusPixels / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
            var hits = _ctx.Document.FindAllEntitiesAt(cursorWorld, pickTol);
            if (hits.Count == 0) return;

            if (cursorWorld.DistanceTo(_lastOverlapWorld) > pickTol * 2.0)
                _overlapCycleIndex = -1;

            _lastOverlapWorld = cursorWorld;
            _overlapCycleIndex = (_overlapCycleIndex + 1) % hits.Count;

            _ctx.Document.ClearSelection();
            var chosen = hits[_overlapCycleIndex];
            chosen.IsSelected = true;
            _ctx.Document.NotifySelectionChanged();
            RefreshGrips();

            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "Çakışan nesne seçimi ({0}/{1}): {2} [Katman: {3}]",
                _overlapCycleIndex + 1,
                hits.Count,
                chosen.EntityTypeName,
                chosen.Layer));
            _ctx.RequestRedraw();
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _pendingEmptyPress = false;
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;
            _activeGrip = null;
            SetHoveredGrip(null, default);
            _gripPreviewClone = null;
            RefreshGrips();
            _ctx.SetPrompt("Komut yazın veya nesne seçin:");
        }

        public void OnCancel()
        {
            SetHoveredGrip(null, default);
            if (_activeGrip.HasValue)
            {
                _activeGrip = null;
                _gripPreviewClone = null;
                RefreshGrips();
                _ctx?.SetPrompt("Tutamaç düzenleme iptal edildi.");
            }
            else if (IsAnyBoxVisible || _pendingEmptyPress)
            {
                _pendingEmptyPress = false;
                _isDragBoxActive = false;
                _isTwoClickBoxActive = false;
                _ctx?.SetPrompt("Dikdörtgen seçim iptal edildi.");
            }
            else
            {
                _ctx?.Document?.ClearSelection();
                _grips.Clear();
                _ctx?.SetPrompt("Komut:");
            }
            _ctx?.RequestRedraw();
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursorWorld = rawWorld;

            if (_activeGrip.HasValue)
            {
                Point2D? basePt = GetDynamicBasePoint();
                _gripPreviewWorld = _ctx.ApplyConstraint(basePt, snappedOrConstrainedWorld, hasSnap, rawWorld);
                _gripPreviewClone = GripManager.CreateStretchedClone(_activeGrip.Value, _gripPreviewWorld);
                _ctx.RequestRedraw();
                return;
            }

            // İki tıklamalı dikdörtgen seçim aktifse (fare tuşu basılı olmadan!) dikdörtgeni canlı büyüt
            if (_isTwoClickBoxActive)
            {
                _boxCurrentWorld = rawWorld;
                _ctx.RequestRedraw();
                return;
            }

            // Basılı tutarak sürükleme (5.0 px eşiği sonrası dikdörtgen seçim)
            if (_pendingEmptyPress)
            {
                float dx = screenPos.X - _boxStartScreen.X;
                float dy = screenPos.Y - _boxStartScreen.Y;
                float distPx = (float)Math.Sqrt(dx * dx + dy * dy);

                if (!_isDragBoxActive && distPx >= DragThresholdPixels)
                {
                    _isDragBoxActive = true;
                }

                if (_isDragBoxActive)
                {
                    _boxCurrentWorld = rawWorld;
                    _ctx.RequestRedraw();
                }
                return;
            }

            if (_grips.Count > 0)
            {
                var hitGrip = GripManager.HitTestGrip(_grips, _ctx.Camera, screenPos);
                if (!IsSameNullableGrip(hitGrip, _hoveredGrip))
                {
                    SetHoveredGrip(hitGrip, screenPos);
                    _ctx.RequestRedraw();
                }
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                if (_activeGrip.HasValue)
                {
                    _activeGrip = null;
                    _gripPreviewClone = null;
                    _ctx.SetPrompt("Komut:");
                    _ctx.RequestRedraw();
                }
                else if (IsAnyBoxVisible || _pendingEmptyPress)
                {
                    _pendingEmptyPress = false;
                    _isDragBoxActive = false;
                    _isTwoClickBoxActive = false;
                    _ctx.SetPrompt("Komut:");
                    _ctx.RequestRedraw();
                }
                return;
            }

            if (mouseButton != 0) return;

            SetHoveredGrip(null, screenPos);

            // 1. İki tıklamalı dikdörtgen seçim açıksa -> 2. tıklama dikdörtgen seçimi tamamlar!
            if (_isTwoClickBoxActive)
            {
                _pendingEmptyPress = false;
                FinishBoxSelection(rawWorld, screenPos, _boxShiftUnselect || isShiftDown);
                return;
            }

            // 2. Aktif tutamaç (Grip) düzenlemesini tamamla
            if (_activeGrip.HasValue)
            {
                Point2D? basePt = GetDynamicBasePoint();
                Point2D target = _ctx.ApplyConstraint(basePt, snappedOrConstrainedWorld, hasSnap, rawWorld);
                CommitGripEdit(target);
                return;
            }

            // 3. İmleç bir tutamaç (Grip) üzerindeyse anında tutamaç düzenlemeyi başlat
            if (_grips.Count > 0 && !isShiftDown)
            {
                var hitGrip = GripManager.HitTestGrip(_grips, _ctx.Camera, screenPos);
                if (hitGrip.HasValue)
                {
                    StartCustomGripSession(hitGrip.Value);
                    return;
                }
            }

            // 4. Nesne üzerindeyse (8.0 px Pickbox) anında tek tıkla seç
            double pickTolerance = PickboxRadiusPixels / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
            var hit = _ctx.Document.FindEntityAt(rawWorld, pickTolerance);

            if (hit != null)
            {
                _pendingEmptyPress = false;
                _isDragBoxActive = false;
                _isTwoClickBoxActive = false;
                hit.IsSelected = !isShiftDown;
                _ctx.Document.NotifySelectionChanged();
                RefreshGrips();
                _ctx.RequestRedraw();
                return;
            }

            // 5. Boş alana tıklandı:
            //    - Basılı tutulup sürüklenirse sürüklemeli Dikdörtgen Seçim çalışır;
            //    - Basılı tutmadan bırakılırsa İki Tıklamalı Dikdörtgen Seçim açılır!
            _pendingEmptyPress = true;
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;
            _boxShiftUnselect = isShiftDown;
            _boxStartWorld = rawWorld;
            _boxCurrentWorld = rawWorld;
            _boxStartScreen = screenPos;
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            if (mouseButton != 0 || !_pendingEmptyPress) return;

            float dx = screenPos.X - _boxStartScreen.X;
            float dy = screenPos.Y - _boxStartScreen.Y;
            float totalMovePx = (float)Math.Sqrt(dx * dx + dy * dy);

            _pendingEmptyPress = false;

            // Basılı tutarak >= 5.0 px sürüklendiyse dikdörtgen seçimi tamamla
            if (_isDragBoxActive && totalMovePx >= DragThresholdPixels)
            {
                Point2D endWorld = _ctx.Camera.ScreenToWorld(screenPos);
                FinishBoxSelection(endWorld, screenPos, _boxShiftUnselect);
                return;
            }

            // Basılı tutmadan boş alana tek tıklandıysa: AutoCAD tarzı İki Tıklamalı Dikdörtgensel Seçimi başlat!
            _isDragBoxActive = false;
            _isTwoClickBoxActive = true;
            _boxCurrentWorld = _ctx.Camera.ScreenToWorld(screenPos);
            _ctx.SetPrompt("Dikdörtgen seçim — Karşı köşeyi tıklayın (Sağ→Sol: Keserek / Sol→Sağ: Tam İçinde):");
            _ctx.RequestRedraw();
        }

        public bool OnCommandInput(string input)
        {
            if (!_activeGrip.HasValue)
                return false;

            string trimmed = (input ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                _activeGrip = null;
                _gripPreviewClone = null;
                _ctx.SetPrompt("Komut:");
                _ctx.RequestRedraw();
                return true;
            }

            Point2D? basePt = GetDynamicBasePoint();
            if (CommandInputParser.TryParsePointOrDistance(trimmed, basePt, _rawCursorWorld, _ctx.IsOrthoEnabled, out Point2D target))
            {
                CommitGripEdit(target);
                return true;
            }

            return false;
        }

        private void CommitGripEdit(Point2D targetWorld)
        {
            if (!_activeGrip.HasValue) return;
            var grip = _activeGrip.Value;
            var original = grip.Entity;

            if (grip.WorldPosition.DistanceTo(targetWorld) > 1e-8 || grip.Kind == GripKind.PolyArcApex)
            {
                var updated = GripManager.CreateStretchedClone(grip, targetWorld);
                if (updated != null)
                {
                    updated.IsSelected = true;
                    _ctx.Document.ApplyBatchEditWithUndo(
                        new[] { original },
                        new[] { updated },
                        "Tutamaç Düzenleme (Grip)");
                    updated.IsSelected = true;
                    _ctx.Document.NotifySelectionChanged();
                }
            }

            _activeGrip = null;
            _gripPreviewClone = null;
            RefreshGrips();
            _ctx.SetPrompt("Komut:");
            _ctx.RequestRedraw();
        }

        private void FinishBoxSelection(Point2D endWorld, SKPoint endScreen, bool unselectMode)
        {
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;

            double s1x = _ctx.Camera.WorldToScreen(_boxStartWorld).X;
            bool crossing = endScreen.X < s1x;

            var box = new BoundingBox2D(_boxStartWorld, endWorld);
            int count = _ctx.Document.SelectInBox(box, crossing, additive: true, unselect: unselectMode);
            RefreshGrips();

            _ctx.SetPrompt(unselectMode
                ? string.Format(CultureInfo.InvariantCulture, "{0} nesne seçimden çıkarıldı. Komut:", count)
                : string.Format(CultureInfo.InvariantCulture, "{0} nesne seçildi. Komut:", count));
            _ctx.RequestRedraw();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_activeGrip.HasValue && _gripPreviewClone != null)
            {
                ModifySelectionHelper.RenderGhostEntities(canvas, camera, new[] { _gripPreviewClone });
                Point2D? basePt = GetDynamicBasePoint();
                if (basePt.HasValue)
                {
                    var guidePaint = ToolPreviewHelper.GetDashedPaint(CadColor.Orange);
                    SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, basePt.Value, _gripPreviewWorld, guidePaint);
                }
                return;
            }

            if (!IsAnyBoxVisible) return;

            camera.WorldToScreenDouble(_boxStartWorld.X, _boxStartWorld.Y, out double s1x, out double s1y);
            camera.WorldToScreenDouble(_boxCurrentWorld.X, _boxCurrentWorld.Y, out double s2x, out double s2y);
            bool boxCrossing = s2x < s1x;

            float left = (float)Math.Max(-2000.0, Math.Min(s1x, s2x));
            float top = (float)Math.Max(-2000.0, Math.Min(s1y, s2y));
            float right = (float)Math.Min(camera.ViewportWidth + 2000.0, Math.Max(s1x, s2x));
            float bottom = (float)Math.Min(camera.ViewportHeight + 2000.0, Math.Max(s1y, s2y));

            var rect = new SKRect(left, top, right, bottom);
            canvas.DrawRect(rect, boxCrossing ? _crossingFill : _windowFill);
            canvas.DrawRect(rect, boxCrossing ? _crossingBorder : _windowBorder);
        }

        private void SetHoveredGrip(GripHandle? grip, SKPoint screenPos)
        {
            _hoveredGrip = grip;
            HoveredGripChanged?.Invoke(grip, screenPos);
        }

        private static bool IsSameNullableGrip(GripHandle? a, GripHandle? b)
        {
            if (!a.HasValue && !b.HasValue) return true;
            if (!a.HasValue || !b.HasValue) return false;
            return a.Value.IsSameGrip(b);
        }
    }
}
